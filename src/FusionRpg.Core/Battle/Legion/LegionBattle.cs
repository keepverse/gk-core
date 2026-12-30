using FusionRpg.Core.Battle.Legion;
using FusionRpg.Core.Battle.Timeline;
using FusionRpg.Core.Stats.Derived;

namespace FusionRpg.Core.Battle;

/// <summary>
/// Legion battle driver (fantasy legion slice, Wave 5): stack-versus-stack combat on
/// the hex board. This type owns the <b>loop</b> only — turn order by speed, movement
/// on hexes, target legality, wait/defend/retaliation bookkeeping — and never owns a
/// mechanism: every hit runs the ordinary basic-attack step into `DispatchHit`, so
/// stack scaling, shields, riders and the calculator are the engine's, unchanged.
/// Deterministic: same catalog, armies and seed replay byte-identically (all rolls
/// come from the run state's seeded streams; ordering ties break on setup index).
/// </summary>
public static partial class BattleEngine
{
    public sealed record LegionStackChoice(string UnitId, long Count);

    /// <param name="Decide">Optional per-activation override (interactive seam, Wave 6).
    /// Null = the built-in auto policy (move into reach, then attack).</param>
    public sealed record LegionBattleOptions(
        Func<LegionActivation, LegionActionKind>? Decide = null,
        int MaxRounds = 100);

    public sealed record LegionActivation(
        int Round, string ActorKey, string UnitId, long LivingUnits,
        IReadOnlyList<string> LivingEnemyKeys);

    public enum LegionActionKind { Attack, Wait, Defend }

    public sealed record LegionActorResult(
        string Key, string Side, string UnitId, long UnitsRemaining, long HpRemaining, bool Survived,
        IReadOnlyList<HexCoord> Footprint);

    public sealed record LegionBattleResult(
        string? VictorSide, int Rounds,
        IReadOnlyList<LegionActorResult> Actors, IReadOnlyList<string> Log);

    public static class LegionBattle
    {
        sealed class FixedTargetIntentSource : IIntentSource
        {
            readonly string _targetKey;
            readonly ActionEnvelope _envelope;
            public FixedTargetIntentSource(string targetKey, ActionEnvelope envelope)
            {
                _targetKey = targetKey;
                _envelope = envelope;
            }
            public ActionIntent TryDeclare(string actorKey, long nowTick) =>
                new(_envelope.ActionId, _targetKey, _envelope);
        }

        public static LegionBattleResult Play(
            LegionUnitCatalog catalog,
            IReadOnlyList<LegionStackChoice> squad,
            IReadOnlyList<LegionStackChoice> wave,
            ulong seed,
            LegionBattleOptions? options = null)
        {
            options ??= new LegionBattleOptions();
            if (squad.Count == 0 || squad.Count > 7) throw new ArgumentException("squad must field 1..7 stacks", nameof(squad));
            if (wave.Count == 0 || wave.Count > 7) throw new ArgumentException("wave must field 1..7 stacks", nameof(wave));

            var unitByKey = new Dictionary<string, LegionUnit>(StringComparer.Ordinal);
            var setups = new List<BattleActorSetup>();
            var order = new List<string>();
            void AddSide(string side, IReadOnlyList<LegionStackChoice> army)
            {
                var seenUnits = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < army.Count; i++)
                {
                    var choice = army[i];
                    if (choice.Count < 1) throw new ArgumentException($"stack count for '{choice.UnitId}' must be >= 1");
                    if (!seenUnits.Add(choice.UnitId)) throw new ArgumentException($"unit '{choice.UnitId}' fielded twice in one army");
                    var unit = catalog[choice.UnitId];
                    var key = $"{side}:{i}";
                    unitByKey[key] = unit;
                    order.Add(key);
                    setups.Add(new BattleActorSetup
                    {
                        Key = key, Side = side, SpeciesId = unit.Id, TypeId = unit.Tier, Level = 1,
                        MaxHp = checked(choice.Count * unit.Band.Hp),
                        Atk = unit.Band.Attack, Defense = unit.Band.Defense,
                        UnitCount = choice.Count, UnitHp = unit.Band.Hp,
                    });
                }
            }
            AddSide("squad", squad);
            AddSide("wave", wave);

            var setup = new BattleSetup
            {
                WaveId = "legion-battle",
                Squad = setups.Where(s => s.Side == "squad").ToArray(),
                Wave = setups.Where(s => s.Side == "wave").ToArray(),
            };
            var seenKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (var a in setups) ValidateActorKey(a, seenKeys);

            var state = new BattleRunState(setup, seed, trace: null, onEffectHostReady: null);
            var board = new HexOccupancy(HexBoardSpec.Battlefield15x11());
            var facing = new Dictionary<string, int>(StringComparer.Ordinal);
            // Last footprint per stack, kept after death (occupancy removes the dead;
            // the report still names where they fell).
            var lastFootprint = new Dictionary<string, IReadOnlyList<HexCoord>>(StringComparer.Ordinal);
            var shotsLeft = new Dictionary<string, long>(StringComparer.Ordinal);
            var log = new List<string>();

            // Deployment: two outer columns, stacks spread down the rows. Squad faces
            // +Q (dir 0), wave faces -Q (dir 3) — double-wide tails point at the enemy.
            foreach (var actor in state.Actors)
            {
                var unit = unitByKey[actor.Setup.Key];
                var dir = actor.Setup.Side == "squad" ? 0 : 3;
                facing[actor.Setup.Key] = dir;
                var col = actor.Setup.Side == "squad" ? 0 : 14;
                var idx = int.Parse(actor.Setup.Key[(actor.Setup.Key.IndexOf(':') + 1)..]);
                var head = HexCoord.FromOffset(col, 1 + idx);
                var fp = HexOccupancy.Footprint(head, dir, unit.IsDoubleWide);
                board.Place(actor.Setup.Key, fp);
                lastFootprint[actor.Setup.Key] = fp;
                shotsLeft[actor.Setup.Key] = unit.Band.Shots;
            }

            string? Victor() =>
                state.Actors.Any(a => a.Setup.Side == "squad" && a.Alive) &&
                !state.Actors.Any(a => a.Setup.Side == "wave" && a.Alive) ? "squad" :
                state.Actors.Any(a => a.Setup.Side == "wave" && a.Alive) &&
                !state.Actors.Any(a => a.Setup.Side == "squad" && a.Alive) ? "wave" : null;

            List<ActorState> LivingEnemies(ActorState actor) =>
                state.Actors.Where(a => a.Setup.Side != actor.Setup.Side && a.Alive).ToList();

            void ClearDefend(ActorState actor)
            {
                var ch = DerivedStatChannels.CombatDefenseOmni;
                actor.Derived.Set(ch, actor.BaseDerived.Get(ch));
            }

            LegionActionKind DecideFor(ActorState actor, int round, IReadOnlyList<ActorState> enemies)
            {
                if (options.Decide is not { } decide) return LegionActionKind.Attack;
                var unit = unitByKey[actor.Setup.Key];
                return decide(new LegionActivation(
                    round, actor.Setup.Key, unit.Id,
                    StackBody.LivingUnits(actor.Hp, actor.Setup.UnitCount, actor.Setup.UnitHp),
                    enemies.Select(e => e.Setup.Key).ToArray()));
            }

            var roundsPlayed = 0;
            var tick = 0L;
            for (var round = 1; round <= options.MaxRounds; round++)
            {
                roundsPlayed = round;
                var retaliationsLeft = unitByKey.ToDictionary(
                    kv => kv.Key,
                    kv => state.ByKey[kv.Key].Alive ? kv.Value.RetaliationCount : 0,
                    StringComparer.Ordinal);
                var queue = state.Actors.Where(a => a.Alive)
                    .OrderByDescending(a => unitByKey[a.Setup.Key].Band.Speed)
                    .ThenBy(a => order.IndexOf(a.Setup.Key))
                    .ToList();
                var waited = new HashSet<string>(StringComparer.Ordinal);

                while (queue.Count > 0 && Victor() is null)
                {
                    var actor = queue[0];
                    queue.RemoveAt(0);
                    if (!actor.Alive) continue;
                    tick += 1000;
                    var now = DateTimeOffset.UnixEpoch.AddMilliseconds(tick);
                    ClearDefend(actor);
                    var unit = unitByKey[actor.Setup.Key];
                    var enemies = LivingEnemies(actor);
                    if (enemies.Count == 0) break;

                    var kind = DecideFor(actor, round, enemies);
                    if (kind == LegionActionKind.Wait && waited.Add(actor.Setup.Key))
                    {
                        // HoMM wait: act after the next living enemy still in queue.
                        var insertAt = queue.FindIndex(e => e.Setup.Side != actor.Setup.Side);
                        if (insertAt >= 0)
                        {
                            queue.Insert(insertAt + 1, actor);
                            log.Add($"r{round} {actor.Setup.Key} waits");
                            continue;
                        }
                    }
                    if (kind == LegionActionKind.Defend)
                    {
                        var ch = DerivedStatChannels.CombatDefenseOmni;
                        actor.Derived.Set(ch, actor.Derived.Get(ch) + unit.Band.Defense / 2);
                        log.Add($"r{round} {actor.Setup.Key} defends");
                        continue;
                    }

                    // --- attack activation -------------------------------------------------
                    var ranged = unit.IsRanged && shotsLeft[actor.Setup.Key] > 0;
                    ActorState? target;
                    if (ranged)
                    {
                        target = enemies
                            .OrderBy(e => MinDistance(board.FootprintOf(actor.Setup.Key), board.FootprintOf(e.Setup.Key)))
                            .ThenBy(e => order.IndexOf(e.Setup.Key))
                            .First();
                    }
                    else
                    {
                        target = MoveIntoReach(actor, unit, enemies, board, facing, lastFootprint);
                        if (target is null || !Adjacent(board, actor, target))
                        {
                            log.Add($"r{round} {actor.Setup.Key} moves (no target in reach)");
                            continue;
                        }
                    }

                    var step = RunBasicAttackStep(actor, state, now, tick, state.Calculator, state.CritRng,
                        trace: null, round, intentSource: new FixedTargetIntentSource(
                            target.Setup.Key, state.BasicAttackEnvelopeCompiled));
                    // RunBasicAttackStep only resolves the hit; dispatching it (stack
                    // scale, riders, shield, HP apply) is the caller's one site — the
                    // same split Resolve's own loop uses.
                    if (step.Outcome == AttackStepOutcome.Proceed)
                        state.DispatchHit(actor, target, step.SignedDelta, round);
                    if (ranged) shotsLeft[actor.Setup.Key]--;
                    log.Add($"r{round} {actor.Setup.Key} -> {target.Setup.Key} hp={target.Hp}");
                    if (!target.Alive) board.Remove(target.Setup.Key);
                    if (Victor() is not null) break;

                    // Retaliation: melee only, bounded per round by the defender's count.
                    if (!ranged && target.Alive && actor.Alive
                        && retaliationsLeft.TryGetValue(target.Setup.Key, out var left) && left > 0
                        && HexPathfinder.Adjacent(board.FootprintOf(actor.Setup.Key), board.FootprintOf(target.Setup.Key)))
                    {
                        retaliationsLeft[target.Setup.Key] = left - 1;
                        tick += 1000;
                        var retaliation = RunBasicAttackStep(target, state, now, tick, state.Calculator, state.CritRng,
                            trace: null, round, intentSource: new FixedTargetIntentSource(
                                actor.Setup.Key, state.BasicAttackEnvelopeCompiled));
                        if (retaliation.Outcome == AttackStepOutcome.Proceed)
                            state.DispatchHit(target, actor, retaliation.SignedDelta, round);
                        log.Add($"r{round} {target.Setup.Key} retaliates -> {actor.Setup.Key} hp={actor.Hp}");
                        if (!actor.Alive) board.Remove(actor.Setup.Key);
                    }
                }
                if (Victor() is not null) break;
            }

            var result = new LegionBattleResult(
                Victor(), roundsPlayed,
                state.Actors.Select(a => new LegionActorResult(
                    a.Setup.Key, a.Setup.Side, unitByKey[a.Setup.Key].Id,
                    StackBody.LivingUnits(a.Hp, a.Setup.UnitCount, a.Setup.UnitHp),
                    a.Hp, a.Alive, lastFootprint[a.Setup.Key])).ToArray(),
                log);
            return result;
        }

        static int MinDistance(IReadOnlyList<HexCoord> a, IReadOnlyList<HexCoord> b) =>
            a.Min(x => b.Min(y => x.DistanceTo(y)));

        static bool Adjacent(HexOccupancy board, ActorState a, ActorState b) =>
            HexPathfinder.Adjacent(board.FootprintOf(a.Setup.Key), board.FootprintOf(b.Setup.Key));

        /// <summary>
        /// Move `actor` to the cheapest legal head hex adjacent to its best target
        /// (cost, then col/row, then target order — all deterministic). Returns the
        /// target the move headed for, or null when no path exists within budget.
        /// </summary>
        static ActorState? MoveIntoReach(
            ActorState actor, LegionUnit unit, List<ActorState> enemies,
            HexOccupancy board, Dictionary<string, int> facing,
            Dictionary<string, IReadOnlyList<HexCoord>> lastFootprint)
        {
            var key = actor.Setup.Key;
            var footprint = board.FootprintOf(key);
            var head = footprint[0];
            var dir = facing[key];
            ActorState? bestTarget = null;
            HexPathfinder.PathResult? bestPath = null;
            foreach (var enemy in enemies)
            {
                var enemyFp = board.FootprintOf(enemy.Setup.Key);
                var goals = new HashSet<HexCoord>();
                foreach (var hex in enemyFp)
                    for (var d = 0; d < 6; d++)
                        goals.Add(hex.Neighbor(d));
                foreach (var goal in goals.OrderBy(g => g.Col).ThenBy(g => g.Row))
                {
                    var path = HexPathfinder.FindPath(board, key, head, dir, unit.IsDoubleWide,
                        unit.Flying, goal, (int)unit.Band.Speed);
                    if (path is null) continue;
                    if (bestPath is null || path.Cost < bestPath.Cost)
                    {
                        bestPath = path;
                        bestTarget = enemy;
                    }
                }
            }
            if (bestPath is not null && bestTarget is not null)
            {
                var finalHead = bestPath.Heads[^1];
                var fp = HexOccupancy.Footprint(finalHead, dir, unit.IsDoubleWide);
                board.Place(key, fp);
                lastFootprint[key] = fp;
                return bestTarget;
            }

            // Not in reach this activation: advance as far toward the nearest enemy as
            // the speed budget allows (HoMM movement), so the next round closes in.
            var advanceGoals = new HashSet<HexCoord>();
            foreach (var enemy in enemies)
                foreach (var hex in board.FootprintOf(enemy.Setup.Key))
                    for (var d = 0; d < 6; d++)
                        advanceGoals.Add(hex.Neighbor(d));
            var advance = FindBestAdvance(board, key, head, dir, unit, advanceGoals);
            if (advance is null) return null;
            var advFp = HexOccupancy.Footprint(advance.Value, dir, unit.IsDoubleWide);
            board.Place(key, advFp);
            lastFootprint[key] = advFp;
            return enemies
                .OrderBy(e => MinDistance(board.FootprintOf(key), board.FootprintOf(e.Setup.Key)))
                .ThenBy(e => e.Setup.Key, StringComparer.Ordinal)
                .First();
        }

        /// <summary>Reachable head hex (within the unit's speed budget) minimizing
        /// distance to any goal hex, then cost, then (col,row). Start qualifies, so a
        /// fully boxed-in unit simply stays.</summary>
        static HexCoord? FindBestAdvance(
            HexOccupancy board, string unitId, HexCoord start, int facingDir, LegionUnit unit, HashSet<HexCoord> targets)
        {
            var budget = (int)unit.Band.Speed;
            if (budget < 0) return null;
            bool LandingLegal(HexCoord h) => board.CanPlace(unitId, HexOccupancy.Footprint(h, facingDir, unit.IsDoubleWide));
            bool TransitLegal(HexCoord h) => unit.Flying || LandingLegal(h);

            var dist = new Dictionary<HexCoord, int> { [start] = 0 };
            var frontier = new PriorityQueue<HexCoord, (int Cost, int Col, int Row)>();
            frontier.Enqueue(start, (0, start.Col, start.Row));
            HexCoord best = start;
            var bestKey = (GoalsDistance(start, targets), 0, start.Col, start.Row);
            while (frontier.TryDequeue(out var cur, out var prio))
            {
                if (prio.Cost != dist[cur]) continue;
                var candKey = (GoalsDistance(cur, targets), prio.Cost, cur.Col, cur.Row);
                if (candKey.CompareTo(bestKey) < 0) { bestKey = candKey; best = cur; }
                for (var d = 0; d < 6; d++)
                {
                    var next = cur.Neighbor(d);
                    if (!board.Spec.Contains(next) || !TransitLegal(next)) continue;
                    if (unit.IsDoubleWide && !unit.Flying && !LandingLegal(next)) continue;
                    var nd = prio.Cost + 1;
                    if (nd > budget) continue;
                    if (!dist.TryGetValue(next, out var known) || nd < known)
                    {
                        dist[next] = nd;
                        frontier.Enqueue(next, (nd, next.Col, next.Row));
                    }
                }
            }
            return best;

            static int GoalsDistance(HexCoord h, HashSet<HexCoord> targets) =>
                targets.Count == 0 ? int.MaxValue : targets.Min(g => h.DistanceTo(g));
        }
    }
}
