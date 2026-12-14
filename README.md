# ra2-ia

IA para Red Alert 2, rodando no [OpenRA](https://www.openra.net/) com o mod oficial [OpenRA/ra2](https://github.com/OpenRA/ra2) (GPL-3.0). O README original do mod está em [README.upstream.md](README.upstream.md).

## Objetivo

1. **Fase 1:** bot por regras, em módulos C# do OpenRA, que vença a IA do mod ("Test AI") em 1v1 em pelo menos 80% das partidas.
2. **Fase 2:** ponte Python (gRPC + Gymnasium), adaptada do [OpenRA-RL](https://github.com/yxc20089/OpenRA-RL).
3. **Fase 3:** imitação + aprendizado por reforço (PPO hierárquico, self-play).

## Como compilar

Requisitos: .NET 8 SDK, `make`, `git`.

```sh
./setup-engine.sh                  # baixa a engine release-20231010 via git
make
DOTNET_ROLL_FORWARD=Major ./utility.sh --check-yaml   # valida regras e mapas
DOTNET_ROLL_FORWARD=Major ./launch-game.sh            # precisa dos arquivos do RA2 original
```

A engine fixada usa .NET 6; `DOTNET_ROLL_FORWARD=Major` faz ela rodar no .NET 8.

## Onde está a IA

- `mods/ra2/rules/ai.yaml`: bot **IA Fausto** (`ModularBot@ia`). Por enquanto reaproveita os módulos da Test AI.
- `OpenRA.Mods.RA2/Traits/BotModules/`: módulos próprios. `IaTelemetryBotModule` grava economia, unidades e prédios em `ia.log` (pasta de logs do OpenRA).
