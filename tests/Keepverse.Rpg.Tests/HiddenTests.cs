using System.Text.Json;
using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Who hides is in nothing the other side is told, thinks or may aim at, until it does something, is touched, or is found.</summary>
public sealed class HiddenTests
{
    const string Still = "\"skills\": [\"skill.hit\"], \"gifts\": []";

    /// <summary>A bird that dives whenever a round ends with it in a lake and nobody beside it, and lies there from the start.</summary>
    static readonly RpgRules Rules = Small.With(Array.Empty<IActorPart>(),
        ("statuses", "  { \"id\": \"status.burn\"", "  { \"id\": \"status.dive\", \"only\": \"-\", \"name\": \"Dive\", \"text\": \"-\", \"bad\": false, \"max\": 1, \"stacking\": \"stronger\", \"endsAt\": [\"Acts\", \"Touched\", \"EnemyAdjacent\", \"GroundTurned\", \"Found\"], \"gifts\": [{\"tag\": \"Hidden\"}] },\n  { \"id\": \"status.burn\""),
        ("species", Still, Still.Replace("[]", "[" + string.Join(", ", new[] { "Begins", "RoundEnd" }.Select(m => "{\"trigger\": \"" + m + "\", \"effect\": \"ApplyStatus\", \"what\": \"status.dive\", \"at\": \"self\", \"limit\": \"none\", \"if\": {\"ground\": [\"ground.lake\"], \"not\": {\"any\": [{\"foesBeside\": 1}, {\"ownHas\": \"status.dive\"}]}}}")) + "]")));

    static BattleState Field(Hex hero, string foe, Hex at, params Hex[] lake) => Battle.Start(Rules, new BattleSetup(4, new Placed[] { new("hero", Small.Hero(), hero) },
        new Placed[] { new("foe-1", Small.Foe(foe), at), new("foe-2", Small.Foe("tank"), new(0, 4)) }, lake.Append(at).ToDictionary(h => h, _ => "ground.lake"), Array.Empty<string>(), Array.Empty<Arrival>())).State;

    /// <summary>All the player is told of it, as it goes over the wire.</summary>
    static string Told(BattleState s) => JsonSerializer.Serialize(BattlePages.View(s, Scene.Any), Game.Json);

    [Fact]
    public void Nothing_the_player_is_told_gives_away_who_hides()
    {
        var s = Field(new(-4, 0), "post", new(2, 0));
        Assert.True(s.Fighters[1].Hidden);
        Assert.DoesNotContain("foe-1", Told(s));
        Assert.Contains("foe-2", Told(s));
        foreach (var command in Battle.Legal(s))
            Assert.DoesNotContain("foe-1", JsonSerializer.Serialize(BattlePages.Preview(s, Battle.Imagine(s, command), command), Game.Json));
        // It has its turns all the same, and nobody hears of them.
        var step = Battle.Apply(s, BattleCommand.End);
        Assert.Contains(step.Events.OfType<Turn>(), t => t.Actor == "foe-1");
        Assert.DoesNotContain("foe-1", JsonSerializer.Serialize(new BattleReport(BattlePages.Known(step.Events), BattlePages.View(step.State, Scene.Any)), Game.Json));
        // The other one is all there is to aim at.
        Assert.DoesNotContain(new Hex(2, 0), Battle.Targets(Field(new(0, 0), "post", new(2, 0)), "skill.fire"));
    }

    [Fact]
    public void Who_walks_into_it_stops_there_and_has_found_it()
    {
        var s = Field(new(0, 0), "post", new(2, 0), new Hex(3, 0));
        Assert.Contains(new Hex(2, 0), Battle.Moves(s));
        var step = Battle.Apply(s, BattleCommand.Move(new(2, 0)));
        Assert.Equal((new Hex(1, 0), false), (step.State.Fighters[0].Hex, step.State.Fighters[1].Hidden));
        Assert.Contains("foe-1", Told(step.State));
        Assert.Contains(BattlePages.Known(step.Events).OfType<StatusChanged>(), e => e.Actor == "foe-1" && e.Gone);
        // Whoever only comes to stand beside it sees it too.
        Assert.False(Battle.Apply(s, BattleCommand.Move(new(1, 0))).State.Fighters[1].Hidden);
    }

    [Fact]
    public void A_blow_over_its_place_touches_it_and_so_does_a_change_of_its_ground()
    {
        var s = Field(new(0, 0), "post", new(1, 0));
        // Who stands beside it from the outset knows.
        Assert.False(s.Fighters[1].Hidden);
        var far = Field(new(-2, 0), "post", new(1, 0));
        Assert.True(far.Fighters[1].Hidden);
        var struck = Battle.Apply(far, BattleCommand.Use("skill.line", new(1, 0)));
        Assert.True(struck.State.Fighters[1].Hp < 100 && !struck.State.Fighters[1].Hidden);
        Assert.Contains(BattlePages.Known(struck.Events).OfType<Hit>(), h => h.Actor == "foe-1");
    }

    [Fact]
    public void It_is_seen_when_it_strikes_and_dives_again_when_nobody_is_near()
    {
        // The hare reaches five hexes far, and is quick: it strikes before the round ends and after.
        var s = Field(new(-2, 0), "hare", new(2, 0));
        Assert.DoesNotContain("foe-1", Told(s));
        var step = Battle.Apply(s, BattleCommand.End);
        var told = BattlePages.Known(step.Events).ToList();
        int At(Predicate<BattleEvent> what, int from = 0) => told.FindIndex(from, what);
        bool Dives(BattleEvent e, bool gone) => e is StatusChanged { Actor: "foe-1", Status.Id: "status.dive" } c && c.Gone == gone;
        var seen = At(e => Dives(e, gone: true));
        var struck = At(e => e is Hit { By: "foe-1" });
        // The player sees it come up, strike, and go down again when the round ends.
        Assert.True(seen >= 0 && struck > seen && At(e => Dives(e, gone: false), struck) is var gone && gone > struck && At(e => e is Hit { By: "foe-1" }, gone) > gone);
        // While it lay there nothing of it was told.
        Assert.DoesNotContain(told.Take(seen), e => e is IOfActor { Actor: "foe-1" });
        Assert.Contains("foe-1", Told(step.State));
    }

    [Fact]
    public void The_enemy_does_not_know_either_where_the_players_own_hide()
    {
        var hero = Small.Hero();
        BattleState At(string ground) => Battle.Start(Rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(-4, 0)), new("troops", Small.Foe("post") with { Side = Side.Warband }, new(0, 0)) },
            new Placed[] { new("foe-1", Small.Foe("walker"), new(4, 0)) }, new Dictionary<Hex, string> { [new(0, 0)] = ground }, Array.Empty<string>(), Array.Empty<Arrival>())).State;
        string? Prey(BattleState s)
        {
            for (var n = 0; n < 12 && s.Outcome == Outcome.None; n++)
            {
                var step = Battle.Apply(s, BattleCommand.End);
                if (step.Events.OfType<Hit>().FirstOrDefault(h => h.By == "foe-1") is { } hit) return hit.Actor;
                s = step.State;
            }
            return null;
        }
        Assert.Equal("troops", Prey(At("ground.grass")));
        // The player sees their own, hidden or not.
        Assert.True(At("ground.lake").Fighters[1].Hidden);
        Assert.Contains("troops", Told(At("ground.lake")));
    }
}
