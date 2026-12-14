#region Copyright & License Information
/*
 * Copyright (c) The OpenRA Developers and Contributors
 * This file is part of OpenRA, which is free software. It is made
 * available to you under the terms of the GNU General Public License
 * as published by the Free Software Foundation, either version 3 of
 * the License, or (at your option) any later version. For more
 * information, see COPYING.
 */
#endregion

using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Bot da IA ra2-ia: grava periodicamente o estado da partida (economia, unidades, prédios) de todos os jogadores em ia.log,",
		"e uma linha RESULTADO quando a partida termina. Serve para medir o bot e, depois, gerar dados para aprendizado.")]
	public class IaTelemetryBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Intervalo (em ticks) entre registros. 25 ticks equivalem a cerca de 1 segundo na velocidade normal.")]
		public readonly int Interval = 125;

		public override object Create(ActorInitializer init) { return new IaTelemetryBotModule(init.Self, this); }
	}

	public class IaTelemetryBotModule : ConditionalTrait<IaTelemetryBotModuleInfo>, IBotTick
	{
		const string Channel = "ia";
		static bool channelCreated;

		// Vários bots podem ter este módulo na mesma partida: só um registra por tick.
		static World lastWorld;
		static int lastLoggedTick = -1;
		static bool resultWritten;

		readonly World world;
		int ticksUntilNext;

		public IaTelemetryBotModule(Actor self, IaTelemetryBotModuleInfo info)
			: base(info)
		{
			world = self.World;
		}

		protected override void Created(Actor self)
		{
			if (!channelCreated)
			{
				Log.AddChannel(Channel, "ia.log");
				channelCreated = true;
			}

			base.Created(self);
		}

		void IBotTick.BotTick(IBot bot)
		{
			var players = Players().ToList();

			if (lastWorld != world)
			{
				lastWorld = world;
				lastLoggedTick = -1;
				resultWritten = false;
				Log.Write(Channel, $"INICIO mapa={world.Map.Title} jogadores=" +
					string.Join(",", players.Select(p => $"{p.PlayerName}[{p.Faction.InternalName}]")));
			}

			// Fim de partida: alguém venceu, ou só resta um jogador que não perdeu
			// (o estado "Won" pode chegar um tick depois do "Lost" do adversário).
			var notLost = players.Where(p => p.WinState != WinState.Lost).ToList();
			if (!resultWritten && (players.Any(p => p.WinState == WinState.Won) || (players.Count > 1 && notLost.Count <= 1)))
			{
				resultWritten = true;
				var winners = players.Any(p => p.WinState == WinState.Won)
					? players.Where(p => p.WinState == WinState.Won).Select(p => p.PlayerName)
					: notLost.Select(p => p.PlayerName);
				Log.Write(Channel, $"RESULTADO tick={world.WorldTick} vencedor={string.Join("+", winners)} " +
					string.Join(" ", players.Select(p => $"[{p.PlayerName}={p.WinState}]")));
			}

			if (--ticksUntilNext > 0 || lastLoggedTick == world.WorldTick)
				return;

			ticksUntilNext = Info.Interval;
			lastLoggedTick = world.WorldTick;

			foreach (var p in players)
			{
				var own = world.Actors.Where(a => a.Owner == p && !a.IsDead && a.IsInWorld).ToList();
				var buildings = own.Count(a => a.Info.HasTraitInfo<BuildingInfo>());
				var units = own.Count(a => a.Info.HasTraitInfo<MobileInfo>());
				var res = p.PlayerActor.TraitOrDefault<PlayerResources>();
				var cash = res != null ? res.Cash + res.Resources : 0;
				var earned = res != null ? res.Earned : 0;
				var stats = p.PlayerActor.TraitOrDefault<PlayerStatistics>();
				var combat = stats != null ? $" kills={stats.UnitsKilled + stats.BuildingsKilled} deaths={stats.UnitsDead + stats.BuildingsDead}" : "";

				var refineries = own.Count(a => a.Info.HasTraitInfo<RefineryInfo>());
				var harvesters = own.Count(a => a.Info.HasTraitInfo<HarvesterInfo>());
				var army = own.Where(a => a.Info.HasTraitInfo<MobileInfo>() && a.Info.HasTraitInfo<AttackBaseInfo>()
					&& !a.Info.HasTraitInfo<HarvesterInfo>()).ToList();

				Log.Write(Channel, $"tick={world.WorldTick} player={p.PlayerName} cash={cash} earned={earned} " +
					$"buildings={buildings} units={units}{combat} refineries={refineries} harvesters={harvesters} army={army.Count} won={p.WinState}");

				// Composição do exército a cada ~1 minuto (na velocidade normal)
				if (world.WorldTick % (Info.Interval * 12) < Info.Interval)
					Log.Write(Channel, $"EXERCITO tick={world.WorldTick} player={p.PlayerName} " +
						string.Join(",", army.GroupBy(a => a.Info.Name).OrderByDescending(g => g.Count()).Select(g => $"{g.Key}:{g.Count()}")));
			}
		}

		IEnumerable<Player> Players()
		{
			return world.Players.Where(p => p.Playable && !p.NonCombatant);
		}
	}
}
