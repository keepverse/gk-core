using FusionRpg.Core.Actions;
using FusionRpg.Core.Actions.Rungs;
using FusionRpg.Core.Battle.Legion;
using FusionRpg.Core.Battle.Siege;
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
///
/// `Play` is the batch form. `Session` is the same loop exposed one activation at a
/// time (HUD Group A): `Step` processes exactly one activation — the caller supplies
/// Attack/Wait/Defend for the active stack, or null for the session's decide callback
/// (or the built-in auto policy). `Play` is `Session` stepped to completion, so a
/// stepped battle and a played battle with the same seed are the same battle.
/// </summary>
public static partial class BattleEngine
{
    public sealed record LegionStackChoice(string UnitId, long Count);

    /// <summary>Deployment head for one stack (T5.1): playable coords, validated by the
    /// session (own deployment zone, footprint fit, no overlap) and refused by name.</summary>
    public sealed record LegionPlacement(string Side, int StackIndex, HexCoord Head);

    /// <param name="Decide">Optional per-activation override (interactive seam, Wave 6).
    /// Null = the built-in auto policy (move into reach, then attack).</param>
    public sealed record LegionBattleOptions(
        Func<LegionActivation, LegionActionKind>? Decide = null,
        int MaxRounds = 100);

    public sealed record LegionActivation(
        int Round, string ActorKey, string UnitId, long LivingUnits,
        IReadOnlyList<string> LivingEnemyKeys);

    public enum LegionActionKind { Attack, Move, Wait, Defend }

    public sealed record LegionActorResult(
        string Key, string Side, string UnitId, long UnitsRemaining, long HpRemaining, bool Survived,
        IReadOnlyList<HexCoord> Footprint);

    public sealed record LegionBattleResult(
        string? VictorSide, int Rounds,
        IReadOnlyList<LegionActorResult> Actors, IReadOnlyList<string> Log);

    /// <summary>One legal destination head for the active stack, with its move cost.</summary>
    public sealed record LegionLegalMove(HexCoord Head, int Cost);

    /// <summary>One legal target for the active stack this activation, with its read-only
    /// forecast (DEC-6, VCMI estimate shape): clean-hit damage bounds are
    /// [min = clean hit, max = clean × crit multiplier] scaled to the target's HP pool by the
    /// attacker's living count and any beyond-normal range penalty; kills derive from the same
    /// bounds against the target's per-unit HP. Forecast never mutates state or RNG (T1.2/A1).</summary>
    public sealed record LegionLegalTarget(
        string TargetKey, string Delivery, bool Retaliation, long TargetUnits, long TargetHp,
        long DamageMin = 0, long DamageMax = 0, long KillsMin = 0, long KillsMax = 0,
        long RetaliationDamageMin = 0, long RetaliationDamageMax = 0,
        int HitChanceMilli = 0, string RangeBand = "melee", long ShotsLeft = 0);

    /// <summary>Legal surface for the active stack (HUD Group B): destinations within
    /// the speed budget and targets legally hittable from the start position or any
    /// reachable destination. Empty when finished or no stack is active.</summary>
    /// <summary>Threat reach of one enemy (T3.2): landing heads from which that enemy
    /// could strike the active stack on its next activation — computed with the same
    /// server reachability rules as legal moves, so the client only renders.</summary>
    public sealed record LegionThreatView(
        string EnemyKey,
        IReadOnlyList<HexCoord> ThreatHeads);

    public sealed record LegionLegalView(
        string? ActiveKey,
        IReadOnlyList<LegionLegalMove> Moves,
        IReadOnlyList<LegionLegalTarget> Targets,
        IReadOnlyList<LegionThreatView>? Threats = null);

    /// <summary>Outcome of one committed movement (DEC-4 seam): the heads walked,
    /// distance travelled, landing footprint and delivery mode. Effects hook this
    /// result (jousting reads distance; trail/landing effects read path/landing);
    /// teleport reports distance 0. Snapshot-queue entries carry it for playback.</summary>
    public sealed record LegionMovementResult(
        string ActorKey,
        IReadOnlyList<HexCoord> PathHeads,
        int Distance,
        IReadOnlyList<HexCoord> LandingFootprint,
        string Delivery);

    /// <summary>One activation's full outcome for playback queues (T1.5): the snapshot
    /// after it plus the movement/attack detail a client needs to animate the step
    /// instead of teleporting between snapshots.</summary>
    public sealed record LegionStepOutcome(
        LegionSessionState State,
        LegionMovementResult? Movement,
        string? AttackerKey,
        string? TargetKey,
        long SignedDelta,
        bool Retaliated);

    /// <summary>HUD snapshot of a live session: whose turn, the queue behind it, every
    /// stack's pool/count/footprint, and the log so far. Pure data — no rules.
    /// `AiStepsThisCall` (T1.5): how many server-AI activations were folded into the
    /// snapshot returned by the last endpoint call, so clients can tell a handoff
    /// happened and replay the wave's steps instead of seeing a teleport.</summary>
    public sealed record LegionSessionState(
        int Round, string? ActiveKey, IReadOnlyList<string> QueueKeys,
        string? VictorSide, bool IsFinished,
        IReadOnlyList<LegionActorResult> Actors, IReadOnlyList<string> Log,
        int AiStepsThisCall = 0);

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
            var session = new Session(catalog, squad, wave, seed, options.MaxRounds, options.Decide);
            while (!session.Step()) { }
            return session.Result();
        }

        /// <summary>One battle, stepped activation by activation. Not thread-safe by
        /// design: a session is one sequential conversation (the server serializes
        /// calls per session); determinism depends on that order being total.</summary>
        public sealed class Session
        {
            readonly BattleRunState _state;
            readonly HexOccupancy _board;
            readonly Dictionary<string, LegionUnit> _unitByKey = new(StringComparer.Ordinal);
            readonly List<string> _order = new();
            readonly Dictionary<string, int> _facing = new(StringComparer.Ordinal);
            readonly Dictionary<string, IReadOnlyList<HexCoord>> _lastFootprint = new(StringComparer.Ordinal);
            readonly Dictionary<string, long> _shotsLeft = new(StringComparer.Ordinal);
            readonly Dictionary<string, long> _retaliationsLeft = new(StringComparer.Ordinal);
            readonly HashSet<string> _waited = new(StringComparer.Ordinal);
            readonly List<string> _log = new();
            readonly Queue<LegionStepOutcome> _outcomes = new();
            int _aiStepsThisCall;
            readonly Func<LegionActivation, LegionActionKind>? _decide;
            readonly LegionUnitCatalog _catalog;
            readonly int _maxRounds;
            List<ActorState> _queue = new();
            int _round = 1;
            long _tick;
            bool _finished;

            public Session(
                LegionUnitCatalog catalog,
                IReadOnlyList<LegionStackChoice> squad,
                IReadOnlyList<LegionStackChoice> wave,
                ulong seed,
                int maxRounds = 100,
                Func<LegionActivation, LegionActionKind>? decide = null,
                IReadOnlyList<LegionPlacement>? placements = null)
            {
                if (squad.Count == 0 || squad.Count > 7) throw new ArgumentException("squad must field 1..7 stacks", nameof(squad));
                if (wave.Count == 0 || wave.Count > 7) throw new ArgumentException("wave must field 1..7 stacks", nameof(wave));
                _maxRounds = maxRounds;
                _decide = decide;
                _catalog = catalog;

                var setups = new List<BattleActorSetup>();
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
                        _unitByKey[key] = unit;
                        _order.Add(key);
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

                _state = new BattleRunState(setup, seed, trace: null, onEffectHostReady: null);
                _board = new HexOccupancy(HexBoardSpec.Battlefield15x11());

                // Deployment: two outer columns, stacks spread down the rows. Squad faces
                // +Q (dir 0), wave faces -Q (dir 3) — double-wide tails point at the enemy.
                // T5.1: optional per-stack placement heads override the default spot;
                // absent placement keeps the default deployment byte-identical.
                var placementByKey = new Dictionary<string, LegionPlacement>(StringComparer.Ordinal);
                if (placements is not null)
                {
                    foreach (var pl in placements)
                    {
                        var sideArmy = pl.Side == "squad" ? squad : pl.Side == "wave" ? wave : null;
                        if (sideArmy is null || pl.StackIndex < 0 || pl.StackIndex >= sideArmy.Count)
                            throw new ArgumentException(
                                $"placement for '{pl.Side}:{pl.StackIndex}' does not name a fielded stack");
                        var key = $"{pl.Side}:{pl.StackIndex}";
                        if (!placementByKey.TryAdd(key, pl))
                            throw new ArgumentException($"duplicate placement for '{key}'");
                    }
                }
                // Pre-validate EVERY footprint (custom or default) before placing any:
                // a custom head may collide with a later stack's default spot, and that
                // must surface as a named refusal, never an InvalidOperationException (M1).
                var planned = new List<(ActorState Actor, int Dir, HexCoord Head, IReadOnlyList<HexCoord> Fp)>();
                foreach (var actor in _state.Actors)
                {
                    var unit = _unitByKey[actor.Setup.Key];
                    var dir = actor.Setup.Side == "squad" ? 0 : 3;
                    var col = actor.Setup.Side == "squad" ? 0 : 14;
                    var idx = int.Parse(actor.Setup.Key[(actor.Setup.Key.IndexOf(':') + 1)..]);
                    var head = placementByKey.TryGetValue(actor.Setup.Key, out var pl)
                        ? pl.Head
                        : HexCoord.FromOffset(col, 1 + idx);
                    planned.Add((actor, dir, head, HexOccupancy.Footprint(head, dir, unit.IsDoubleWide)));
                }
                var claimed = new Dictionary<HexCoord, string>();
                foreach (var (actor, dir, head, fp) in planned)
                {
                    var custom = placementByKey.ContainsKey(actor.Setup.Key);
                    foreach (var h in fp)
                    {
                        // Zone rule applies to the WHOLE footprint (head and tail):
                        // squad cols 0..1, wave cols 13..14 (playable-offset Col).
                        var inZone = actor.Setup.Side == "squad"
                            ? h.Col is 0 or 1
                            : h.Col is 13 or 14;
                        if (custom && !inZone)
                            throw new ArgumentException(
                                $"placement footprint hex {h} for '{actor.Setup.Key}' is outside its deployment zone");
                        if (!_board.Spec.Contains(h))
                            throw new ArgumentException(
                                $"deployment footprint hex {h} for '{actor.Setup.Key}' is off-board");
                        if (claimed.TryGetValue(h, out var owner))
                            throw new ArgumentException(
                                $"deployment footprint hex {h} for '{actor.Setup.Key}' collides with '{owner}'");
                        claimed[h] = actor.Setup.Key;
                    }
                }
                foreach (var (actor, dir, head, fp) in planned)
                {
                    var unit = _unitByKey[actor.Setup.Key];
                    _facing[actor.Setup.Key] = dir;
                    _board.Place(actor.Setup.Key, fp);
                    _lastFootprint[actor.Setup.Key] = fp;
                    _shotsLeft[actor.Setup.Key] = unit.Band.Shots;
                }
                StartRound();
            }

            /// <summary>Record one committed activation for endpoint playback queues.
            /// The snapshot is taken at dequeue time so queued states stay ordered.</summary>
            void EnqueueOutcome(LegionMovementResult? movement, string? attackerKey, string? targetKey, long delta, bool retaliated) =>
                _outcomes.Enqueue(new LegionStepOutcome(
                    Snapshot(), movement, attackerKey, targetKey, delta, retaliated));

            /// <summary>Drain recorded step outcomes in commit order (playback).
            /// Empty for battles stepped before this seam existed in the same session.</summary>
            public IReadOnlyList<LegionStepOutcome> DrainOutcomes()
            {
                var list = _outcomes.ToArray();
                _outcomes.Clear();
                return list;
            }

            /// <summary>Reconstruct one legal path of heads to `dest` by greedy descent
            /// over the reachable-cost map (same transit rules as ReachableHeads; the
            /// driver's own pathfinder is untouched). Deterministic: neighbours scan
            /// in direction order 0..5.</summary>
            IReadOnlyList<HexCoord> GreedyPath(ActorState actor, LegionUnit unit, HexCoord dest)
            {
                var reached = ReachableHeads(actor, unit);
                if (!reached.TryGetValue(dest, out var destCost)) return new[] { dest };
                var start = _board.FootprintOf(actor.Setup.Key)[0];
                var path = new List<HexCoord> { start };
                var cur = start;
                for (var guard = 0; guard < destCost && guard < 64; guard++)
                {
                    var nextCost = reached.TryGetValue(cur, out var cc) ? cc : destCost;
                    HexCoord? best = null;
                    var bestCost = int.MaxValue;
                    for (var d = 0; d < 6; d++)
                    {
                        var n = cur.Neighbor(d);
                        if (!reached.TryGetValue(n, out var c)) continue;
                        if (c <= nextCost || c >= bestCost) continue;
                        if (n.DistanceTo(dest) > dest.DistanceTo(cur)) continue;
                        best = n;
                        bestCost = c;
                    }
                    if (best is null) break;
                    cur = best.Value;
                    path.Add(cur);
                    if (cur == dest) break;
                }
                return path;
            }

            string? Victor() =>
                _state.Actors.Any(a => a.Setup.Side == "squad" && a.Alive) &&
                !_state.Actors.Any(a => a.Setup.Side == "wave" && a.Alive) ? "squad" :
                _state.Actors.Any(a => a.Setup.Side == "wave" && a.Alive) &&
                !_state.Actors.Any(a => a.Setup.Side == "squad" && a.Alive) ? "wave" : null;

            void StartRound()
            {
                _retaliationsLeft.Clear();
                foreach (var kv in _unitByKey)
                    _retaliationsLeft[kv.Key] = _state.ByKey[kv.Key].Alive ? kv.Value.RetaliationCount : 0;
                _queue = _state.Actors.Where(a => a.Alive)
                    .OrderByDescending(a => _unitByKey[a.Setup.Key].Band.Speed)
                    .ThenBy(a => _order.IndexOf(a.Setup.Key))
                    .ToList();
                _waited.Clear();
            }

            List<ActorState> LivingEnemies(ActorState actor) =>
                _state.Actors.Where(a => a.Setup.Side != actor.Setup.Side && a.Alive).ToList();

            static void ClearDefend(ActorState actor)
            {
                var ch = DerivedStatChannels.CombatDefenseOmni;
                actor.Derived.Set(ch, actor.BaseDerived.Get(ch));
            }

            LegionActionKind DecideFor(ActorState actor, IReadOnlyList<ActorState> enemies, string? suppliedActionId)
            {
                if (suppliedActionId is not null)
                {
                    // Data-driven actions: the id resolves through the pack catalog and
                    // must be declared by the active unit — nothing is hardcoded here.
                    var def = _catalog.Action(suppliedActionId);
                    var activeUnit = _unitByKey[actor.Setup.Key];
                    if (!activeUnit.Actions.Contains(def.Id))
                        throw new ArgumentException(
                            $"unit '{activeUnit.Id}' does not declare action '{def.Id}' (declares: {string.Join(", ", activeUnit.Actions)})");
                    return def.Command switch
                    {
                        "attack" => LegionActionKind.Attack,
                        "move" => LegionActionKind.Move,
                        "wait" => LegionActionKind.Wait,
                        "defend" => LegionActionKind.Defend,
                        _ => throw new LegionCatalogException($"legion action '{def.Id}' has unhandled command '{def.Command}'"),
                    };
                }
                if (_decide is not { } decide) return LegionActionKind.Attack;
                var unit = _unitByKey[actor.Setup.Key];
                return decide(new LegionActivation(
                    _round, actor.Setup.Key, unit.Id,
                    StackBody.LivingUnits(actor.Hp, actor.Setup.UnitCount, actor.Setup.UnitHp),
                    enemies.Select(e => e.Setup.Key).ToArray()));
            }

            /// <summary>Process exactly one activation for the active stack: the supplied
            /// pack action id (resolved + checked against the unit's declared actions),
            /// else the session's decide callback, else the auto policy (attack).
            /// A Wait that re-queues is one step. Returns true when the battle is
            /// finished (a side wiped, or MaxRounds reached).
            /// Interactive intent (DEC-3): when `destinationHead`/`targetKey` are supplied the
            /// player has chosen them — move lands exactly there, melee strikes from the chosen
            /// approach hex, ranged fires from the current hex within its authored range band;
            /// the engine validates and refuses illegal intents by name. When both are null the
            /// original auto behaviour runs unchanged (headless `Play` goldens byte-identical).</summary>
            public bool Step(string? actionId = null, HexCoord? destinationHead = null, string? targetKey = null)
            {
                if (_finished) return true;
                while (true)
                {
                    if (AdvanceRoundIfExhausted()) return true;
                    var actor = _queue[0];
                    _queue.RemoveAt(0);
                    if (!actor.Alive) continue;
                    var tickBefore = _tick;
                    _tick += 1000;
                    var now = DateTimeOffset.UnixEpoch.AddMilliseconds(_tick);
                    var defendBefore = actor.Derived.Get(DerivedStatChannels.CombatDefenseOmni);
                    var waitedBefore = _waited.Contains(actor.Setup.Key);
                    ClearDefend(actor);
                    LegionMovementResult? movement = null;
                    string? attackTargetKey = null;
                    long attackDelta = 0;
                    var retaliated = false;
                    // Refusal must not consume the activation (gate M2): any validation
                    // throw re-queues the actor at the head, restores tick/defense, and
                    // rethrows so the caller sees the named refusal with state intact.
                    void RefuseAndRethrow(Exception ex)
                    {
                        _queue.Insert(0, actor);
                        _tick = tickBefore;
                        actor.Derived.Set(DerivedStatChannels.CombatDefenseOmni, defendBefore);
                        if (waitedBefore) _waited.Add(actor.Setup.Key);
                        else _waited.Remove(actor.Setup.Key);
                        throw ex;
                    }
                    try
                    {
                    var unit = _unitByKey[actor.Setup.Key];
                    var enemies = LivingEnemies(actor);
                    if (enemies.Count == 0) { _finished = true; return true; }

                    var kind = DecideFor(actor, enemies, actionId);
                    if (kind == LegionActionKind.Wait && _waited.Add(actor.Setup.Key))
                    {
                        // HoMM wait: act after the next living enemy. The actor was already
                        // popped from the queue head, so when no enemy remains queued this
                        // round the wait is spent at the queue tail (it still acted last)
                        // — never fall through to an automatic move/attack the player
                        // did not choose (gate B3 evidence: stance glyph needs the log).
                        var insertAt = _queue.FindIndex(e =>
                            e.Setup.Side != actor.Setup.Side && e.Alive);
                        if (insertAt >= 0) _queue.Insert(insertAt + 1, actor);
                        else _queue.Add(actor);
                        _log.Add($"r{_round} {actor.Setup.Key} waits");
                        EnqueueOutcome(null, actor.Setup.Key, null, 0, false);
                        return false;
                    }
                    if (kind == LegionActionKind.Defend)
                    {
                        var ch = DerivedStatChannels.CombatDefenseOmni;
                        actor.Derived.Set(ch, actor.Derived.Get(ch) + unit.Band.Defense / 2);
                        _log.Add($"r{_round} {actor.Setup.Key} defends");
                        EnqueueOutcome(null, actor.Setup.Key, null, 0, false);
                        return Victor() is not null;
                    }

                    var suppliedDef = actionId is null ? null : _catalog.Action(actionId);
                    if ((destinationHead is not null || targetKey is not null)
                        && kind is not (LegionActionKind.Attack or LegionActionKind.Move))
                        throw new ArgumentException($"action '{actionId}' takes no destination/target");

                    if (kind == LegionActionKind.Move)
                    {
                        if (targetKey is not null)
                            throw new ArgumentException($"move action '{actionId}' takes no target");
                        if (destinationHead is null)
                            throw new ArgumentException($"move action '{actionId}' requires a destination hex");
                        var dest = destinationHead.Value;
                        var fp = HexOccupancy.Footprint(dest, _facing[actor.Setup.Key], unit.IsDoubleWide);
                        var start = _board.FootprintOf(actor.Setup.Key)[0];
                        if (suppliedDef?.Delivery == "teleport")
                        {
                            if (!_board.Spec.Contains(dest) || !_board.CanPlace(actor.Setup.Key, fp))
                                throw new ArgumentException($"teleport landing {dest} is occupied or off-board");
                            _board.Place(actor.Setup.Key, fp);
                            _lastFootprint[actor.Setup.Key] = fp;
                            movement = new LegionMovementResult(actor.Setup.Key, new[] { start, dest }, 0, fp, "teleport");
                        }
                        else
                        {
                            var reached = ReachableHeads(actor, unit);
                            if (!reached.TryGetValue(dest, out var cost))
                                throw new ArgumentException($"destination {dest} is not reachable within movement budget {unit.Band.Speed}");
                            if (!_board.Spec.Contains(dest))
                                throw new ArgumentException($"destination {dest} is off-board");
                            if (!_board.CanPlace(actor.Setup.Key, fp))
                                throw new ArgumentException($"destination {dest} is occupied");
                            _board.Place(actor.Setup.Key, fp);
                            _lastFootprint[actor.Setup.Key] = fp;
                            movement = new LegionMovementResult(
                                actor.Setup.Key, GreedyPath(actor, unit, dest), cost, fp, suppliedDef?.Delivery ?? "path");
                        }
                        _log.Add($"r{_round} {actor.Setup.Key} moves to {dest}");
                        EnqueueOutcome(movement, null, null, 0, false);
                        return Victor() is not null;
                    }

                    // --- attack activation -------------------------------------------------
                    var ranged = unit.IsRanged && _shotsLeft[actor.Setup.Key] > 0;
                    ActorState? target;
                    var rangePenaltyPercent = 0;
                    if (destinationHead is not null || targetKey is not null)
                    {
                        // Interactive intent (DEC-3): the player chose target/approach; validate, never auto-pick.
                        if (targetKey is null)
                            throw new ArgumentException($"attack action '{actionId}' requires a target");
                        target = enemies.FirstOrDefault(e => e.Setup.Key == targetKey)
                            ?? throw new ArgumentException($"target '{targetKey}' is not a living enemy of '{actor.Setup.Key}'");
                        var def = suppliedDef ?? _catalog.Action(unit.BasicAttackId);
                        if (ranged)
                        {
                            if (destinationHead is not null)
                                throw new ArgumentException("ranged attack takes no destination: reposition with the Move action first");
                            var spec = unit.EffectiveRange(def);
                            var dist = MinDistance(_board.FootprintOf(actor.Setup.Key), _board.FootprintOf(target.Setup.Key));
                            if (dist > spec.Max)
                                throw new ArgumentException($"target '{targetKey}' at distance {dist} is beyond ranged max {spec.Max}");
                            rangePenaltyPercent = RangePenaltyPercent(spec, dist);
                        }
                        else
                        {
                            var approach = destinationHead ?? ChooseMeleeApproach(actor, unit, target)
                                ?? throw new ArgumentException($"no reachable hex strikes '{targetKey}' within movement budget {unit.Band.Speed}");
                            var reached = ReachableHeads(actor, unit);
                            if (!reached.TryGetValue(approach, out var approachCost))
                                throw new ArgumentException($"approach {approach} is not reachable within movement budget {unit.Band.Speed}");
                            var approachFp = HexOccupancy.Footprint(approach, _facing[actor.Setup.Key], unit.IsDoubleWide);
                            if (!HexPathfinder.Adjacent(approachFp, _board.FootprintOf(target.Setup.Key)))
                                throw new ArgumentException($"approach {approach} cannot strike '{targetKey}' from there");
                            if (!_board.CanPlace(actor.Setup.Key, approachFp))
                                throw new ArgumentException($"approach {approach} is occupied");
                            // All validation passed — only now does the stack actually move.
                            _board.Place(actor.Setup.Key, approachFp);
                            _lastFootprint[actor.Setup.Key] = approachFp;
                            movement = new LegionMovementResult(
                                actor.Setup.Key, GreedyPath(actor, unit, approach), approachCost, approachFp, "path");
                        }
                    }
                    else if (ranged)
                    {
                        target = enemies
                            .OrderBy(e => MinDistance(_board.FootprintOf(actor.Setup.Key), _board.FootprintOf(e.Setup.Key)))
                            .ThenBy(e => _order.IndexOf(e.Setup.Key))
                            .First();
                    }
                    else
                    {
                        target = MoveIntoReach(actor, unit, enemies, _board, _facing, _lastFootprint);
                        if (target is null || !Adjacent(_board, actor, target))
                        {
                            _log.Add($"r{_round} {actor.Setup.Key} moves (no target in reach)");
                            return Victor() is not null;
                        }
                    }

                    var step = RunBasicAttackStep(actor, _state, now, _tick, _state.Calculator, _state.CritRng,
                        trace: null, _round, intentSource: new FixedTargetIntentSource(
                            target.Setup.Key, _state.BasicAttackEnvelopeCompiled));
                    // RunBasicAttackStep only resolves the hit; dispatching it (stack
                    // scale, riders, shield, HP apply) is the caller's one site — the
                    // same split Resolve's own loop uses.
                    attackTargetKey = target.Setup.Key;
                    if (step.Outcome == AttackStepOutcome.Proceed)
                    {
                        var delta = rangePenaltyPercent > 0
                            ? step.SignedDelta * (100 - rangePenaltyPercent) / 100
                            : step.SignedDelta;
                        attackDelta = delta;
                        _state.DispatchHit(actor, target, delta, _round);
                    }
                    if (ranged) _shotsLeft[actor.Setup.Key]--;
                    _log.Add($"r{_round} {actor.Setup.Key} -> {target.Setup.Key} hp={target.Hp}");
                    if (!target.Alive) _board.Remove(target.Setup.Key);
                    if (Victor() is not null) { _finished = true; return true; }

                    // Retaliation: melee only, bounded per round by the defender's count.
                    if (!ranged && target.Alive && actor.Alive
                        && _retaliationsLeft.TryGetValue(target.Setup.Key, out var left) && left > 0
                        && HexPathfinder.Adjacent(_board.FootprintOf(actor.Setup.Key), _board.FootprintOf(target.Setup.Key)))
                    {
                        retaliated = true;
                        _retaliationsLeft[target.Setup.Key] = left - 1;
                        _tick += 1000;
                        var retaliation = RunBasicAttackStep(target, _state, now, _tick, _state.Calculator, _state.CritRng,
                            trace: null, _round, intentSource: new FixedTargetIntentSource(
                                actor.Setup.Key, _state.BasicAttackEnvelopeCompiled));
                        if (retaliation.Outcome == AttackStepOutcome.Proceed)
                            _state.DispatchHit(target, actor, retaliation.SignedDelta, _round);
                        _log.Add($"r{_round} {target.Setup.Key} retaliates -> {actor.Setup.Key} hp={actor.Hp}");
                        if (!actor.Alive) _board.Remove(actor.Setup.Key);
                    }
                    EnqueueOutcome(movement, actor.Setup.Key, attackTargetKey, attackDelta, retaliated);
                    if (Victor() is not null) { _finished = true; return true; }
                    return false;
                    }
                    catch (Exception ex) when (ex is ArgumentException or LegionCatalogException)
                    {
                        RefuseAndRethrow(ex);
                        throw;
                    }
                }
            }

            /// <summary>Legal destinations/targets for the currently active stack.
            /// Movement reachability mirrors the driver's own transit rules (landing
            /// footprint legal per step; flying ignores transit blocking). A melee
            /// target is legal when some reachable footprint stands adjacent to it;
            /// a ranged stack (shots left) may target any living enemy.</summary>
            /// <summary>Roll into the next round when the queue is exhausted; returns
            /// true when the battle is finished (victory or MaxRounds). Shared by Step
            /// and the read surfaces so a snapshot between rounds already shows the
            /// new round's queue instead of an empty gap.</summary>
            bool AdvanceRoundIfExhausted()
            {
                if (_finished || Victor() is not null) { _finished = true; return true; }
                if (_queue.Any(a => a.Alive)) return false;
                if (_round >= _maxRounds) { _finished = true; return true; }
                _round++;
                StartRound();
                return false;
            }

            public LegionLegalView LegalForActive()
            {
                if (AdvanceRoundIfExhausted())
                    return new LegionLegalView(null, Array.Empty<LegionLegalMove>(), Array.Empty<LegionLegalTarget>());
                var actor = _queue.FirstOrDefault(a => a.Alive);
                if (actor is null) return new LegionLegalView(null, Array.Empty<LegionLegalMove>(), Array.Empty<LegionLegalTarget>());
                var unit = _unitByKey[actor.Setup.Key];
                var reached = ReachableHeads(actor, unit);
                var moves = reached
                    .OrderBy(kv => kv.Value).ThenBy(kv => kv.Key.Col).ThenBy(kv => kv.Key.Row)
                    .Select(kv => new LegionLegalMove(kv.Key, kv.Value)).ToArray();
                var ranged = unit.IsRanged && _shotsLeft[actor.Setup.Key] > 0;
                var targets = new List<LegionLegalTarget>();
                foreach (var enemy in LivingEnemies(actor))
                {
                    var enemyFp = _board.FootprintOf(enemy.Setup.Key);
                    var legal = (ranged
                        && MinDistance(_board.FootprintOf(actor.Setup.Key), enemyFp)
                            <= unit.EffectiveRange(_catalog.Action(unit.BasicAttackId)).Max)
                        || reached.Keys.Any(head =>
                        HexPathfinder.Adjacent(
                            HexOccupancy.Footprint(head, _facing[actor.Setup.Key], unit.IsDoubleWide), enemyFp));
                    if (!legal) continue;
                    var retaliation = !ranged
                        && _retaliationsLeft.TryGetValue(enemy.Setup.Key, out var left) && left > 0;
                    var dist = MinDistance(_board.FootprintOf(actor.Setup.Key), enemyFp);
                    targets.Add(BuildForecast(actor, unit, enemy, ranged, retaliation, dist));
                }
                // T3.2 threat surface: for EVERY living enemy, the landing heads from
                // which it could strike the active stack next activation (same server
                // reachability; ranged enemies threaten by their authored max range).
                var actorFp = _board.FootprintOf(actor.Setup.Key);
                var threats = new List<LegionThreatView>();
                foreach (var enemy in LivingEnemies(actor))
                {
                    var enemyUnit = _unitByKey[enemy.Setup.Key];
                    var enemyRanged = enemyUnit.IsRanged
                        && _shotsLeft.TryGetValue(enemy.Setup.Key, out var shots) && shots > 0;
                    if (enemyRanged)
                    {
                        var spec = enemyUnit.EffectiveRange(_catalog.Action(enemyUnit.BasicAttackId));
                        var d = MinDistance(_board.FootprintOf(enemy.Setup.Key), actorFp);
                        if (d <= spec.Max)
                            threats.Add(new LegionThreatView(enemy.Setup.Key, _board.FootprintOf(enemy.Setup.Key).ToArray()));
                    }
                    else
                    {
                        var enemyReached = ReachableHeads(enemy, enemyUnit);
                        var heads = enemyReached.Keys
                            .Where(head => HexPathfinder.Adjacent(
                                HexOccupancy.Footprint(head, _facing[enemy.Setup.Key], enemyUnit.IsDoubleWide),
                                actorFp))
                            .OrderBy(h => h.Col).ThenBy(h => h.Row)
                            .ToArray();
                        if (heads.Length > 0)
                            threats.Add(new LegionThreatView(enemy.Setup.Key, heads));
                    }
                }
                return new LegionLegalView(actor.Setup.Key, moves, targets, threats);
            }

            /// <summary>DEC-7 beyond-normal penalty percent for a shot at `dist` (PF2e-style
            /// increments of the normal range), shared by the strike path and the forecast so
            /// the preview can never disagree with the executed hit.</summary>
            static int RangePenaltyPercent(LegionRangeSpec spec, int dist) =>
                dist <= spec.Normal
                    ? 0
                    : Math.Min(95, spec.PenaltyPerIncrement * ((dist - 1) / spec.Normal));

            /// <summary>The resolver's own base damage for one actor's basic attack — the same
            /// held-action/rung/theta computation `ApplyBasicAttack` performs, read-only.</summary>
            double BaseDamageFor(ActorState actor)
            {
                var envelope = _state.BasicAttackEnvelopeCompiled;
                var held = _state.HeldActionOf(actor.Setup.Key, envelope.ActionId);
                if (held is null) return 0;
                var theta = checked((int)actor.Derived.Get(DerivedStatChannels.ProgressionPower));
                return ActionBaseMath.BasePerHit(
                    ActionBaseDerivation.BasePowerMilli(
                        held.Kind, held.ActionId,
                        _state.EffectiveRungOf(actor.Setup.Key, envelope.ActionId),
                        RungPolicy.Table, ActionBaseTuningHub.Tuning),
                    BattleRuleset.PowerValue(theta));
            }

            /// <summary>Read-only forecast for one legal target (T1.2/A1): the Siege estimator
            /// mirror over live derived snapshots — never `RunBasicAttackStep`, which fires
            /// declarations and pays costs. Bounds: min = clean hit, max = clean × crit.</summary>
            LegionLegalTarget BuildForecast(
                ActorState actor, LegionUnit unit, ActorState enemy,
                bool ranged, bool retaliation, int dist)
            {
                var spec = ranged ? unit.EffectiveRange(_catalog.Action(unit.BasicAttackId)) : new LegionRangeSpec(1, 1, 0);
                var attSnap = _state.DerivedOf(actor.Setup.Key);
                var defSnap = _state.DerivedOf(enemy.Setup.Key);
                long dmgMin = 0, dmgMax = 0, killsMin = 0, killsMax = 0;
                long retMin = 0, retMax = 0;
                var hitMilli = 0;
                if (attSnap is not null && defSnap is not null)
                {
                    var livingAtt = (double)StackBody.LivingUnits(actor.Hp, actor.Setup.UnitCount, actor.Setup.UnitHp);
                    var factor = 1.0 - RangePenaltyPercent(spec, dist) / 100.0;
                    var clean = SiegeExpectedDamage.ExpectedDamage(attSnap, defSnap, BaseDamageFor(actor));
                    var crit = SiegeExpectedDamage.CritMultiplier(attSnap, defSnap);
                    dmgMin = (long)Math.Round(clean * livingAtt * factor);
                    dmgMax = (long)Math.Round(clean * crit * livingAtt * factor);
                    var livingDef = StackBody.LivingUnits(enemy.Hp, enemy.Setup.UnitCount, enemy.Setup.UnitHp);
                    killsMin = livingDef - StackBody.LivingUnits(Math.Max(0, enemy.Hp - dmgMin), enemy.Setup.UnitCount, enemy.Setup.UnitHp);
                    killsMax = livingDef - StackBody.LivingUnits(Math.Max(0, enemy.Hp - dmgMax), enemy.Setup.UnitCount, enemy.Setup.UnitHp);
                    hitMilli = SiegeHitChance.EstimateMilli(attSnap, defSnap);
                    if (retaliation)
                    {
                        var retClean = SiegeExpectedDamage.ExpectedDamage(defSnap, attSnap, BaseDamageFor(enemy));
                        var retCrit = SiegeExpectedDamage.CritMultiplier(defSnap, attSnap);
                        var livingAfterMax = (double)StackBody.LivingUnits(Math.Max(0, enemy.Hp - dmgMax), enemy.Setup.UnitCount, enemy.Setup.UnitHp);
                        var livingAfterMin = (double)StackBody.LivingUnits(Math.Max(0, enemy.Hp - dmgMin), enemy.Setup.UnitCount, enemy.Setup.UnitHp);
                        retMin = (long)Math.Round(retClean * livingAfterMax);
                        retMax = (long)Math.Round(retClean * retCrit * livingAfterMin);
                    }
                }
                return new LegionLegalTarget(
                    enemy.Setup.Key, ranged ? "ranged" : "melee", retaliation,
                    StackBody.LivingUnits(enemy.Hp, enemy.Setup.UnitCount, enemy.Setup.UnitHp),
                    enemy.Hp,
                    DamageMin: Math.Max(0, dmgMin), DamageMax: Math.Max(0, dmgMax),
                    KillsMin: Math.Max(0, killsMin), KillsMax: Math.Max(0, killsMax),
                    RetaliationDamageMin: Math.Max(0, retMin), RetaliationDamageMax: Math.Max(0, retMax),
                    HitChanceMilli: hitMilli,
                    RangeBand: ranged ? (dist > spec.Normal ? "beyondNormal" : "normal") : "melee",
                    ShotsLeft: ranged ? _shotsLeft[actor.Setup.Key] : 0);
            }

            /// <summary>Side that owns the currently active stack ("squad"/"wave"), or null
            /// when finished/none — the endpoint's authority check for AI-driven turns (T1.5).</summary>
            public string? ActiveSide()
            {
                if (AdvanceRoundIfExhausted()) return null;
                var actor = _queue.FirstOrDefault(a => a.Alive);
                return actor?.Setup.Side;
            }

            /// <summary>Cheapest reachable head (cost, then col/row) whose footprint stands
            /// adjacent to `target` — the deterministic approach the interactive intent falls
            /// back to when the caller names a target but no approach hex (AI callers).</summary>
            HexCoord? ChooseMeleeApproach(ActorState actor, LegionUnit unit, ActorState target)
            {
                var reached = ReachableHeads(actor, unit);
                HexCoord? best = null;
                var bestCost = int.MaxValue;
                foreach (var head in reached.Keys.OrderBy(h => h.Col).ThenBy(h => h.Row))
                {
                    var fp = HexOccupancy.Footprint(head, _facing[actor.Setup.Key], unit.IsDoubleWide);
                    if (!HexPathfinder.Adjacent(fp, _board.FootprintOf(target.Setup.Key))) continue;
                    if (reached[head] < bestCost) { bestCost = reached[head]; best = head; }
                }
                return best;
            }

            Dictionary<HexCoord, int> ReachableHeads(ActorState actor, LegionUnit unit)
            {
                var key = actor.Setup.Key;
                var start = _board.FootprintOf(key)[0];
                var dir = _facing[key];
                var budget = (int)unit.Band.Speed;
                bool LandingLegal(HexCoord h) =>
                    _board.CanPlace(key, HexOccupancy.Footprint(h, dir, unit.IsDoubleWide));
                bool TransitLegal(HexCoord h) => unit.Flying || LandingLegal(h);

                var dist = new Dictionary<HexCoord, int> { [start] = 0 };
                var frontier = new PriorityQueue<HexCoord, (int Cost, int Col, int Row)>();
                frontier.Enqueue(start, (0, start.Col, start.Row));
                while (frontier.TryDequeue(out var cur, out var prio))
                {
                    if (prio.Cost != dist[cur]) continue;
                    for (var d = 0; d < 6; d++)
                    {
                        var next = cur.Neighbor(d);
                        if (!_board.Spec.Contains(next) || !TransitLegal(next)) continue;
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
                return dist;
            }

            /// <summary>Called by the endpoint host around its AI-driving loop (T1.5):
            /// stamps how many server-AI activations the last endpoint call folded in.</summary>
            public void NoteAiSteps(int steps) => _aiStepsThisCall = steps;

            public LegionSessionState Snapshot()
            {
                AdvanceRoundIfExhausted();
                var state = new LegionSessionState(
                _round,
                _finished ? null : _queue.FirstOrDefault(a => a.Alive)?.Setup.Key,
                _queue.Where(a => a.Alive).Select(a => a.Setup.Key).ToArray(),
                Victor(), _finished,
                _state.Actors.Select(a => new LegionActorResult(
                    a.Setup.Key, a.Setup.Side, _unitByKey[a.Setup.Key].Id,
                    StackBody.LivingUnits(a.Hp, a.Setup.UnitCount, a.Setup.UnitHp),
                    a.Hp, a.Alive, _lastFootprint[a.Setup.Key])).ToArray(),
                _log.ToArray(),
                _aiStepsThisCall);
                _aiStepsThisCall = 0;
                return state;
            }

            public LegionBattleResult Result() => new(
                Victor(), _round,
                Snapshot().Actors, _log.ToArray());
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
