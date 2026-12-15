<#
.SYNOPSIS
  Roda partidas bot contra bot no OpenRA (mod ra2) e grava o resultado.

.DESCRIPTION
  Aplica scripts/engine-botmatch.patch na engine (se ainda nao aplicado), compila se preciso
  e roda -Games partidas, uma por vez, no modo rapido.

  As partidas vem em PARES ESPELHADOS: no mesmo mapa e com o mesmo par de faccoes por slot,
  o bot joga primeiro no slot 0 e depois no slot 1. Assim faccao e lado do mapa se cancelam.
  Cada par usa o proximo mapa de -Maps e o proximo par de -FactionPairs.

  Para cada partida guarda o ia.log em partidas\ e acrescenta uma linha em partidas\resultados.csv.
  Precisa dos arquivos do RA2 em %APPDATA%\OpenRA\Content\ra2 (veja o README).

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\botmatch.ps1 -Games 20 -Tag v2
#>
param(
	[int]$Games = 20,
	[string[]]$Maps = @("dustbowl", "tournament-2A", "tournament-2B", "pinch-point"),
	# Pares "faccao do slot 0,faccao do slot 1". Use "" para faccao sorteada.
	[string[]]$FactionPairs = @("america,russia", "korea,cuba", "england,libya", "france,iraq", "germany,russia"),
	# Se definido, o bot joga SEMPRE com esta facção; o oponente usa -OpponentFactions em rodízio.
	[string]$BotFaction = "",
	[string[]]$OpponentFactions = @("russia", "cuba", "libya", "iraq", "america", "england", "korea", "france", "germany"),
	[string]$Bot = "ia",
	[string]$Opponent = "test",
	[string]$Speed = "fastest",
	[int]$TimeoutMin = 15,
	[int]$RenderMs = 1000,
	[int]$PauseSec = 0,
	[string]$Tag = "",
	# Força uma abertura da IA (chave de Openings em ai.yaml, IaBaseBuilderBotModule@ia)
	[string]$Opening = "",
	[switch]$NoBuild,
	# Parada antecipada: após cada par espelhado, descarta se 0 vitórias em 6+ partidas ou no máximo 1 em 8+
	[switch]$NoEarlyStop,
	# Por padrão, após cada par espelhado, faz commit e push de partidas/resultados.csv na branch atual
	[switch]$NoPushResults
)

$ErrorActionPreference = "Stop"
# Com -File, "-Maps a,b,c" chega como um texto só: separa pelas vírgulas
$Maps = @($Maps | ForEach-Object { $_ -split "," } | Where-Object { $_ })
$OpponentFactions = @($OpponentFactions | ForEach-Object { $_ -split "," } | Where-Object { $_ })
$root = Split-Path -Parent $PSScriptRoot
$engine = Join-Path $root "engine"
$out = Join-Path $root "partidas"
$logDir = Join-Path $env:APPDATA "OpenRA\Logs"
$iaLog = Join-Path $logDir "ia.log"
$csv = Join-Path $out "resultados.csv"

$env:DOTNET_ROLL_FORWARD = "Major"
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$dotnetDir = "C:\Program Files\dotnet"
if (Test-Path $dotnetDir) { $env:Path = "$dotnetDir;$env:Path" }

New-Item -ItemType Directory -Force $out | Out-Null
if (-not (Test-Path $csv)) {
	"data,tag,mapa,jogo,slot0,slot1,vencedor,tick,segundos,log,fac0,fac1" | Set-Content -Encoding utf8 $csv
}

# 1. Patch da engine (modo bot contra bot)
$gameCs = Join-Path $engine "OpenRA.Game\Game.cs"
if (-not (Select-String -Path $gameCs -Pattern "RA2IA_BOTMATCH" -Quiet)) {
	Write-Host "Aplicando engine-botmatch.patch..."
	git -C $engine apply (Join-Path $PSScriptRoot "engine-botmatch.patch")
	if ($LASTEXITCODE -ne 0) { throw "Falha ao aplicar o patch da engine." }
	$NoBuild = $false
}

# 2. Compilacao (make.ps1 espera uma tecla no fim, por isso compilamos direto com dotnet)
if (-not $NoBuild) {
	Write-Host "Compilando..."
	& dotnet build (Join-Path $engine "OpenRA.Launcher\OpenRA.Launcher.csproj") -c Release -nologo -v q | Out-Null
	if ($LASTEXITCODE -ne 0) { throw "Falha na compilacao da engine." }
	& dotnet build (Join-Path $root "OpenRA.Mods.RA2.sln") -c Release -nologo -v q | Out-Null
	if ($LASTEXITCODE -ne 0) { throw "Falha na compilacao do mod." }
}

# Nome exibido de cada tipo de bot (ModularBot Name em mods/ra2/rules/ai.yaml)
function Get-BotName([string]$type) {
	$yaml = Get-Content (Join-Path $root "mods\ra2\rules\ai.yaml") -Raw
	$m = [regex]::Match($yaml, "ModularBot@\w+:\s*\r?\n\s*Name: ([^\r\n]+)\r?\n\s*Type: $type\b")
	if ($m.Success) { return $m.Groups[1].Value.Trim() }
	return $type
}
$botName = Get-BotName $Bot

$exe = Join-Path $engine "bin\OpenRA.exe"

# O SDL mostra a janela ao criar e às vezes a restaura: minimiza de novo sempre que ela aparecer.
# Se a janela do jogo tomou o foco, SW_MINIMIZE devolve o foco à janela anterior; senão SW_SHOWMINNOACTIVE.
Add-Type -Namespace Ra2Ia -Name Win -MemberDefinition @"
[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h, int cmd);
[DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
"@
function Hide-GameWindow($proc) {
	try {
		$proc.Refresh()
		$h = $proc.MainWindowHandle
		if ($h -eq [IntPtr]::Zero -or [Ra2Ia.Win]::IsIconic($h)) { return }
		$cmd = if ([Ra2Ia.Win]::GetForegroundWindow() -eq $h) { 6 } else { 7 }
		[Ra2Ia.Win]::ShowWindow($h, $cmd) | Out-Null
	} catch { }
}
$wins = 0; $played = 0

for ($i = 0; $i -lt $Games; $i++) {
	$pair = [math]::Floor($i / 2)
	$map = $Maps[$pair % $Maps.Count]
	$facs = $FactionPairs[$pair % $FactionPairs.Count]
	$swap = ($i % 2) -eq 1
	$slots = if ($swap) { @($Opponent, $Bot) } else { @($Bot, $Opponent) }
	$facArr = if ($facs) { $facs.Split(",") } else { @("", "") }
	if ($BotFaction) {
		$opp = $OpponentFactions[$pair % $OpponentFactions.Count]
		$facArr = if ($swap) { @($opp, $BotFaction) } else { @($BotFaction, $opp) }
		$facs = $facArr -join ","
	}

	Remove-Item $iaLog -ErrorAction SilentlyContinue
	$env:RA2IA_BOTMATCH = ($slots -join ",")
	$env:RA2IA_FACTIONS = $facs
	$env:RA2IA_SPEED = $Speed
	$env:RA2IA_RENDER_MS = "$RenderMs"
	$env:RA2IA_OPENING = $Opening

	$start = Get-Date
	Write-Host ("[{0}/{1}] {2}: {3}({4}) x {5}({6})" -f ($i + 1), $Games, $map, $slots[0], $facArr[0], $slots[1], $facArr[1])
	# Janela minimizada e sem roubar o foco (o patch do motor também minimiza); prioridade baixa para não atrapalhar o PC
	$p = Start-Process -FilePath $exe -WorkingDirectory $engine -PassThru -ArgumentList @(
		"Game.Mod=ra2", "Engine.EngineDir=..", "Engine.LaunchPath=`"$root\launch-game.cmd`"",
		"Engine.ModSearchPaths=`"$root\mods,./mods`"", "Launch.Map=$map",
		"Sound.Mute=True", "Graphics.VSync=False", "Graphics.Mode=Windowed")
	try { $p.PriorityClass = [Diagnostics.ProcessPriorityClass]::BelowNormal } catch { }

	$result = $null; $timedOut = $false; $n = 0
	while ($true) {
		Start-Sleep -Seconds 1
		Hide-GameWindow $p
		if ((++$n % 10) -ne 0) { continue }
		if (Test-Path $iaLog) {
			$result = Select-String -Path $iaLog -Pattern "RESULTADO tick=\d+ vencedor=.*\[" | Select-Object -Last 1
			if ($result) { break }
		}
		if ($p.HasExited) { break }
		if (((Get-Date) - $start).TotalMinutes -gt $TimeoutMin) { $timedOut = $true; break }
	}
	$secs = [int]((Get-Date) - $start).TotalSeconds
	if (-not $p.HasExited) { Stop-Process -Id $p.Id -Force; $p.WaitForExit(10000) | Out-Null }

	$winner = "empate/tempo"; $tick = ""
	if ($result) {
		$line = $result.Line
		$tick = ([regex]::Match($line, "tick=(\d+)")).Groups[1].Value
		$winner = ([regex]::Match($line, "vencedor=([^\[]*?)\s*\[")).Groups[1].Value.Trim()
	} elseif (-not $timedOut -and $p.ExitCode -ne 0) {
		$winner = "erro($($p.ExitCode))"
	}

	$name = "{0}_{1}_{2:D2}.log" -f (Get-Date -Format "yyyyMMdd-HHmmss"), $map, ($i + 1)
	if (Test-Path $iaLog) { Copy-Item $iaLog (Join-Path $out $name) }

	$played++
	if ($winner -eq $botName) { $wins++ }
	("{0},{1},{2},{3},{4},{5},{6},{7},{8},{9},{10},{11}" -f (Get-Date -Format s), $Tag, $map, ($i + 1), $slots[0], $slots[1], $winner, $tick, $secs, $name, $facArr[0], $facArr[1]) |
		Add-Content -Encoding utf8 $csv
	Write-Host ("    vencedor: {0} (tick {1}, {2}s)" -f $winner, $tick, $secs)

	if (-not $NoPushResults -and ($played % 2) -eq 0) {
		try {
			git -C $root add partidas/resultados.csv
			git -C $root -c user.name=Claude -c user.email=noreply@anthropic.com commit -q -m "Resultados: $Tag $wins/$played" -- partidas/resultados.csv 2>&1 | Out-Null
			git -C $root -c user.name=Claude -c user.email=noreply@anthropic.com pull --no-rebase -q 2>&1 | Out-Null
			git -C $root push -q 2>&1 | Out-Null
		} catch { }
	}

	if (-not $NoEarlyStop -and ($played % 2) -eq 0 -and (($played -ge 6 -and $wins -eq 0) -or ($played -ge 8 -and $wins -le 1))) {
		Write-Host ("DESCARTADA CEDO: {0} venceu {1} de {2}" -f $botName, $wins, $played)
		break
	}

	if ($PauseSec -gt 0) { Start-Sleep -Seconds $PauseSec }
}

Write-Host ("RESUMO: {0} venceu {1} de {2} partidas ({3:P0})" -f $botName, $wins, $played, ($(if ($played) { $wins / $played } else { 0 })))
