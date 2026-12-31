using FusionRpg.Core.Battle;
using FusionRpg.Core.Battle.Legion;
using Xunit;
using static FusionRpg.Core.Battle.BattleEngine;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>
/// Legion loop contract (fantasy legion slice, Wave 5): the driver owns ordering,
/// movement and retaliation bookkeeping; every hit is the engine's. Deterministic
/// replay is the acceptance gate — same catalog + armies + seed, byte-identical log.
/// </summary>
public class LegionBattleTests
{
    const string Bands = """
    {"bands":{
      "1":{"hp":12,"attack":4,"defense":4,"damageMin":1,"damageMax":2,"speed":4,"shots":0},
      "2":{"hp":10,"attack":5,"defense":3,"damageMin":1,"damageMax":3,"speed":4,"shots":12},
      "7":{"hp":80,"attack":16,"defense":16,"damageMin":12,"damageMax":18,"speed":12,"shots":0}}}
    """;
    const string Vocab = """{"abilities":{"legion.flying":{},"legion.shooter":{}}}""";
    const string Actions = """
    {"entries":[
      {"id":"fantasy.move","name":"Move","command":"move","delivery":"path"},
      {"id":"fantasy.basic-attack","name":"Basic Attack","command":"attack","range":{"melee":{"normal":1,"max":1,"penaltyPerIncrement":0},"ranged":{"normal":12,"max":24,"penaltyPerIncrement":15}}},
      {"id":"fantasy.wait","name":"Wait","command":"wait"},
      {"id":"fantasy.defend","name":"Defend","command":"defend"}
    ]}
    """;
    const string Units = """
    {"entries":[
      {"id":"fantasy.spearman","name":"Spearman","tier":1,"role":"melee","size":"single","flying":false,"basicAttack":"fantasy.basic-attack","actions":["fantasy.move","fantasy.basic-attack","fantasy.wait","fantasy.defend"],"abilities":[]},
      {"id":"fantasy.bowman","name":"Bowman","tier":2,"role":"ranged","size":"single","flying":false,"basicAttack":"fantasy.basic-attack","range":{"normal":2,"max":16,"penaltyPerIncrement":50},"actions":["fantasy.move","fantasy.basic-attack","fantasy.wait","fantasy.defend"],"abilities":[{"id":"legion.shooter","val":0}]},
      {"id":"fantasy.seraph","name":"Seraph","tier":7,"role":"melee","size":"single","flying":true,"basicAttack":"fantasy.basic-attack","actions":["fantasy.move","fantasy.basic-attack","fantasy.wait","fantasy.defend"],"abilities":[{"id":"legion.flying","val":0}]}
    ]}
    """;

    static LegionUnitCatalog CatalogWith(string unitsJson) => LegionUnitCatalog.LoadText(unitsJson, Actions, Vocab, Bands);

    static LegionUnitCatalog Catalog() => LegionUnitCatalog.LoadText(Units, Actions, Vocab, Bands);
    static LegionStackChoice[] Army(string unit, long n) => new[] { new LegionStackChoice(unit, n) };

    [Fact]
    public void Play_is_deterministic_for_same_seed()
    {
        var a = LegionBattle.Play(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var b = LegionBattle.Play(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        Assert.Equal(a.VictorSide, b.VictorSide);
        Assert.Equal(a.Rounds, b.Rounds);
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(
            a.Actors.Select(x => (x.Key, x.UnitsRemaining, x.HpRemaining)),
            b.Actors.Select(x => (x.Key, x.UnitsRemaining, x.HpRemaining)));
    }

    [Fact]
    public void Play_higher_tier_wins_at_equal_count_and_speed_moves_first()
    {
        var r = LegionBattle.Play(Catalog(), Army("fantasy.spearman", 5), Army("fantasy.seraph", 5), 42);
        Assert.True(r.VictorSide == "wave",
            $"rounds={r.Rounds} log={r.Log.Count} first=[{(r.Log.Count>0?r.Log[0]:"")}] last=[{(r.Log.Count>0?r.Log[^1]:"")}] actors={string.Join("; ", r.Actors.Select(a => $"{a.Key} hp={a.HpRemaining} left={a.UnitsRemaining}"))}");
        // Seraph speed 12 > spearman 4: the first logged activation is the seraph's.
        Assert.StartsWith("r1 wave:0", r.Log[0]);
    }

    [Fact]
    public void Play_defend_decision_is_honoured_and_battle_completes()
    {
        var defended = false;
        var r = LegionBattle.Play(Catalog(), Army("fantasy.seraph", 3), Army("fantasy.spearman", 10), 7,
            new LegionBattleOptions(Decide: act =>
            {
                if (!defended && act.ActorKey == "squad:0") { defended = true; return LegionActionKind.Defend; }
                return LegionActionKind.Attack;
            }));
        Assert.Contains(r.Log, l => l.Contains("defends"));
        Assert.NotNull(r.VictorSide);
    }

    [Fact]
    public void Session_stepped_to_finish_equals_Play()
    {
        var played = LegionBattle.Play(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var session = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        while (!session.Step()) { }
        var stepped = session.Result();
        Assert.Equal(played.VictorSide, stepped.VictorSide);
        Assert.Equal(played.Rounds, stepped.Rounds);
        Assert.Equal(played.Log, stepped.Log);
        Assert.Equal(
            played.Actors.Select(a => (a.Key, a.UnitsRemaining, a.HpRemaining)),
            stepped.Actors.Select(a => (a.Key, a.UnitsRemaining, a.HpRemaining)));
    }

    [Fact]
    public void Session_snapshot_orders_queue_by_speed_and_names_active()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var snap = s.Snapshot();
        Assert.Equal(1, snap.Round);
        Assert.Equal("wave:0", snap.ActiveKey);
        Assert.Equal(new[] { "wave:0", "squad:0" }, snap.QueueKeys);
        Assert.False(snap.IsFinished);
        Assert.Equal(2, snap.Actors.Count);
    }

    [Fact]
    public void Session_step_wait_requeues_and_defend_logs_once()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.seraph", 3), Army("fantasy.spearman", 10), 7);
        // wave spearman is slower; squad seraph acts first — wait it once.
        Assert.False(s.Step("fantasy.wait"));
        Assert.Contains(s.Snapshot().Log, l => l.Contains("waits"));
        Assert.False(s.Step("fantasy.basic-attack"));
        Assert.False(s.Step("fantasy.defend"));
        Assert.Contains(s.Snapshot().Log, l => l.Contains("defends"));
        Assert.ThrowsAny<Exception>(() => s.Step("fantasy.nope"));
    }

    [Fact]
    public void Session_legal_surface_tracks_reach_and_targets_by_activation()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var atStart = s.LegalForActive();
        Assert.Equal("wave:0", atStart.ActiveKey);
        Assert.NotEmpty(atStart.Moves);
        Assert.All(atStart.Moves, m => Assert.InRange(m.Cost, 0, 12));
        // Seraph at col 14, spearman at col 0: speed 12 cannot reach adjacency yet.
        Assert.DoesNotContain(atStart.Targets, t => t.TargetKey == "squad:0");

        // First activation advances the seraph across the field.
        s.Step("fantasy.basic-attack");
        s.Step("fantasy.basic-attack");
        var mid = s.LegalForActive();
        // Round 2 opens with the seraph again (speed 12): now adjacent-reachable.
        Assert.Equal("wave:0", mid.ActiveKey);
        var target = Assert.Single(mid.Targets);
        Assert.Equal("squad:0", target.TargetKey);
        Assert.Equal("melee", target.Delivery);
        Assert.True(target.Retaliation);
        // Spearman lost 2 units to the Seraph's round-1 retaliation.
        Assert.Equal(8, target.TargetUnits);
    }

    [Fact]
    public void Session_illegal_intent_refusal_does_not_consume_activation()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        Assert.Equal("wave:0", s.Snapshot().ActiveKey);
        // Unreachable approach: refused by name, and the activation must survive.
        Assert.Throws<ArgumentException>(() =>
            s.Step("fantasy.basic-attack", HexCoord.FromOffset(1, 1), "squad:0"));
        var snap = s.Snapshot();
        Assert.Equal("wave:0", snap.ActiveKey);
        Assert.Equal(new[] { "wave:0", "squad:0" }, snap.QueueKeys);
        Assert.DoesNotContain(snap.Log, l => l.Contains("moves to"));
        Assert.Empty(s.DrainOutcomes());
        // The same stack can still act legally afterwards.
        var legal = s.LegalForActive();
        var dest = legal.Moves.First(m => m.Cost > 0).Head;
        Assert.False(s.Step("fantasy.move", dest, null));
        Assert.Equal("squad:0", s.Snapshot().ActiveKey);
    }

    [Fact]
    public void Session_move_records_movement_result_and_outcome()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var legal = s.LegalForActive();
        var dest = legal.Moves.First(m => m.Cost >= 3).Head;
        Assert.False(s.Step("fantasy.move", dest, null));
        var outcome = Assert.Single(s.DrainOutcomes());
        Assert.NotNull(outcome.Movement);
        Assert.Equal("wave:0", outcome.Movement!.ActorKey);
        Assert.Equal("path", outcome.Movement.Delivery);
        Assert.Equal(dest, outcome.Movement.LandingFootprint[0]);
        Assert.Equal(dest, outcome.Movement.PathHeads[^1]);
        Assert.True(outcome.Movement.Distance >= 3);
        Assert.Equal(s.Snapshot().QueueKeys, outcome.State.QueueKeys);
    }

    [Fact]
    public void Session_outcomes_replay_identically_for_same_seed()
    {
        static string Fingerprint(BattleEngine.LegionBattle.Session s)
        {
            var parts = new List<string>();
            while (!s.Snapshot().IsFinished)
            {
                s.Step();
                foreach (var o in s.DrainOutcomes())
                    parts.Add($"{o.AttackerKey}>{o.TargetKey} d={o.SignedDelta} r={o.Retaliated} mv={o.Movement?.Distance ?? -1}");
            }
            return string.Join(";", parts);
        }
        var a = Fingerprint(new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42));
        var b = Fingerprint(new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42));
        Assert.Equal(a, b);
        Assert.Contains(">", a);
    }

    [Fact]
    public void Session_wait_without_queued_enemy_logs_waits_instead_of_auto_moving()
    {
        // Seraph speed 12 acts first; after it waits, only its ally... use spearman vs seraph:
        // spearman (speed 4) is last in round 1's queue — waiting there must log "waits",
        // never silently auto-move (stanceOf in the GUI reads this line).
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        Assert.Equal("wave:0", s.Snapshot().ActiveKey);
        s.Step(); // seraph acts (auto)
        s.Step("fantasy.wait"); // spearman is the only stack left this round
        var snap = s.Snapshot();
        Assert.Contains(snap.Log, l => l.Contains("squad:0 waits"));
        Assert.DoesNotContain(snap.Log, l => l.Contains("squad:0 moves"));
        Assert.Equal("squad:0", snap.ActiveKey);
    }

    [Fact]
    public void Session_unknown_action_id_refusal_does_not_consume_activation()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        Assert.Equal("wave:0", s.Snapshot().ActiveKey);
        Assert.Throws<LegionCatalogException>(() => s.Step("fantasy.nope"));
        Assert.Throws<ArgumentException>(() => s.Step("fantasy.move", null, "squad:0"));
        var snap = s.Snapshot();
        Assert.Equal("wave:0", snap.ActiveKey);
        Assert.Equal(new[] { "wave:0", "squad:0" }, snap.QueueKeys);
        Assert.Empty(s.DrainOutcomes());
    }

    [Fact]
    public void Session_ai_steps_stamp_is_reported_once_then_reset()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        s.Step();
        s.NoteAiSteps(2);
        Assert.Equal(2, s.Snapshot().AiStepsThisCall);
        Assert.Equal(0, s.Snapshot().AiStepsThisCall);
    }

    [Fact]
    public void Legal_threat_surface_lists_enemy_strike_heads()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        s.Step("fantasy.basic-attack"); // seraph advances (auto, wave side via Step null-target path)
        s.Step("fantasy.basic-attack");
        var legal = s.LegalForActive();
        // Round 2 opens with the seraph (wave:0) active again — the threat is the
        // spearman's (squad:0) strike reach against the seraph.
        Assert.Equal("wave:0", legal.ActiveKey);
        Assert.NotNull(legal.Threats);
        var threat = Assert.Single(legal.Threats!);
        Assert.Equal("squad:0", threat.EnemyKey);
        Assert.NotEmpty(threat.ThreatHeads);
        var seraph = s.Snapshot().Actors.Single(a => a.Key == "wave:0").Footprint;
        Assert.All(threat.ThreatHeads, h =>
            Assert.True(HexPathfinder.Adjacent(
                HexOccupancy.Footprint(h, 0, false), seraph),
                $"threat head {h} is not adjacent to the seraph's footprint"));
    }

    [Fact]
    public void Legal_threat_surface_includes_ranged_enemy_in_max_range()
    {
        // Bowman (squad, ranged 2/16) active first after seraph waits: the seraph is the
        // only enemy and out of melee reach — but bowman as ACTIVE means threats are the
        // seraph's against bowman. Flip sides: seraph active, bowman threatens by range.
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.bowman", 5), Army("fantasy.seraph", 3), 42);
        Assert.Equal("wave:0", s.Snapshot().ActiveKey); // seraph speed 12 first
        var legal = s.LegalForActive();
        Assert.NotNull(legal.Threats);
        var threat = Assert.Single(legal.Threats!);
        Assert.Equal("squad:0", threat.EnemyKey);
        // Ranged threat heads = bowman's current footprint (fires from where it stands).
        Assert.Equal(
            s.Snapshot().Actors.Single(a => a.Key == "squad:0").Footprint,
            threat.ThreatHeads);
    }

    [Fact]
    public void Legal_surface_is_empty_and_safe_when_finished()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        while (!s.Step()) { }
        var legal = s.LegalForActive();
        Assert.Null(legal.ActiveKey);
        Assert.Empty(legal.Moves);
        Assert.Empty(legal.Targets);
        Assert.True(legal.Threats is null || legal.Threats.Count == 0);
    }

    [Fact]
    public void Session_custom_placement_lands_on_chosen_heads()
    {
        var s = new LegionBattle.Session(
            Catalog(),
            Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42,
            placements: new[]
            {
                new LegionPlacement("squad", 0, HexCoord.FromOffset(1, 5)),
                new LegionPlacement("wave", 0, HexCoord.FromOffset(13, 4)),
            });
        var snap = s.Snapshot();
        Assert.Equal(HexCoord.FromOffset(1, 5), snap.Actors.Single(a => a.Key == "squad:0").Footprint[0]);
        Assert.Equal(HexCoord.FromOffset(13, 4), snap.Actors.Single(a => a.Key == "wave:0").Footprint[0]);
    }

    [Fact]
    public void Session_placement_outside_zone_or_occupied_is_refused_by_name()
    {
        var outside = Assert.Throws<ArgumentException>(() => new LegionBattle.Session(
            Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42,
            placements: new[] { new LegionPlacement("squad", 0, HexCoord.FromOffset(7, 5)) }));
        Assert.Contains("deployment zone", outside.Message);

        var occupied = Assert.Throws<ArgumentException>(() => new LegionBattle.Session(
            Catalog(),
            new[] { new LegionStackChoice("fantasy.spearman", 10), new LegionStackChoice("fantasy.bowman", 5) },
            Army("fantasy.seraph", 3), 42,
            placements: new[]
            {
                new LegionPlacement("squad", 1, HexCoord.FromOffset(0, 1)),
            }));
        Assert.Contains("collides", occupied.Message);
    }

    [Fact]
    public void Session_double_wide_placement_tail_must_stay_in_zone()
    {
        // Gryphon (double-wide, wave facing -Q): head col 14 → tail col 13 (in zone).
        var ok = new LegionBattle.Session(
            Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42,
            placements: new[] { new LegionPlacement("wave", 0, HexCoord.FromOffset(14, 3)) });
        Assert.Equal(HexCoord.FromOffset(14, 3), ok.Snapshot().Actors.Single(a => a.Key == "wave:0").Footprint[0]);
        // Fixture seraph is single-wide: footprint is exactly the head.
        Assert.Equal(1, ok.Snapshot().Actors.Single(a => a.Key == "wave:0").Footprint.Count);

        // Seraph fixture is single-wide; use gryphon via real-pack-independent fixture:
        // squad spearman is single too — double-wide zone violation is exercised through
        // the wave gryphon in the real pack test below; here pin head-at-13 tail-at-12:
        // a single-wide at col 13 is legal, and col 12 must refuse for squad side.
        var refused = Assert.Throws<ArgumentException>(() => new LegionBattle.Session(
            Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42,
            placements: new[] { new LegionPlacement("wave", 0, HexCoord.FromOffset(12, 3)) }));
        Assert.Contains("deployment zone", refused.Message);
    }

    [Fact]
    public void Session_custom_head_colliding_with_later_default_is_refused_by_name()
    {
        // squad:0 custom at (0,2) == squad:1's default spot (owman has no placement).
        var ex = Assert.Throws<ArgumentException>(() => new LegionBattle.Session(
            Catalog(),
            new[] { new LegionStackChoice("fantasy.spearman", 10), new LegionStackChoice("fantasy.bowman", 5) },
            Army("fantasy.seraph", 3), 42,
            placements: new[] { new LegionPlacement("squad", 0, HexCoord.FromOffset(0, 2)) }));
        Assert.Contains("collides", ex.Message);
    }

    [Fact]
    public void Session_duplicate_placement_is_refused_by_name()
    {
        var ex = Assert.Throws<ArgumentException>(() => new LegionBattle.Session(
            Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42,
            placements: new[]
            {
                new LegionPlacement("squad", 0, HexCoord.FromOffset(0, 3)),
                new LegionPlacement("squad", 0, HexCoord.FromOffset(1, 3)),
            }));
        Assert.Contains("duplicate placement", ex.Message);
    }

    [Fact]
    public void Real_fantasy_pack_battle_replays_identically()
    {
        var dir = Environment.GetEnvironmentVariable("FANTASY_PACK_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return; // standalone clone: siblings absent by design
        var legion = Path.Combine(dir, "data", "seed", "legion");
        var catalog = LegionUnitCatalog.LoadText(
            File.ReadAllText(Path.Combine(legion, "units.v1.json")),
            File.ReadAllText(Path.Combine(legion, "actions.v1.json")),
            File.ReadAllText(Path.Combine(legion, "_registry", "ability-vocab.v1.json")),
            File.ReadAllText(Path.Combine(legion, "_tuning", "tier-bands.v1.json")));

        var squad = new[] { new LegionStackChoice("fantasy.spearman", 10), new LegionStackChoice("fantasy.bowman", 5) };
        var wave = new[] { new LegionStackChoice("fantasy.gryphon", 5) };
        var a = LegionBattle.Play(catalog, squad, wave, 42);
        var b = LegionBattle.Play(catalog, squad, wave, 42);

        Assert.NotNull(a.VictorSide);
        Assert.True(a.Rounds >= 1);
        Assert.Equal(a.Log, b.Log);
        Assert.Equal(a.VictorSide, b.VictorSide);
        Assert.All(a.Actors, x => Assert.InRange(x.UnitsRemaining,
            0, x.Key == "squad:0" ? 10 : x.Key == "squad:1" ? 5 : 5));
    }

    [Fact]
    public void Real_fantasy_pack_double_wide_placement_tail_must_stay_in_zone()
    {
        // T9.4: the fixture catalog's only double-wide candidate was single-wide in
        // disguise; pin the REAL Gryphon (double-wide, wave facing -Q) instead.
        var dir = Environment.GetEnvironmentVariable("FANTASY_PACK_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return; // standalone clone: siblings absent by design
        var legion = Path.Combine(dir, "data", "seed", "legion");
        var catalog = LegionUnitCatalog.LoadText(
            File.ReadAllText(Path.Combine(legion, "units.v1.json")),
            File.ReadAllText(Path.Combine(legion, "actions.v1.json")),
            File.ReadAllText(Path.Combine(legion, "_registry", "ability-vocab.v1.json")),
            File.ReadAllText(Path.Combine(legion, "_tuning", "tier-bands.v1.json")));
        var squad = new[] { new LegionStackChoice("fantasy.spearman", 10) };

        // Head col 14 → tail col 13: whole footprint inside wave zone (13..14).
        var ok = new LegionBattle.Session(
            catalog, squad, new[] { new LegionStackChoice("fantasy.gryphon", 5) }, 42,
            placements: new[] { new LegionPlacement("wave", 0, HexCoord.FromOffset(14, 3)) });
        var fp = ok.Snapshot().Actors.Single(a => a.Key == "wave:0").Footprint;
        Assert.Equal(2, fp.Count);
        Assert.Equal(HexCoord.FromOffset(14, 3), fp[0]);
        Assert.Equal(HexCoord.FromOffset(13, 3), fp[1]);

        // Head col 13 → tail col 12: tail leaves the wave zone → refused by name.
        var refused = Assert.Throws<ArgumentException>(() => new LegionBattle.Session(
            catalog, squad, new[] { new LegionStackChoice("fantasy.gryphon", 5) }, 42,
            placements: new[] { new LegionPlacement("wave", 0, HexCoord.FromOffset(13, 3)) }));
        Assert.Contains("deployment zone", refused.Message);
    }

    [Fact]
    public void Session_move_intent_repositions_and_ends_activation()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var legal = s.LegalForActive();
        Assert.Equal("wave:0", legal.ActiveKey);
        var dest = legal.Moves.First(m => m.Cost > 0).Head;
        Assert.False(s.Step("fantasy.move", dest, null));
        var snap = s.Snapshot();
        Assert.Equal("squad:0", snap.ActiveKey);
        Assert.Equal(dest, snap.Actors.Single(a => a.Key == "wave:0").Footprint[0]);
        Assert.Contains(snap.Log, l => l.Contains("moves to"));
    }

    [Fact]
    public void Session_move_intent_refuses_occupied_and_missing_destination()
    {
        // Squad fields seraph (row 1, speed 12, active first) behind spearman (row 2):
        // the occupied landing hex is inside budget, so refusal is the occupied branch.
        var s = new LegionBattle.Session(Catalog(),
            new[] { new LegionStackChoice("fantasy.seraph", 3), new LegionStackChoice("fantasy.spearman", 10) },
            Army("fantasy.spearman", 5), 42);
        Assert.Equal("squad:0", s.Snapshot().ActiveKey);
        var occupied = s.Snapshot().Actors.Single(a => a.Key == "squad:1").Footprint[0];
        var ex = Assert.Throws<ArgumentException>(() => s.Step("fantasy.move", occupied, null));
        Assert.Contains("occupied", ex.Message);
        Assert.Throws<ArgumentException>(() => s.Step("fantasy.move", null, null));
        Assert.Throws<ArgumentException>(() => s.Step("fantasy.move", HexCoord.FromOffset(7, 5), "squad:0"));
    }

    [Fact]
    public void Session_melee_intent_from_player_chosen_approach_strikes()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        s.Step("fantasy.basic-attack");
        s.Step("fantasy.basic-attack");
        var legal = s.LegalForActive();
        Assert.Equal("wave:0", legal.ActiveKey);
        var targetFp = s.Snapshot().Actors.Single(a => a.Key == "squad:0").Footprint;
        var approach = legal.Moves.Select(m => m.Head)
            .First(h => HexPathfinder.Adjacent(HexOccupancy.Footprint(h, 3, false), targetFp));
        var hpBefore = s.Snapshot().Actors.Single(a => a.Key == "squad:0").HpRemaining;
        s.Step("fantasy.basic-attack", approach, "squad:0");
        var snap = s.Snapshot();
        Assert.Equal(approach, snap.Actors.Single(a => a.Key == "wave:0").Footprint[0]);
        Assert.True(snap.Actors.Single(a => a.Key == "squad:0").HpRemaining < hpBefore);
    }

    [Fact]
    public void Session_melee_intent_unreachable_approach_is_refused()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var ex = Assert.Throws<ArgumentException>(() =>
            s.Step("fantasy.basic-attack", HexCoord.FromOffset(1, 1), "squad:0"));
        Assert.Contains("not reachable", ex.Message);
    }

    static long BowShotSeraphHp(string unitsJson, ulong seed)
    {
        // Variant fixture: bowman promoted to tier 7 (speed 12, acts first by setup order, shots
        // granted) and seraph demoted to tier 2 (defense 3, HP pool 30).
        var variant = unitsJson
            .Replace("\"tier\":2", "\"tier\":7")
            .Replace("\"id\":\"fantasy.seraph\",\"name\":\"Seraph\",\"tier\":7", "\"id\":\"fantasy.seraph\",\"name\":\"Seraph\",\"tier\":2");
        var bands = Bands.Replace("\"speed\":12,\"shots\":0", "\"speed\":12,\"shots\":12");
        var catalog = LegionUnitCatalog.LoadText(variant, Actions, Vocab, bands);
        var s = new LegionBattle.Session(catalog, Army("fantasy.bowman", 5), Army("fantasy.seraph", 3), seed);
        Assert.Equal("squad:0", s.Snapshot().ActiveKey);
        s.Step("fantasy.basic-attack", null, "wave:0");
        return s.Snapshot().Actors.Single(a => a.Key == "wave:0").HpRemaining;
    }

    [Fact]
    public void Session_ranged_intent_beyond_normal_range_takes_penalty()
    {
        var cleanUnits = Units.Replace("\"penaltyPerIncrement\":50", "\"penaltyPerIncrement\":0");
        // Find the first fixed seed where the clean shot lands (hit roll is seeded), then
        // compare the penalised variant on the identical roll sequence. (bowman range 2/16)
        ulong seed = 42;
        long clean = 30;
        while (seed < 200 && (clean = BowShotSeraphHp(cleanUnits, seed)) >= 30) seed++;
        Assert.True(seed < 200, "no landing seed found for the clean shot");
        var penalised = BowShotSeraphHp(Units, seed);
        Assert.True(penalised > clean, $"seed={seed} penalised={penalised} clean={clean}: beyond-normal shot must deal less");
    }

    [Fact]
    public void Session_ranged_intent_beyond_max_range_is_refused()
    {
        var s = new LegionBattle.Session(
            CatalogWith(Units.Replace("\"max\":16", "\"max\":5")),
            Army("fantasy.bowman", 5), Army("fantasy.seraph", 3), 42);
        s.Step("fantasy.wait");
        var ex = Assert.Throws<ArgumentException>(() => s.Step("fantasy.basic-attack", null, "wave:0"));
        Assert.Contains("beyond ranged max", ex.Message);
        Assert.Throws<ArgumentException>(() =>
            s.Step("fantasy.basic-attack", HexCoord.FromOffset(2, 2), "wave:0"));
    }

    [Fact]
    public void Legal_forecast_fields_are_sane_and_banded()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        s.Step("fantasy.basic-attack");
        s.Step("fantasy.basic-attack");
        var t = Assert.Single(s.LegalForActive().Targets);
        Assert.Equal("melee", t.RangeBand);
        Assert.True(t.DamageMin >= 0 && t.DamageMax >= t.DamageMin, $"dmg {t.DamageMin}..{t.DamageMax}");
        Assert.True(t.KillsMax >= t.KillsMin && t.KillsMax <= t.TargetUnits);
        Assert.True(t.Retaliation);
        Assert.True(t.RetaliationDamageMax >= t.RetaliationDamageMin && t.RetaliationDamageMin >= 0);
        Assert.InRange(t.HitChanceMilli, 0, 1000);
    }

    [Fact]
    public void Legal_forecast_does_not_mutate_session_state_or_rng()
    {
        var probed = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        var plain = new LegionBattle.Session(Catalog(), Army("fantasy.spearman", 10), Army("fantasy.seraph", 3), 42);
        while (!probed.Snapshot().IsFinished)
        {
            _ = probed.LegalForActive();
            _ = probed.LegalForActive();
            Assert.Equal(plain.Snapshot().ActiveKey, probed.Snapshot().ActiveKey);
            var a = probed.Step();
            var b = plain.Step();
            Assert.Equal(b, a);
        }
        Assert.Equal(plain.Result().Log, probed.Result().Log);
        Assert.Equal(
            plain.Result().Actors.Select(x => (x.Key, x.HpRemaining)),
            probed.Result().Actors.Select(x => (x.Key, x.HpRemaining)));
    }

    [Fact]
    public void Legal_ranged_target_reports_beyond_normal_band_and_shots()
    {
        var s = new LegionBattle.Session(Catalog(), Army("fantasy.bowman", 5), Army("fantasy.seraph", 3), 42);
        s.Step("fantasy.wait"); // seraph (speed 12) passes to bowman
        var t = Assert.Single(s.LegalForActive().Targets);
        Assert.Equal("ranged", t.Delivery);
        Assert.Equal("beyondNormal", t.RangeBand); // distance ~14 > bowman normal 2
        Assert.Equal(12, t.ShotsLeft);
    }
}
