<#
.SYNOPSIS
  Resume os ia.log de uma série de partidas (partidas\resultados.csv, filtrando pela tag).
  Mostra, por partida: vencedor, facções, duração, renda aos 5 e 10 min, pico de unidades,
  primeiro abate e abates/perdas finais.
.EXAMPLE
  powershell -ExecutionPolicy Bypass -File scripts\analisar.ps1 -Tag base
#>
param([string]$Tag = "base")

$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root "partidas"
$rows = Import-Csv (Join-Path $out "resultados.csv") | Where-Object { $_.tag -eq $Tag }
$tps = 25  # ticks por segundo na velocidade normal (timestep 40 ms)

$res = foreach ($r in $rows) {
	$f = Join-Path $out $r.log
	if (-not (Test-Path $f)) { continue }
	$lines = Get-Content $f
	$inicio = $lines | Where-Object { $_ -like "INICIO*" } | Select-Object -First 1
	$fac = @{}
	foreach ($m in [regex]::Matches($inicio, "([^=,]+)\[(\w+)\]")) { $fac[$m.Groups[1].Value.Trim()] = $m.Groups[2].Value }
	$data = foreach ($l in $lines) {
		$m = [regex]::Match($l, "^tick=(\d+) player=(.+?) cash=(\d+) earned=(\d+) buildings=(\d+) units=(\d+) kills=(\d+) deaths=(\d+)")
		if ($m.Success) {
			[pscustomobject]@{ t = [int]$m.Groups[1].Value; p = $m.Groups[2].Value; earned = [int]$m.Groups[4].Value
				b = [int]$m.Groups[5].Value; u = [int]$m.Groups[6].Value; k = [int]$m.Groups[7].Value; d = [int]$m.Groups[8].Value }
		}
	}
	$firstKill = ($data | Where-Object { $_.k -gt 0 } | Sort-Object t | Select-Object -First 1)
	foreach ($p in ($data | Select-Object -ExpandProperty p -Unique)) {
		$pd = $data | Where-Object { $_.p -eq $p } | Sort-Object t
		$at = { param($tick) ($pd | Where-Object { $_.t -le $tick } | Select-Object -Last 1) }
		$last = $pd | Select-Object -Last 1
		[pscustomobject]@{
			log = $r.log; jogo = $r.jogo; mapa = $r.mapa; jogador = $p; faccao = $fac[$p]
			slot = if ($r.slot0 -eq "ia") { if ($p -eq "IA Fausto") { 0 } else { 1 } } else { if ($p -eq "IA Fausto") { 1 } else { 0 } }
			venceu = ($r.vencedor -eq $p)
			min = [math]::Round($last.t / $tps / 60, 1)
			renda5 = (& $at (5 * 60 * $tps)).earned
			renda10 = (& $at (10 * 60 * $tps)).earned
			rendaFim = $last.earned
			picoUnid = ($pd | Measure-Object u -Maximum).Maximum
			picoPred = ($pd | Measure-Object b -Maximum).Maximum
			abates = $last.k; perdas = $last.d
			primAbateMin = if ($firstKill) { [math]::Round($firstKill.t / $tps / 60, 1) } else { $null }
		}
	}
}

$res | Format-Table jogo, mapa, jogador, faccao, slot, venceu, min, renda5, renda10, rendaFim, picoUnid, picoPred, abates, perdas, primAbateMin -AutoSize

# Padrões: quem tinha mais renda aos 5 / 10 min venceu?
foreach ($k in "renda5", "renda10") {
	$ok = 0; $n = 0
	foreach ($g in ($res | Group-Object log)) {
		$w = $g.Group | Where-Object venceu
		if (-not $w) { continue }
		$top = $g.Group | Sort-Object $k -Descending | Select-Object -First 1
		$n++; if ($top.venceu) { $ok++ }
	}
	"Quem tinha mais $k venceu: $ok de $n"
}
"Vitorias por faccao do vencedor: " + (($res | Where-Object venceu | Group-Object faccao | ForEach-Object { "$($_.Name)=$($_.Count)" }) -join ", ")
"Vitorias por slot: " + (($res | Where-Object venceu | Group-Object slot | ForEach-Object { "slot$($_.Name)=$($_.Count)" }) -join ", ")
