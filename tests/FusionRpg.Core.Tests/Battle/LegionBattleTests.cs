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
      "7":{"hp":80,"attack":16,"defense":16,"damageMin":12,"damageMax":18,"speed":12,"shots":0}}}
    """;
    const string Vocab = """{"abilities":{"legion.flying":{},"legion.shooter":{}}}""";
    const string Actions = """
    {"entries":[
      {"id":"fantasy.basic-attack","name":"Basic Attack","command":"attack"},
      {"id":"fantasy.wait","name":"Wait","command":"wait"},
      {"id":"fantasy.defend","name":"Defend","command":"defend"}
    ]}
    """;
    const string Units = """
    {"entries":[
      {"id":"fantasy.spearman","name":"Spearman","tier":1,"role":"melee","size":"single","flying":false,"basicAttack":"fantasy.basic-attack","actions":["fantasy.basic-attack","fantasy.wait","fantasy.defend"],"abilities":[]},
      {"id":"fantasy.seraph","name":"Seraph","tier":7,"role":"melee","size":"single","flying":true,"basicAttack":"fantasy.basic-attack","actions":["fantasy.basic-attack","fantasy.wait","fantasy.defend"],"abilities":[{"id":"legion.flying","val":0}]}
    ]}
    """;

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
}
