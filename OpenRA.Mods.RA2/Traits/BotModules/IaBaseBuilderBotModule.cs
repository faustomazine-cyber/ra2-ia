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

using System;
using System.Collections.Generic;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Cópia do BaseBuilderBotModule do OpenRA com aberturas fixas (ra2-ia): nos primeiros minutos segue",
		"uma lista exata de prédios e unidades; depois volta às regras normais por pesos.")]
	public class IaBaseBuilderBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Tells the AI what building types are considered construction yards.")]
		public readonly HashSet<string> ConstructionYardTypes = new();

		[Desc("Tells the AI what building types are considered vehicle production facilities.")]
		public readonly HashSet<string> VehiclesFactoryTypes = new();

		[Desc("Tells the AI what building types are considered refineries.")]
		public readonly HashSet<string> RefineryTypes = new();

		[Desc("Tells the AI what building types are considered power plants.")]
		public readonly HashSet<string> PowerTypes = new();

		[Desc("Tells the AI what building types are considered infantry production facilities.")]
		public readonly HashSet<string> BarracksTypes = new();

		[Desc("Tells the AI what building types are considered production facilities.")]
		public readonly HashSet<string> ProductionTypes = new();

		[Desc("Tells the AI what building types are considered naval production facilities.")]
		public readonly HashSet<string> NavalProductionTypes = new();

		[Desc("Tells the AI what building types are considered silos (resource storage).")]
		public readonly HashSet<string> SiloTypes = new();

		[Desc("Tells the AI what building types are considered defenses.")]
		public readonly HashSet<string> DefenseTypes = new();

		[Desc("Production queues AI uses for buildings.")]
		public readonly HashSet<string> BuildingQueues = new() { "Building" };

		[Desc("Production queues AI uses for defenses.")]
		public readonly HashSet<string> DefenseQueues = new() { "Defense" };

		[Desc("Minimum distance in cells from center of the base when checking for building placement.")]
		public readonly int MinBaseRadius = 2;

		[Desc("Radius in cells around the center of the base to expand.")]
		public readonly int MaxBaseRadius = 20;

		[Desc("Minimum excess power the AI should try to maintain.")]
		public readonly int MinimumExcessPower = 0;

		[Desc("The targeted excess power the AI tries to maintain cannot rise above this.")]
		public readonly int MaximumExcessPower = 0;

		[Desc("Increase maintained excess power by this amount for every ExcessPowerIncreaseThreshold of base buildings.")]
		public readonly int ExcessPowerIncrement = 0;

		[Desc("Increase maintained excess power by ExcessPowerIncrement for every N base buildings.")]
		public readonly int ExcessPowerIncreaseThreshold = 1;

		[Desc("Number of refineries to build before building a barracks.")]
		public readonly int InititalMinimumRefineryCount = 1;

		[Desc("Number of refineries to build additionally after building a barracks.")]
		public readonly int AdditionalMinimumRefineryCount = 1;

		[Desc("Additional delay (in ticks) between structure production checks when there is no active production.",
			"StructureProductionRandomBonusDelay is added to this.")]
		public readonly int StructureProductionInactiveDelay = 125;

		[Desc("Additional delay (in ticks) added between structure production checks when actively building things.",
			"Note: this should be at least as large as the typical order latency to avoid duplicated build choices.")]
		public readonly int StructureProductionActiveDelay = 25;

		[Desc("A random delay (in ticks) of up to this is added to active/inactive production delays.")]
		public readonly int StructureProductionRandomBonusDelay = 10;

		[Desc("Delay (in ticks) until retrying to build structure after the last 3 consecutive attempts failed.")]
		public readonly int StructureProductionResumeDelay = 1500;

		[Desc("After how many failed attempts to place a structure should AI give up and wait",
			"for StructureProductionResumeDelay before retrying.")]
		public readonly int MaximumFailedPlacementAttempts = 3;

		[Desc("How many randomly chosen cells with resources to check when deciding refinery placement.")]
		public readonly int MaxResourceCellsToCheck = 3;

		[Desc("Delay (in ticks) until rechecking for new BaseProviders.")]
		public readonly int CheckForNewBasesDelay = 1500;

		[Desc("Chance that the AI will place the defenses in the direction of the closest enemy building.")]
		public readonly int PlaceDefenseTowardsEnemyChance = 100;

		[Desc("Minimum range at which to build defensive structures near a combat hotspot.")]
		public readonly int MinimumDefenseRadius = 5;

		[Desc("Maximum range at which to build defensive structures near a combat hotspot.")]
		public readonly int MaximumDefenseRadius = 20;

		[Desc("Try to build another production building if there is too much cash.")]
		public readonly int NewProductionCashThreshold = 5000;

		[Desc("Radius in cells around a factory scanned for rally points by the AI.")]
		public readonly int RallyPointScanRadius = 8;

		[Desc("Radius in cells around each building with ProvideBuildableArea",
			"to check for a 3x3 area of water where naval structures can be built.",
			"Should match maximum adjacency of naval structures.")]
		public readonly int CheckForWaterRadius = 8;

		[Desc("Terrain types which are considered water for base building purposes.")]
		public readonly HashSet<string> WaterTerrainTypes = new() { "Water" };

		[Desc("What buildings to the AI should build.", "What integer percentage of the total base must be this type of building.")]
		public readonly Dictionary<string, int> BuildingFractions = null;

		[Desc("What buildings should the AI have a maximum limit to build.")]
		public readonly Dictionary<string, int> BuildingLimits = null;

		[Desc("When should the AI start building specific buildings.")]
		public readonly Dictionary<string, int> BuildingDelays = null;

		[Desc("Aberturas: nome -> lista de passos. Cada passo é um ator ou alternativas separadas por | (ex.: gapowr|napowr);",
			"vale o primeiro que o jogador puder produzir. Prédios saem um por vez; unidades entram na fila e a lista segue.")]
		public readonly Dictionary<string, string[]> Openings = new();

		[Desc("Abertura fixa. Vazio = sorteia entre Openings. A variável de ambiente RA2IA_OPENING tem prioridade (para medições).")]
		public readonly string Opening = "";

		[Desc("A abertura termina à força depois deste tick.")]
		public readonly int OpeningTimeout = 12000;

		[Desc("Um passo que não fica disponível neste tempo é pulado.")]
		public readonly int OpeningStepTimeout = 1500;

		[Desc("Prédio atacado depois deste tick encerra a abertura (emergência).")]
		public readonly int OpeningEmergencyAfter = 1500;

		public override object Create(ActorInitializer init) { return new IaBaseBuilderBotModule(init.Self, this); }
	}

	public class IaBaseBuilderBotModule : ConditionalTrait<IaBaseBuilderBotModuleInfo>, IGameSaveTraitData,
		IBotTick, IBotPositionsUpdated, IBotRespondToAttack, IBotRequestPauseUnitProduction
	{
		public CPos GetRandomBaseCenter()
		{
			var randomConstructionYard = world.Actors.Where(a => a.Owner == player &&
				Info.ConstructionYardTypes.Contains(a.Info.Name))
				.RandomOrDefault(world.LocalRandom);

			return randomConstructionYard?.Location ?? initialBaseCenter;
		}

		public CPos DefenseCenter { get; private set; }

		readonly World world;
		readonly Player player;
		PowerManager playerPower;
		PlayerResources playerResources;
		IResourceLayer resourceLayer;
		IBotPositionsUpdated[] positionsUpdatedModules;
		CPos initialBaseCenter;
		readonly List<IaBaseBuilderQueueManager> builders = new();

		public IaBaseBuilderBotModule(Actor self, IaBaseBuilderBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		protected override void Created(Actor self)
		{
			playerPower = self.Owner.PlayerActor.TraitOrDefault<PowerManager>();
			playerResources = self.Owner.PlayerActor.Trait<PlayerResources>();
			resourceLayer = self.World.WorldActor.TraitOrDefault<IResourceLayer>();
			positionsUpdatedModules = self.Owner.PlayerActor.TraitsImplementing<IBotPositionsUpdated>().ToArray();
		}

		protected override void TraitEnabled(Actor self)
		{
			foreach (var building in Info.BuildingQueues)
				builders.Add(new IaBaseBuilderQueueManager(this, building, player, playerPower, playerResources, resourceLayer));
			foreach (var defense in Info.DefenseQueues)
				builders.Add(new IaBaseBuilderQueueManager(this, defense, player, playerPower, playerResources, resourceLayer));
		}

		void IBotPositionsUpdated.UpdatedBaseCenter(CPos newLocation)
		{
			initialBaseCenter = newLocation;
		}

		void IBotPositionsUpdated.UpdatedDefenseCenter(CPos newLocation)
		{
			DefenseCenter = newLocation;
		}

		bool IBotRequestPauseUnitProduction.PauseUnitProduction => !IsTraitDisabled && (OpeningActive || !HasAdequateRefineryCount);

		// --- Abertura fixa (ra2-ia) ---
		string openingName;
		string[] openingSteps;
		int openingIndex, openingStepTick;
		bool openingChosen;
		string pendingBuilding, pendingQueue;

		public bool OpeningActive => openingSteps != null && openingIndex < openingSteps.Length;

		void OpeningLog(string text)
		{
			Log.Write("ia", $"ABERTURA tick={world.WorldTick} player={player.PlayerName} {text}");
		}

		void EndOpening(string reason)
		{
			if (!OpeningActive)
				return;

			OpeningLog($"fim abertura={openingName} motivo={reason} passo={openingIndex}/{openingSteps.Length}");
			openingIndex = openingSteps.Length;
			pendingBuilding = null;
		}

		void ChooseOpening()
		{
			openingChosen = true;
			if (Info.Openings.Count == 0)
				return;

			var env = System.Environment.GetEnvironmentVariable("RA2IA_OPENING");
			if (!string.IsNullOrEmpty(env) && Info.Openings.ContainsKey(env))
				openingName = env;
			else if (!string.IsNullOrEmpty(Info.Opening) && Info.Openings.ContainsKey(Info.Opening))
				openingName = Info.Opening;
			else
				openingName = Info.Openings.Keys.OrderBy(k => k).ToList().Random(world.LocalRandom);

			openingSteps = Info.Openings[openingName];
			openingStepTick = world.WorldTick;
			OpeningLog($"inicio abertura={openingName} passos={string.Join(",", openingSteps)}");
		}

		(string Name, ProductionQueue Queue) ResolveStep(string step)
		{
			foreach (var name in step.Split('|').Select(s => s.Trim()))
			{
				if (!world.Map.Rules.Actors.TryGetValue(name, out var info))
					continue;

				var buildable = info.TraitInfoOrDefault<BuildableInfo>();
				if (buildable == null)
					continue;

				foreach (var q in buildable.Queue)
				{
					var queue = AIUtils.FindQueues(player, q).FirstOrDefault(pq => pq.BuildableItems().Any(b => b.Name == name));
					if (queue != null)
						return (name, queue);
				}
			}

			return (null, null);
		}

		void TickOpening(IBot bot)
		{
			if (!openingChosen)
				ChooseOpening();

			if (!OpeningActive)
				return;

			if (world.WorldTick > Info.OpeningTimeout)
			{
				EndOpening("tempo");
				return;
			}

			// Um prédio por vez: espera a fila de construção pegar o prédio pendente
			if (pendingBuilding != null)
				return;

			while (OpeningActive)
			{
				var step = openingSteps[openingIndex];
				if (step.StartsWith("!", StringComparison.Ordinal))
				{
					if (!OpeningCommand(bot, step))
						return;

					openingIndex++;
					openingStepTick = world.WorldTick;
					continue;
				}

				var (name, queue) = ResolveStep(step);
				if (name == null)
				{
					if (world.WorldTick - openingStepTick > Info.OpeningStepTimeout)
					{
						OpeningLog($"pulado passo={openingIndex} item={step}");
						openingIndex++;
						openingStepTick = world.WorldTick;
						continue;
					}

					return;
				}

				if (world.Map.Rules.Actors[name].HasTraitInfo<BuildingInfo>())
				{
					pendingBuilding = name;
					pendingQueue = queue.Info.Type;
					return;
				}

				bot.QueueOrder(Order.StartProduction(queue.Actor, name, 1));
				OpeningLog($"passo={openingIndex} unidade={name}");
				openingIndex++;
				openingStepTick = world.WorldTick;
			}

			if (!OpeningActive)
				EndOpening("completa");
		}

		bool IsArmy(Actor a)
		{
			return !a.IsDead && a.IsInWorld && a.Owner == player && a.Info.HasTraitInfo<MobileInfo>()
				&& a.Info.HasTraitInfo<AttackBaseInfo>() && !a.Info.HasTraitInfo<HarvesterInfo>() && !a.Info.HasTraitInfo<BaseBuildingInfo>();
		}

		// Comandos da abertura: "!ataque-coletores:N" espera N unidades de combate e ataca os coletores inimigos.
		// Devolve true quando o passo terminou.
		bool OpeningCommand(IBot bot, string step)
		{
			var parts = step[1..].Split(':');
			var needed = parts.Length > 1 && int.TryParse(parts[1], out var n) ? n : 8;
			var army = world.Actors.Where(IsArmy).ToList();
			if (army.Count < needed)
				return false;

			var center = new WPos((int)army.Average(a => (long)a.CenterPosition.X), (int)army.Average(a => (long)a.CenterPosition.Y), 0);
			var targets = world.Actors.Where(a => !a.IsDead && a.IsInWorld && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy
				&& (parts[0] == "ataque-coletores" ? a.Info.HasTraitInfo<HarvesterInfo>() : a.Info.HasTraitInfo<BuildingInfo>()));
			var target = targets.ClosestTo(center)
				?? world.Actors.Where(a => !a.IsDead && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy && a.Info.HasTraitInfo<BuildingInfo>()).ClosestTo(center);
			if (target == null)
				return true;

			foreach (var a in army)
				bot.QueueOrder(new Order("AttackMove", a, Target.FromCell(world, target.Location), false));

			OpeningLog($"passo={openingIndex} comando={step} unidades={army.Count} alvo={target.Info.Name}");
			return true;
		}

		// Chamado pela fila de construção: devolve o prédio da abertura para esta fila, se houver
		public ActorInfo TakeOpeningBuilding(ProductionQueue queue)
		{
			if (pendingBuilding == null || queue.Info.Type != pendingQueue || !queue.BuildableItems().Any(b => b.Name == pendingBuilding))
				return null;

			// Sem energia, a base inteira fica lenta: encaixa uma usina antes do próximo passo
			if (playerPower != null && playerPower.ExcessPower < 0 && !Info.PowerTypes.Contains(pendingBuilding))
			{
				var power = queue.BuildableItems().Where(b => Info.PowerTypes.Contains(b.Name))
					.MaxByOrDefault(b => b.TraitInfos<PowerInfo>().Where(i => i.EnabledByDefault).Sum(p => p.Amount));
				if (power != null)
				{
					OpeningLog($"passo={openingIndex} energia-extra={power.Name}");
					return power;
				}
			}

			var info = world.Map.Rules.Actors[pendingBuilding];
			OpeningLog($"passo={openingIndex} predio={pendingBuilding}");
			pendingBuilding = null;
			openingIndex++;
			openingStepTick = world.WorldTick;
			if (!OpeningActive)
				EndOpening("completa");

			return info;
		}

		void IBotTick.BotTick(IBot bot)
		{
			SetRallyPointsForNewProductionBuildings(bot);
			TickOpening(bot);

			foreach (var b in builders)
				b.Tick(bot);
		}

		void IBotRespondToAttack.RespondToAttack(IBot bot, Actor self, AttackInfo e)
		{
			if (e.Attacker == null || e.Attacker.Disposed)
				return;

			if (e.Attacker.Owner.RelationshipWith(self.Owner) != PlayerRelationship.Enemy)
				return;

			if (!e.Attacker.Info.HasTraitInfo<ITargetableInfo>())
				return;

			if (OpeningActive && self.Info.HasTraitInfo<BuildingInfo>() && world.WorldTick > Info.OpeningEmergencyAfter)
				EndOpening("ataque");

			// Protect buildings
			if (self.Info.HasTraitInfo<BuildingInfo>())
				foreach (var n in positionsUpdatedModules)
					n.UpdatedDefenseCenter(e.Attacker.Location);
		}

		void SetRallyPointsForNewProductionBuildings(IBot bot)
		{
			foreach (var rp in world.ActorsWithTrait<RallyPoint>())
			{
				if (rp.Actor.Owner != player)
					continue;

				if (rp.Trait.Path.Count == 0 || !IsRallyPointValid(rp.Trait.Path[0], rp.Actor.Info.TraitInfoOrDefault<BuildingInfo>()))
				{
					bot.QueueOrder(new Order("SetRallyPoint", rp.Actor, Target.FromCell(world, ChooseRallyLocationNear(rp.Actor)), false)
					{
						SuppressVisualFeedback = true
					});
				}
			}
		}

		// Won't work for shipyards...
		CPos ChooseRallyLocationNear(Actor producer)
		{
			var possibleRallyPoints = world.Map.FindTilesInCircle(producer.Location, Info.RallyPointScanRadius)
				.Where(c => IsRallyPointValid(c, producer.Info.TraitInfoOrDefault<BuildingInfo>()));

			if (!possibleRallyPoints.Any())
			{
				AIUtils.BotDebug("{0} has no possible rallypoint near {1}", producer.Owner, producer.Location);
				return producer.Location;
			}

			return possibleRallyPoints.Random(world.LocalRandom);
		}

		bool IsRallyPointValid(CPos x, BuildingInfo info)
		{
			return info != null && world.IsCellBuildable(x, null, info);
		}

		// Require at least one refinery, unless we can't build it.
		public bool HasAdequateRefineryCount =>
			Info.RefineryTypes.Count == 0 ||
			AIUtils.CountBuildingByCommonName(Info.RefineryTypes, player) >= MinimumRefineryCount ||
			AIUtils.CountBuildingByCommonName(Info.PowerTypes, player) == 0 ||
			AIUtils.CountBuildingByCommonName(Info.ConstructionYardTypes, player) == 0;

		int MinimumRefineryCount => AIUtils.CountBuildingByCommonName(Info.BarracksTypes, player) > 0 ? Info.InititalMinimumRefineryCount + Info.AdditionalMinimumRefineryCount : Info.InititalMinimumRefineryCount;

		List<MiniYamlNode> IGameSaveTraitData.IssueTraitData(Actor self)
		{
			if (IsTraitDisabled)
				return null;

			return new List<MiniYamlNode>()
			{
				new MiniYamlNode("InitialBaseCenter", FieldSaver.FormatValue(initialBaseCenter)),
				new MiniYamlNode("DefenseCenter", FieldSaver.FormatValue(DefenseCenter))
			};
		}

		void IGameSaveTraitData.ResolveTraitData(Actor self, List<MiniYamlNode> data)
		{
			if (self.World.IsReplay)
				return;

			var initialBaseCenterNode = data.FirstOrDefault(n => n.Key == "InitialBaseCenter");
			if (initialBaseCenterNode != null)
				initialBaseCenter = FieldLoader.GetValue<CPos>("InitialBaseCenter", initialBaseCenterNode.Value.Value);

			var defenseCenterNode = data.FirstOrDefault(n => n.Key == "DefenseCenter");
			if (defenseCenterNode != null)
				DefenseCenter = FieldLoader.GetValue<CPos>("DefenseCenter", defenseCenterNode.Value.Value);
		}
	}
}
