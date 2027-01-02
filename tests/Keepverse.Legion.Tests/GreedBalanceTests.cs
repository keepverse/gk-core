using System.Collections.Concurrent;
using System.Globalization;
using Keepverse.Band;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Legion.Tests;

/// <summary>Leading too many never pays. The same hero meets the same enemy with as many as can be led, and with two to sixteen
/// times as many, led by hand or left to fight by themselves. KEEPVERSE_BATTLES sets how many fights each of them has.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class GreedBalanceTests
{
    readonly ITestOutputHelper _out;
    public GreedBalanceTests(ITestOutputHelper output) => _out = output;

    static readonly string[] Kinds = { "species.spearman", "species.bowman", "species.swordsman" };
    static readonly LegionPart Part = new();
    static readonly RpgRules Rules = new(RpgContent.Load(Pack.Folder, Part, new BandPart()));

    static RunState With(GrownHero hero, ulong seed, int each) => Kinds.Aggregate(hero.Run(seed) with { Stacks = Array.Empty<Stack>() }, (run, kind) => run.WithStack(kind, each, xp: run.Hero.Xp));

    static int MostLed(GrownHero hero)
    {
        var each = 1;
        while (Part.Led(Rules, With(hero, 1, each + 1), null).Stacks.Values.All(s => s.Short == 0)) each++;
        return each;
    }

    [Theory]
    [InlineData("Ram", 8, false)]
    [InlineData("Captain", 8, false)]
    [InlineData("Ram", 8, true)]
    [InlineData("Captain", 8, true)]
    public void Two_to_sixteen_times_as_many_win_no_more_and_lose_far_more(string path, int level, bool auto)
    {
        var fights = int.TryParse(Environment.GetEnvironmentVariable("KEEPVERSE_BATTLES"), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 16;
        var hero = GrownHero.Of(path, level);
        var most = MostLed(hero);
        var results = new ConcurrentBag<(int Times, bool Won, decimal Lost)>();
        Parallel.ForEach(from seed in Enumerable.Range(1, fights) from times in new[] { 1, 2, 4, 8, 16 } select (seed, times), x =>
        {
            // The contract is the one written for those who can be led.
            var spoils = With(hero, (ulong)x.seed * 7919, most) with { Spoils = new Spoils(new[] { hero.Gear[0] with { Id = "spare" } }) };
            var fight = new Run(Rules).TakeDrop(spoils, "spare").Run.Offers.First(o => o.Kind == "Bold").Fight;
            var s = Battle.Start(Rules, With(hero, (ulong)x.seed * 7919, most * x.times).Meet(Rules, fight)).State;
            while (s.Outcome == Outcome.None) s = Battle.Apply(s, auto ? BattleCommand.Auto : Greedy.Choose(s)).State;
            var left = s.Fighters.Where(f => f.Build.Id is not null and not RunState.HeroId).Sum(f => f.Fell ? 0m : f.Bodies);
            results.Add((x.times, s.Outcome == Outcome.Won, x.times - left / (most * Kinds.Length)));
        });
        var by = results.GroupBy(r => r.Times).OrderBy(g => g.Key).ToDictionary(g => g.Key, g => (Won: 100m * g.Count(r => r.Won) / g.Count(), Lost: g.Average(r => r.Lost)));
        foreach (var (times, r) in by) _out.WriteLine(FormattableString.Invariant($"{path} level {level}{(auto ? " by themselves" : "")}, {most * Kinds.Length} can be led, x{times}: won {r.Won:0}%, lost {r.Lost:0.00} full legions"));
        var noise = 100 / (decimal)Math.Sqrt(fights);
        foreach (var (times, r) in by.Where(x => x.Key > 1))
        {
            Assert.True(r.Won <= by[1].Won + noise, $"x{times} won {r.Won:0}%, those who can be led {by[1].Won:0}%");
            Assert.True(r.Lost >= by[1].Lost, $"x{times} lost {r.Lost:0.00} legions, those who can be led {by[1].Lost:0.00}");
        }
    }
}
