using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Which learned skills come along into a fight, and what it costs to begin anew.</summary>
[Trait("Category", "ContentVerdict")]
public class SkillsetTests
{
    static readonly RpgContent C = Pack.Content;
    static readonly Run Rules = new(Pack.Rules);
    static RunState Camp(int score) => new()
    {
        Seed = 3, Offers = Array.Empty<Offer>(),
        People = new[] { new Person(RunState.HeroId, "H", "species.korrin") { Scores = C.Attributes.All.ToDictionary(a => a.Id, _ => score), Xp = Levels.At(C, 10) } },
    };
    static IReadOnlyList<string> Fights(RunState run) => Pack.Rules.Stats(run.HeroBuild(Pack.Rules)).Actor.Actions;

    [Fact]
    public void Five_learned_skills_come_along_and_what_one_is_born_with_takes_no_place()
    {
        var (run, born) = (Camp(8), C.Species["species.korrin"].Skills);
        // What everybody can do takes no place either.
        var free = born.Concat(C.Tuning.Learn.Where(id => C.Skills[id].Need.Scores.Count == 0)).Concat(C.Everybody).Distinct().ToArray();
        var earned = Skillset.Earned(C, "species.korrin", run.Hero.Scores);
        Assert.True(earned.Count > C.Tuning.SkillPlaces);
        // Whoever never chose takes what asked most.
        Assert.Equal(free.Length + 5, Fights(run).Count);
        Assert.Contains("skill.slipstep", Fights(run));

        var chosen = earned.Take(2).ToArray();
        run = Rules.Carry(run, chosen).Run;
        Assert.Equal(free.Concat(chosen).Order(), Fights(run).Order());
        Assert.Contains("places for 5", Rules.Carry(run, earned.Take(6).ToArray()).Refusal);
        Assert.Contains("was born with", Rules.Carry(run, born.Take(1).ToArray()).Refusal);
        Assert.Contains("has not learned", Rules.Carry(Camp(1), chosen).Refusal);
        // What a lost score no longer earns stays home, and comes back with it.
        Assert.Equal(free.Order(), Fights(run.With(RunState.HeroId, p => p with { Scores = C.Attributes.All.ToDictionary(a => a.Id, _ => 1) })).Order());
        var page = (HeroView)new Game(C, () => 1).Read(run, "hero").Value!;
        Assert.Equal((5, 2), (page.SkillPlaces, page.Skills.Count(s => s.Carried && s.Places)));
        Assert.All(page.Skills.Where(s => earned.Contains(s.Id)), s => Assert.True(s.Open));
    }

    [Fact]
    public void Beginning_anew_is_free_once_and_dearer_each_time()
    {
        var run = Purse.Gains(Camp(4), 120);
        RunState Spent(RunState r) => r.With(RunState.HeroId, p => p with { Scores = Camp(4).Hero.Scores });
        run = Rules.ResetAttributes(run).Run;
        Assert.Equal((120, 1), (Purse.Of(run), run.Hero.Scores.Values.Max()));
        Assert.Contains("No point is spent", Rules.ResetAttributes(run).Refusal);
        run = Rules.ResetAttributes(Spent(run)).Run;
        Assert.Equal((70, 100), (Purse.Of(run), Run.PriceOfAgain(C, run.Hero)));
        Assert.Contains("100 souls", Rules.ResetAttributes(Spent(run)).Refusal);
    }
}
