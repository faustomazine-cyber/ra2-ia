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

using System.Linq;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Bot da IA ra2-ia: grava periodicamente o estado da partida (economia, unidades, prédios) em ia.log.",
		"Serve de base para medir o bot por regras e, depois, gerar dados para aprendizado.")]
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

		readonly World world;
		readonly Player player;
		PlayerResources resources;
		int ticksUntilNext;

		public IaTelemetryBotModule(Actor self, IaTelemetryBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			resources = self.Trait<PlayerResources>();
			if (!channelCreated)
			{
				Log.AddChannel(Channel, "ia.log");
				channelCreated = true;
			}

			base.Created(self);
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--ticksUntilNext > 0)
				return;

			ticksUntilNext = Info.Interval;

			var own = world.Actors.Where(a => a.Owner == player && !a.IsDead && a.IsInWorld).ToList();
			var buildings = own.Count(a => a.Info.HasTraitInfo<BuildingInfo>());
			var units = own.Count(a => a.Info.HasTraitInfo<MobileInfo>());

			Log.Write(Channel, $"tick={world.WorldTick} player={player.PlayerName} cash={resources.Cash + resources.Resources} " +
				$"buildings={buildings} units={units} won={player.WinState}");
		}
	}
}
