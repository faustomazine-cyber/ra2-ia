# Onde paramos (pausa em 15/12/2026, 11h35 de Brasília)

Pausado a pedido do Fausto (cota de uso). Nada está rodando.

## Aberturas fixas da IA Fausto (América x IA Fausto v4 congelada)

Linha de base, sem abertura fixa: 8V 12D (40%), tag `v4eua-vs-v4`.

| Abertura | Placar | Situação |
|---|---|---|
| padrao (Padrão Aliado) | 6V 13D 1E em 20 | descartada pelo Fausto; trocada por `economico` em `ai.yaml` |
| paraquedas (América paraquedas) | 2V 4D 1E em 7 | interrompida na pausa, perto do corte da parada antecipada |
| antirush | — | na fila |
| rush (rush de Grizzly) | — | na fila |
| economico (Aliado econômico, 3 refinarias) | — | na fila |

Para retomar uma abertura (20 partidas espelhadas, com parada antecipada e push do csv a cada par):

```powershell
powershell -ExecutionPolicy Bypass -File scripts\botmatch.ps1 -Games 20 -TimeoutMin 8 -Tag abertura-antirush -Opponent ia4 -BotFaction america -Maps dustbowl,tournament-2A,tournament-2B,pinch-point,little-big-lake,may-day -Opening antirush -NoBuild
```

Depois: regra de escolha da abertura por mapa e facção, com base nos placares.

## Brutal (RA2)

Primeira versão pronta (`Ra2ScriptedAiBotModule`, bot `brutal`), mas ainda fraca: 0V 3D contra a Test AI nos mapas novos.
O ajuste está pausado até as aberturas serem medidas.
