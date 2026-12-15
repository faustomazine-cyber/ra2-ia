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
	[Desc("Bot da IA ra2-ia: fecha a partida. Quando a força própria é bem maior que a do inimigo, quando o inimigo",
		"tem poucos prédios ou quando a partida passa do tempo-limite, manda o exército inteiro atacar diretamente",
		"o que o inimigo precisa perder para ser derrotado (prédios e MCVs), começando pelo mais próximo.")]
	public class IaFinisherBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Intervalo (em ticks) entre avaliações.")]
		public readonly int Interval = 75;

		[Desc("Atacar com tudo quando a força do exército for pelo menos esta razão (em %) da força inimiga.")]
		public readonly int StrengthRatioPercent = 150;

		[Desc("Atacar com tudo quando o inimigo tiver no máximo este número de alvos obrigatórios.")]
		public readonly int FewTargets = 3;

		[Desc("Depois deste tick, atacar com tudo se o exército tiver pelo menos MinArmy unidades (anti-empate).")]
		public readonly int StalemateTicks = 30000;

		[Desc("Tamanho mínimo do exército para iniciar o ataque final.")]
		public readonly int MinArmy = 20;

		[Desc("Unidades que nunca participam (coletores, MCVs, engenheiros, cães...).")]
		public readonly HashSet<string> ExcludedTypes = new();

		public override object Create(ActorInitializer init) { return new IaFinisherBotModule(init.Self, this); }
	}

	public class IaFinisherBotModule : ConditionalTrait<IaFinisherBotModuleInfo>, IBotTick
	{
		readonly World world;
		readonly Player player;
		int ticks;
		Actor currentTarget;
		bool active;

		public IaFinisherBotModule(Actor self, IaFinisherBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		static int Strength(Actor a)
		{
			var cost = a.Info.TraitInfoOrDefault<ValuedInfo>()?.Cost ?? 0;
			var health = a.TraitOrDefault<IHealth>();
			if (health == null || health.MaxHP == 0)
				return cost;

			return (int)((long)cost * health.HP / health.MaxHP);
		}

		bool IsArmy(Actor a)
		{
			return !a.IsDead && a.IsInWorld && !Info.ExcludedTypes.Contains(a.Info.Name)
				&& a.Info.HasTraitInfo<MobileInfo>() && a.Info.HasTraitInfo<AttackBaseInfo>()
				&& !a.Info.HasTraitInfo<HarvesterInfo>();
		}

		static bool IsRequiredTarget(Actor a)
		{
			if (a.IsDead || !a.IsInWorld)
				return false;

			var mbd = a.Info.TraitInfoOrDefault<MustBeDestroyedInfo>();
			return mbd != null && mbd.RequiredForShortGame;
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (--ticks > 0)
				return;

			ticks = Info.Interval;

			var enemies = world.Players.Where(p => p.Playable && !p.NonCombatant && p.WinState == WinState.Undefined
				&& player.RelationshipWith(p) == PlayerRelationship.Enemy).ToList();
			if (enemies.Count == 0)
				return;

			var myArmy = world.Actors.Where(a => a.Owner == player && IsArmy(a)).ToList();
			if (myArmy.Count == 0)
				return;

			var enemyActors = world.Actors.Where(a => enemies.Contains(a.Owner)).ToList();

			// Força inimiga = exército + defesas fixas (prédios que atacam)
			var enemyArmyStrength = enemyActors.Where(a => IsArmy(a) || (!a.IsDead && a.IsInWorld
				&& a.Info.HasTraitInfo<BuildingInfo>() && a.Info.HasTraitInfo<AttackBaseInfo>())).Sum(Strength);
			var myStrength = myArmy.Sum(Strength);
			var targets = enemyActors.Where(IsRequiredTarget).ToList();
			if (targets.Count == 0)
				return;

			// Histerese: depois de começar, só para se a força cair abaixo da inimiga
			var ratio = active ? 100 : Info.StrengthRatioPercent;
			var strong = myStrength * 100 >= enemyArmyStrength * ratio && myArmy.Count >= (active ? Info.MinArmy / 2 : Info.MinArmy);
			var fewLeft = targets.Count <= Info.FewTargets && myArmy.Count >= Info.MinArmy / 2;
			var stalemate = world.WorldTick >= Info.StalemateTicks && myArmy.Count >= Info.MinArmy;

			if (!strong && !fewLeft && !stalemate)
			{
				if (active)
					Log.Write("ia", $"FINALIZADOR tick={world.WorldTick} player={player.PlayerName} pausado forca={myStrength}/{enemyArmyStrength}");

				active = false;
				currentTarget = null;
				return;
			}

			// Alvo: o obrigatório mais próximo do centro do exército
			var center = new WPos((int)myArmy.Average(a => (long)a.CenterPosition.X), (int)myArmy.Average(a => (long)a.CenterPosition.Y), 0);
			var changed = false;
			if (currentTarget == null || !IsRequiredTarget(currentTarget))
			{
				currentTarget = targets.ClosestTo(center);
				changed = true;
			}

			if (!active || changed)
				Log.Write("ia", $"FINALIZADOR tick={world.WorldTick} player={player.PlayerName} alvo={currentTarget.Info.Name} " +
					$"motivo={(strong ? "forca" : fewLeft ? "poucos-alvos" : "anti-empate")} forca={myStrength}/{enemyArmyStrength} exercito={myArmy.Count} alvos={targets.Count}");

			active = true;
			var target = Target.FromActor(currentTarget);
			foreach (var a in myArmy)
			{
				// Reordena quem está parado, ou todos quando o alvo muda
				if (!changed && !a.IsIdle)
					continue;

				bot.QueueOrder(new Order("Attack", a, target, false));
			}
		}
	}
}
