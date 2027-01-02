using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A fight teaches one amount, whoever shares it.</summary>
public sealed class LearningTests
{
    static readonly RpgContent C = Small.Rules.Content;
    static readonly Fight Fight = new("test", "", 1, 4, new[] { new Foe("foe.walker", 1, false, null, new(0, 0)) }, null, Array.Empty<string>(), Array.Empty<GroundAt>(), C.Openings.All[0].Id);

    static RunState Band(int bodies, int heroXp = 0) => new()
    {
        Seed = 5, Stacks = new[] { new Stack("stack-1", "foe.post", bodies) },
        People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Xp = heroXp, Scores = new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 } } },
    };

    /// <summary>The run after a fight in which the walker fell, and who did what in it.</summary>
    static IReadOnlyList<Lesson> After(RunState run, decimal hero, decimal stack, bool fell = true)
    {
        var field = Battle.Start(Small.Rules, run.Meet(Small.Rules, Fight)).State;
        var story = new FightStory(Fight, Outcome.Won, 1, 100, 0, 0, fell ? new[] { new Fallen("foe-1", "foe.walker", Side.Enemy, Array.Empty<string>()) } : Array.Empty<Fallen>(), Array.Empty<Remains>())
        { Deeds = new Dictionary<string, decimal> { ["hero"] = hero, ["troops"] = stack } };
        return Learning.Shared(C, run, field, story).Lessons;
    }

    static int All(IEnumerable<Lesson> lessons) => lessons.Sum(l => l.Xp * l.Bodies);

    [Fact]
    public void More_who_were_there_learn_no_more_together()
    {
        var all = Learning.Of(C, Fight);
        foreach (var bodies in new[] { 1, 3, 10 }) Assert.InRange(All(After(Band(bodies), 1, 1)), all - bodies, all + bodies);
        Assert.Equal(0, All(After(Band(3), 1, 1, fell: false)));
    }

    [Fact]
    public void Who_did_more_learns_more_and_who_stood_by_learns_a_little()
    {
        int Hero(decimal did) => After(Band(1), did, 10).First(l => l.Who == RunState.HeroId).Xp;
        Assert.True(Hero(0) > 0 && Hero(10) > Hero(0) && Hero(30) > Hero(10));
    }

    [Fact]
    public void Who_is_far_above_them_learns_nothing()
    {
        Assert.Equal(0, After(Band(1, heroXp: Levels.At(C, 4)), 1, 1).First(l => l.Who == RunState.HeroId).Xp);
        Assert.True(After(Band(1, heroXp: Levels.At(C, 4)), 1, 1).First(l => l.Who == "stack-1").Xp > 0);
    }

    [Fact]
    public void A_pupil_gets_what_the_others_give_up_and_less_than_they_gave()
    {
        var (each, taught) = (After(Band(3), 1, 1), After(Band(3) with { Pupil = RunState.HeroId }, 1, 1));
        Assert.Equal(0, taught.First(l => l.Who == "stack-1").Xp);
        Assert.True(taught.First(l => l.Who == RunState.HeroId).Xp > each.First(l => l.Who == RunState.HeroId).Xp);
        Assert.True(All(taught) < All(each));
    }
}
