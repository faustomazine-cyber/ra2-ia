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
using System.Globalization;
using System.Linq;
using OpenRA.Mods.Common;
using OpenRA.Mods.Common.FileFormats;
using OpenRA.Mods.Common.Traits;
using OpenRA.Traits;

namespace OpenRA.Mods.RA2.Traits
{
	[Desc("Recria a IA de escaramuça do Red Alert 2 original: lê em tempo de execução o ai.ini e o rules.ini do jogo",
		"instalado (via os pacotes .mix montados pelo mod) e executa AITriggerTypes, TeamTypes, TaskForces e ScriptTypes.",
		"Nenhum arquivo do jogo é copiado para o mod: só este interpretador.")]
	public class Ra2ScriptedAiBotModuleInfo : ConditionalTraitInfo
	{
		[Desc("Arquivo de IA do jogo original, procurado nos pacotes montados.")]
		public readonly string AiIni = "ai.ini";

		[Desc("Arquivo de regras do jogo original (para a lista [BuildingTypes]).")]
		public readonly string RulesIni = "rules.ini";

		[Desc("Dificuldade: 0 = fácil, 1 = média, 2 = difícil (Brutal).")]
		public readonly int Difficulty = 2;

		[Desc("Ticks entre a criação de times novos.")]
		public readonly int TeamDelay = 300;

		[Desc("Ticks entre atualizações dos times (recrutamento, produção, scripts).")]
		public readonly int UpdateInterval = 15;

		[Desc("Um time que não se completa neste tempo parte com o que tem (se tiver metade) ou é desfeito.")]
		public readonly int UnfilledTeamTimeout = 3000;

		[Desc("Máximo de times sendo montados ao mesmo tempo.")]
		public readonly int MaxForming = 2;

		[Desc("Ticks por unidade de tempo da ação 'guardar área' (5).")]
		public readonly int GuardTicksPerUnit = 60;

		[Desc("Nomes de unidades do ai.ini que têm outro nome no mod.")]
		public readonly Dictionary<string, string> UnitAliases = new();

		[Desc("Facção do mod -> nome da casa no ai.ini.")]
		public readonly Dictionary<string, string> HouseNames = new()
		{
			{ "america", "Americans" }, { "korea", "Alliance" }, { "france", "French" }, { "germany", "Germans" },
			{ "england", "British" }, { "libya", "Africans" }, { "iraq", "Arabs" }, { "cuba", "Confederation" }, { "russia", "Russians" }
		};

		public override object Create(ActorInitializer init) { return new Ra2ScriptedAiBotModule(init.Self, this); }
	}

	public class Ra2ScriptedAiBotModule : ConditionalTrait<Ra2ScriptedAiBotModuleInfo>, IBotTick
	{
		sealed class TaskForce
		{
			public string Name;
			public readonly List<(int Count, string Unit)> Units = new();
		}

		sealed class TeamType
		{
			public string Id, Name;
			public TaskForce TaskForce;
			public List<(int Action, int Arg)> Script = new();
			public int Max = 1;
		}

		sealed class Trigger
		{
			public string Name;
			public TeamType Team1, Team2;
			public string House;
			public int Condition, Amount, Operator, Side;
			public string Object;
			public float Weight;
		}

		sealed class Team
		{
			public TeamType Type;
			public readonly List<Actor> Members = new();
			public bool Started;
			public int CreatedTick, Line, LineTick, LastOrderTick;
			public Actor Target;
			public CPos? Destination;
		}

		readonly World world;
		readonly Player player;
		readonly List<Trigger> triggers = new();
		readonly List<Team> teams = new();
		readonly HashSet<Actor> assigned = new();
		readonly List<string> buildingTypes = new();
		bool loaded;
		int teamTicks, updateTicks;

		public Ra2ScriptedAiBotModule(Actor self, Ra2ScriptedAiBotModuleInfo info)
			: base(info)
		{
			world = self.World;
			player = self.Owner;
		}

		void Write(string text)
		{
			Log.Write("ia", $"BRUTAL tick={world.WorldTick} player={player.PlayerName} {text}");
		}

		string MapUnit(string unit)
		{
			var u = unit.ToLowerInvariant();
			return Info.UnitAliases.TryGetValue(u, out var a) ? a : u;
		}

		static int ParseInt(string s, int def = 0)
		{
			return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : def;
		}

		void Load()
		{
			loaded = true;
			var fs = Game.ModData.DefaultFileSystem;
			if (!fs.Exists(Info.AiIni))
			{
				Write($"erro: {Info.AiIni} não encontrado nos pacotes do jogo");
				return;
			}

			var ai = new IniFile(fs.Open(Info.AiIni));
			if (fs.Exists(Info.RulesIni))
			{
				var rules = new IniFile(fs.Open(Info.RulesIni));
				foreach (var kv in rules.GetSection("BuildingTypes", true))
					buildingTypes.Add(kv.Value.ToLowerInvariant());
			}

			var taskForces = new Dictionary<string, TaskForce>();
			foreach (var kv in ai.GetSection("TaskForces", true))
			{
				var s = ai.GetSection(kv.Value, true);
				var tf = new TaskForce { Name = s.GetValue("Name", kv.Value) };
				foreach (var e in s)
				{
					if (!int.TryParse(e.Key, out _))
						continue;

					var parts = e.Value.Split(',');
					if (parts.Length >= 2)
					{
						var unit = MapUnit(parts[1].Trim());
						if (world.Map.Rules.Actors.ContainsKey(unit))
							tf.Units.Add((ParseInt(parts[0]), unit));
					}
				}

				taskForces[kv.Value.ToLowerInvariant()] = tf;
			}

			var scripts = new Dictionary<string, List<(int, int)>>();
			foreach (var kv in ai.GetSection("ScriptTypes", true))
			{
				var s = ai.GetSection(kv.Value, true);
				var list = new List<(int, int)>();
				foreach (var e in s.Where(e => int.TryParse(e.Key, out _)).OrderBy(e => ParseInt(e.Key)))
				{
					var parts = e.Value.Split(',');
					list.Add((ParseInt(parts[0]), parts.Length > 1 ? ParseInt(parts[1]) : 0));
				}

				scripts[kv.Value.ToLowerInvariant()] = list;
			}

			var teamTypes = new Dictionary<string, TeamType>();
			foreach (var kv in ai.GetSection("TeamTypes", true))
			{
				var s = ai.GetSection(kv.Value, true);
				var tt = new TeamType { Id = kv.Value, Name = s.GetValue("Name", kv.Value), Max = Math.Max(1, ParseInt(s.GetValue("Max", "1"), 1)) };
				taskForces.TryGetValue(s.GetValue("TaskForce", "").ToLowerInvariant(), out tt.TaskForce);
				if (scripts.TryGetValue(s.GetValue("Script", "").ToLowerInvariant(), out var sc))
					tt.Script = sc;

				if (tt.TaskForce != null && tt.TaskForce.Units.Count > 0)
					teamTypes[kv.Value.ToLowerInvariant()] = tt;
			}

			var difficultyField = 15 + Info.Difficulty;
			foreach (var kv in ai.GetSection("AITriggerTypes", true))
			{
				var p = kv.Value.Split(',');
				if (p.Length < 18 || p[10].Trim() != "1" || p[difficultyField].Trim() != "1")
					continue;

				if (!teamTypes.TryGetValue(p[1].Trim().ToLowerInvariant(), out var team1))
					continue;

				teamTypes.TryGetValue(p[14].Trim().ToLowerInvariant(), out var team2);
				var cmp = p[6].Trim();
				var t = new Trigger
				{
					Name = p[0].Trim(),
					Team1 = team1,
					Team2 = team2,
					House = p[2].Trim(),
					Condition = ParseInt(p[4], -1),
					Object = p[5].Trim().ToLowerInvariant(),
					Amount = cmp.Length >= 16 ? LittleEndian(cmp[..8]) : 0,
					Operator = cmp.Length >= 16 ? LittleEndian(cmp.Substring(8, 8)) : 3,
					Weight = float.TryParse(p[7], NumberStyles.Float, CultureInfo.InvariantCulture, out var w) ? w : 10f,
					Side = ParseInt(p[12])
				};

				triggers.Add(t);
			}

			Write($"carregado taskforces={taskForces.Count} teams={teamTypes.Count} triggers={triggers.Count} buildings={buildingTypes.Count}");
		}

		static int LittleEndian(string hex)
		{
			var v = 0;
			for (var i = 3; i >= 0; i--)
				v = (v << 8) | int.Parse(hex.Substring(i * 2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
			return v;
		}

		static bool Compare(int value, int op, int amount)
		{
			return op switch
			{
				0 => value < amount,
				1 => value <= amount,
				2 => value == amount,
				3 => value >= amount,
				4 => value > amount,
				5 => value != amount,
				_ => false
			};
		}

		IEnumerable<Player> Enemies()
		{
			return world.Players.Where(p => p.Playable && !p.NonCombatant && p.WinState == WinState.Undefined
				&& player.RelationshipWith(p) == PlayerRelationship.Enemy);
		}

		int Count(IEnumerable<Player> owners, string type)
		{
			var set = owners.ToHashSet();
			return world.Actors.Count(a => !a.IsDead && set.Contains(a.Owner) && a.Info.Name == type);
		}

		bool ConditionHolds(Trigger t)
		{
			// Lado: 0 = todos, 1 = Aliados, 2 = Soviéticos
			var side = player.Faction.Side;
			if (t.Side == 1 && side != "Allies")
				return false;

			if (t.Side == 2 && side != "Soviets")
				return false;

			if (t.House != "<all>" && t.House != "<none>"
				&& (!Info.HouseNames.TryGetValue(player.Faction.InternalName, out var house) || !string.Equals(house, t.House, StringComparison.OrdinalIgnoreCase)))
				return false;

			var obj = t.Object == "<none>" ? null : MapUnit(t.Object);
			switch (t.Condition)
			{
				case -1:
					return true;
				case 0:
					return obj == null ? Compare(0, t.Operator, t.Amount) : Enemies().Any(e => Compare(Count(new[] { e }, obj), t.Operator, t.Amount));
				case 1:
					return Compare(obj == null ? 0 : Count(new[] { player }, obj), t.Operator, t.Amount);
				case 2:
					return Enemies().Any(e => e.PlayerActor.TraitOrDefault<PowerManager>()?.PowerState != PowerState.Normal);
				case 3:
					return Enemies().Any(e => e.PlayerActor.TraitOrDefault<PowerManager>()?.PowerState == PowerState.Critical);
				case 4:
					return Enemies().Any(e =>
					{
						var r = e.PlayerActor.TraitOrDefault<PlayerResources>();
						return r != null && Compare(r.Cash + r.Resources, t.Operator, t.Amount);
					});
				case 7:
					return obj != null && Compare(Count(world.Players.Where(p => p.NonCombatant), obj), t.Operator, t.Amount);
				default:
					return false;
			}
		}

		void IBotTick.BotTick(IBot bot)
		{
			if (!loaded)
				Load();

			if (triggers.Count == 0)
				return;

			if (--teamTicks <= 0)
			{
				teamTicks = Info.TeamDelay;
				CreateTeam();
			}

			if (--updateTicks <= 0)
			{
				updateTicks = Info.UpdateInterval;
				UpdateTeams(bot);
			}
		}

		void CreateTeam()
		{
			if (teams.Count(t => !t.Started) >= Info.MaxForming)
				return;

			var eligible = triggers.Where(t => teams.Count(x => x.Type == t.Team1) < t.Team1.Max && ConditionHolds(t)).ToList();
			if (eligible.Count == 0)
				return;

			var total = eligible.Sum(t => t.Weight);
			var roll = world.LocalRandom.NextFloat() * total;
			var chosen = eligible.Last();
			foreach (var t in eligible)
			{
				roll -= t.Weight;
				if (roll <= 0)
				{
					chosen = t;
					break;
				}
			}

			AddTeam(chosen.Team1, chosen.Name);
			if (chosen.Team2 != null && teams.Count(x => x.Type == chosen.Team2) < chosen.Team2.Max)
				AddTeam(chosen.Team2, chosen.Name);
		}

		void AddTeam(TeamType type, string trigger)
		{
			teams.Add(new Team { Type = type, CreatedTick = world.WorldTick });
			Write($"time={type.Name} gatilho={trigger} unidades={string.Join(",", type.TaskForce.Units.Select(u => $"{u.Count}x{u.Unit}"))}");
		}

		bool IsUsable(Actor a)
		{
			return a != null && !a.IsDead && a.IsInWorld && a.Owner == player;
		}

		void UpdateTeams(IBot bot)
		{
			foreach (var t in teams)
			{
				t.Members.RemoveAll(a => !IsUsable(a));
				assigned.RemoveWhere(a => !IsUsable(a));
			}

			// 1) Recrutar e produzir para os times em formação
			var forming = teams.Where(t => !t.Started).ToList();
			var demand = new Dictionary<string, int>();
			foreach (var t in forming)
			{
				foreach (var (count, unit) in t.Type.TaskForce.Units)
				{
					var missing = count - t.Members.Count(m => m.Info.Name == unit);
					if (missing <= 0)
						continue;

					var idle = world.Actors.Where(a => IsUsable(a) && a.Info.Name == unit && !assigned.Contains(a) && a.IsIdle).Take(missing).ToList();
					foreach (var a in idle)
					{
						t.Members.Add(a);
						assigned.Add(a);
					}

					missing -= idle.Count;
					if (missing > 0)
						demand[unit] = demand.GetValueOrDefault(unit) + missing;
				}

				var complete = t.Type.TaskForce.Units.All(u => t.Members.Count(m => m.Info.Name == u.Unit) >= u.Count);
				var needed = t.Type.TaskForce.Units.Sum(u => u.Count);
				if (complete || (world.WorldTick - t.CreatedTick > Info.UnfilledTeamTimeout && t.Members.Count * 2 >= needed))
				{
					t.Started = true;
					t.LineTick = world.WorldTick;
					Write($"parte time={t.Type.Name} membros={t.Members.Count}/{needed}");
				}
				else if (world.WorldTick - t.CreatedTick > Info.UnfilledTeamTimeout)
				{
					Release(t);
					t.Type = null;
				}
			}

			teams.RemoveAll(t => t.Type == null);
			Produce(bot, demand);

			// 2) Executar os scripts dos times em ação
			foreach (var t in teams.Where(t => t.Started).ToList())
				RunScript(bot, t);

			teams.RemoveAll(t => t.Type == null);
		}

		void Release(Team t)
		{
			foreach (var a in t.Members)
				assigned.Remove(a);

			t.Members.Clear();
		}

		void Produce(IBot bot, Dictionary<string, int> demand)
		{
			foreach (var (unit, count) in demand)
			{
				var info = world.Map.Rules.Actors[unit];
				var buildable = info.TraitInfoOrDefault<BuildableInfo>();
				if (buildable == null)
					continue;

				foreach (var queueType in buildable.Queue)
				{
					var queue = AIUtils.FindQueues(player, queueType)
						.FirstOrDefault(q => q.BuildableItems().Any(b => b.Name == unit));
					if (queue == null)
						continue;

					var queued = queue.AllQueued().Count(i => i.Item == unit);
					if (queued < Math.Min(count, 2) && queue.AllQueued().Count() < 3)
						bot.QueueOrder(Order.StartProduction(queue.Actor, unit, 1));

					break;
				}
			}
		}

		WPos Center(Team t)
		{
			return new WPos((int)t.Members.Average(a => (long)a.CenterPosition.X), (int)t.Members.Average(a => (long)a.CenterPosition.Y), 0);
		}

		CPos? BaseCenter(Player p)
		{
			var b = world.Actors.Where(a => !a.IsDead && a.Owner == p && a.Info.HasTraitInfo<BuildingInfo>()).ToList();
			if (b.Count == 0)
				return null;

			return world.Map.CellContaining(new WPos((int)b.Average(a => (long)a.CenterPosition.X), (int)b.Average(a => (long)a.CenterPosition.Y), 0));
		}

		Player ClosestEnemy(WPos from)
		{
			return Enemies().Select(e => (e, c: BaseCenter(e))).Where(x => x.c != null)
				.OrderBy(x => (world.Map.CenterOfCell(x.c.Value) - from).HorizontalLengthSquared).Select(x => x.e).FirstOrDefault();
		}

		bool MatchesQuarry(Actor a, int quarry)
		{
			var building = a.Info.HasTraitInfo<BuildingInfo>();
			switch (quarry)
			{
				case 2: return building;
				case 3: return a.Info.HasTraitInfo<HarvesterInfo>();
				case 4: return a.Info.HasTraitInfo<MobileInfo>() && a.Info.HasTraitInfo<TakeCoverInfo>();
				case 5: return a.Info.HasTraitInfo<MobileInfo>() && !a.Info.HasTraitInfo<TakeCoverInfo>();
				case 6: return building && a.Info.HasTraitInfo<ProductionInfo>();
				case 7: return building && a.Info.HasTraitInfo<AttackBaseInfo>();
				case 9: return building && a.Info.HasTraitInfo<PowerInfo>() && a.Info.TraitInfos<PowerInfo>().Any(p => p.Amount > 0);
				default: return true;
			}
		}

		bool IsEnemyTarget(Actor a)
		{
			return !a.IsDead && a.IsInWorld && player.RelationshipWith(a.Owner) == PlayerRelationship.Enemy
				&& a.Owner.Playable && !a.Info.HasTraitInfo<HuskInfo>() && !a.GetEnabledTargetTypes().IsEmpty;
		}

		string BuildingByIndex(int arg)
		{
			var idx = arg & 0xFFFF;
			return idx >= 0 && idx < buildingTypes.Count ? buildingTypes[idx] : null;
		}

		void Next(Team t)
		{
			t.Line++;
			t.LineTick = world.WorldTick;
			t.Target = null;
			t.Destination = null;
			t.LastOrderTick = 0;
		}

		void OrderAll(IBot bot, Team t, string order, Target target)
		{
			foreach (var a in t.Members)
				bot.QueueOrder(new Order(order, a, target, false));

			t.LastOrderTick = world.WorldTick;
		}

		void AttackTarget(IBot bot, Team t, Actor target)
		{
			if (t.Target != target || world.WorldTick - t.LastOrderTick > 150)
			{
				t.Target = target;
				OrderAll(bot, t, "Attack", Target.FromActor(target));
			}
		}

		bool MoveTo(IBot bot, Team t, CPos cell, int arriveCells = 6)
		{
			if (t.Destination != cell || world.WorldTick - t.LastOrderTick > 250)
			{
				t.Destination = cell;
				OrderAll(bot, t, "AttackMove", Target.FromCell(world, cell));
			}

			return (Center(t) - world.Map.CenterOfCell(cell)).HorizontalLengthSquared < WDist.FromCells(arriveCells).LengthSquared
				|| world.WorldTick - t.LineTick > 2500;
		}

		void RunScript(IBot bot, Team t)
		{
			if (t.Members.Count == 0 || t.Line >= t.Type.Script.Count)
			{
				Write($"fim time={t.Type.Name} membros={t.Members.Count}");
				Release(t);
				t.Type = null;
				return;
			}

			var (action, arg) = t.Type.Script[t.Line];
			var center = Center(t);
			switch (action)
			{
				case 0: // Atacar tipo de alvo
				case 11 when arg == 15: // Missão "caçar"
				{
					var quarry = action == 0 ? arg : 1;
					if (t.Target != null && IsEnemyTarget(t.Target))
					{
						AttackTarget(bot, t, t.Target);
						break;
					}

					var target = world.Actors.Where(a => IsEnemyTarget(a) && MatchesQuarry(a, quarry)).ClosestTo(center);
					if (target == null)
						Next(t);
					else
						AttackTarget(bot, t, target);

					break;
				}

				case 46: // Atacar prédio inimigo
				case 47: // Ir até prédio inimigo
				{
					var type = BuildingByIndex(arg);
					if (t.Target == null || !IsEnemyTarget(t.Target))
					{
						t.Target = type == null ? null : world.Actors.Where(a => IsEnemyTarget(a) && a.Info.Name == type).ClosestTo(center);
						t.LastOrderTick = 0;
					}

					if (t.Target == null)
					{
						Next(t);
						break;
					}

					if (action == 46)
						AttackTarget(bot, t, t.Target);
					else if (MoveTo(bot, t, t.Target.Location, 8))
						Next(t);

					break;
				}

				case 58: // Ir até prédio próprio
				{
					var type = BuildingByIndex(arg);
					var b = type == null ? null : world.Actors.Where(a => !a.IsDead && a.Owner == player && a.Info.Name == type).ClosestTo(center);
					if (b == null || MoveTo(bot, t, b.Location, 5))
						Next(t);

					break;
				}

				case 53: // Juntar perto da base inimiga
				{
					var enemy = ClosestEnemy(center);
					var mine = BaseCenter(player);
					var theirs = enemy == null ? null : BaseCenter(enemy);
					if (mine == null || theirs == null)
					{
						Next(t);
						break;
					}

					var from = world.Map.CenterOfCell(mine.Value);
					var to = world.Map.CenterOfCell(theirs.Value);
					var gather = world.Map.CellContaining(from + (to - from) * 2 / 3);
					if (MoveTo(bot, t, gather, 6))
						Next(t);

					break;
				}

				case 54: // Reagrupar na base
				{
					var mine = BaseCenter(player);
					if (mine == null || MoveTo(bot, t, mine.Value, 6))
						Next(t);

					break;
				}

				case 5: // Guardar área por um tempo
					if (world.WorldTick - t.LineTick > Math.Max(1, arg) * Info.GuardTicksPerUnit)
						Next(t);

					break;

				case 6: // Pular para a linha
					t.Line = Math.Max(0, arg - 1) - 1;
					Next(t);
					break;

				case 11: // Outras missões: guardar até o fim
					if (world.WorldTick - t.LineTick > 3000)
						Next(t);

					break;

				default: // Ações sem equivalente (transporte, superarmas, falas...): pular
					Next(t);
					break;
			}
		}
	}
}
