using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Who has fallen is not always gone: somebody with a name may be helped up, once.</summary>
public sealed class FallenTests
{
    const string Mend = "\"shape\": \"friend\", \"range\": 3, \"cooldown\": 1, \"heal\": 30, \"cleanses\": true";
    static readonly RpgRules Rules = Small.With(Array.Empty<IActorPart>(), ("skills", Mend, "\"shape\": \"fallen\", \"range\": 3, \"cooldown\": 0, \"raises\": 25"));
    static readonly BattleCommand Help = BattleCommand.Use("skill.mend", new(0, 1));

    /// <summary>The friend has one blow left to live, and the enemy beside them deals it.</summary>
    static BattleState Fallen(bool named = true)
    {
        var c = Rules.Content;
        var hero = Build.Of(c, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
        var friend = named ? hero with { Id = "ada", Name = "Ada" } : Build.Stack(c, "foe.post", 1, 1, Side.Warband, hero);
        var s = Battle.Start(Rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(-1, 1)), new("ada", friend, new(0, 1)) }, new Placed[] { new("foe-1", Build.Stack(c, "foe.post", 1, 9, Side.Enemy), new(1, 1)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        for (var n = 0; n < 12 && s.Fighters[1].Alive; n++) s = Battle.Apply(s, BattleCommand.End).State;
        while (s.Current!.Name != "hero") s = Battle.Apply(s, BattleCommand.End).State;
        return s;
    }

    [Fact]
    public void Somebody_with_a_name_gets_up_once_with_part_of_their_health()
    {
        var s = Fallen();
        Assert.True(s.Fighters[1].Fell);
        var step = Battle.Apply(s, Help);
        Assert.Null(step.Refusal);
        Assert.Equal((25, true), (step.State.Fighters[1].Hp, step.State.Fighters[1].Alive));
        Assert.Contains(step.Events, e => e is StoodUp { Actor: "ada", Hp: 25 });
        // They have a turn of their own again, or fall again; either way nobody helps them up twice.
        s = step.State;
        for (var n = 0; n < 12 && s.Outcome == Outcome.None && s.Fighters[1].Alive; n++) s = Battle.Apply(s, BattleCommand.End).State;
        while (s.Outcome == Outcome.None && s.Current!.Name != "hero") s = Battle.Apply(s, BattleCommand.End).State;
        Assert.True(s.Fighters[1].Fell);
        Assert.NotNull(Battle.Refuse(s, Help));
    }

    [Fact]
    public void A_nameless_body_stays_where_it_fell() => Assert.Contains("with a name", Battle.Refuse(Fallen(named: false), Help));
}
