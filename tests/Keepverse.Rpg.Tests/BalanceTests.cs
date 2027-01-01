using System.Collections.Concurrent;
using System.Globalization;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>Greedy battles on the real content. KEEPVERSE_BATTLES sets how many each cell plays and KEEPVERSE_SEED which.
/// From 150 on, young heroes play too and the targets count exactly; fewer leave room for the noise of a small sample.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class BalanceTests
{
    readonly ITestOutputHelper _out;
    public BalanceTests(ITestOutputHelper output) => _out = output;

    static readonly string[] Presets = { "Ram", "Kiln", "Captain" };
    static readonly string[] Singles = { "Might", "Finesse", "Wits", "Vigour", "Command" };

    sealed record Result(bool Won, int Rounds, decimal HeroShare, int Commands);

    [Fact]
    public void Even_contracts_are_won_and_bold_ones_are_a_gamble()
    {
        var (battles, first) = (Setting("KEEPVERSE_BATTLES", 20), Setting("KEEPVERSE_SEED", 1));
        var full = battles >= 150;
        var noise = full ? 0 : 100m / (decimal)Math.Sqrt(battles);
        var cells = (from path in Presets.Concat(Singles) from level in full ? new[] { 1, 3, 5, 10 } : new[] { 5, 10 } from offer in new[] { "Even", "Bold" }
            where level >= 5 || Presets.Contains(path) select (path, level, offer)).ToArray();
        var results = new ConcurrentDictionary<(string, int, string), ConcurrentBag<Result>>();
        Parallel.ForEach(from cell in cells from seed in Enumerable.Range(first, battles) select (cell, seed), x =>
            results.GetOrAdd(x.cell, _ => new()).Add(Play(GrownHero.Of(x.cell.path, x.cell.level), x.cell.offer, (ulong)x.seed * 7919)));

        var misses = new List<string>();
        foreach (var cell in cells)
        {
            var all = results[cell];
            decimal won = Math.Round(100m * all.Count(r => r.Won) / all.Count), share = 100 * all.Average(r => r.HeroShare);
            _out.WriteLine(FormattableString.Invariant($"{cell.path,-8} L{cell.level,-2} {cell.offer} {won,4:0}%  {all.Average(r => r.Rounds):0.0} rounds  hero {share:0}%  {all.Average(r => r.Commands):0} commands"));
            // Young heroes only must not be hopeless. A hero of one attribute is a valid wish: Even contracts must be worth
            // taking, and Bold ones may stay hard.
            var (least, most) = (cell.level < 5, Singles.Contains(cell.path), cell.offer) switch
            {
                (true, _, _) => (40, 100),
                (_, true, "Even") => (75, 100),
                (_, true, _) => (0, 100),
                (_, _, "Even") => (85, 99),
                _ => (45, 75),
            };
            if (won < least - noise || won > most + noise) misses.Add($"{cell} won {won:0}%");
            if (share < 30 && Presets.Contains(cell.path)) misses.Add($"{cell} hero share {share:0}%");
        }
        Assert.True(misses.Count == 0, string.Join("\n", misses));
    }

    static int Setting(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : otherwise;

    static Result Play(GrownHero hero, string offer, ulong seed)
    {
        var run = hero.Run(seed);
        var start = Battle.Start(Pack.Rules, run.Offers.Single(o => o.Kind == offer).Setup(Pack.Content, run.Hero(Pack.Content)));
        var (state, commands, mine, all) = (start.State, 0, 0m, 0m);
        for (; state.Outcome == Outcome.None; commands++)
        {
            var step = Battle.Apply(state, Greedy.Choose(state));
            foreach (var e in step.Events)
            {
                var (amount, own) = e switch
                {
                    Hit h when Foe(h.Actor) => (h.Amount, h.By != "troops" || h.Source is "skill.rally" or "node.one-will"),
                    Impact i when Foe(i.Actor) => (i.Amount, true),
                    Tick t when Foe(t.Actor) => (t.Amount, true),
                    _ => (0, false),
                };
                all += amount;
                if (own) mine += amount;
            }
            state = step.State;
        }
        return new(state.Outcome == Outcome.Won, state.Round, all == 0 ? 1 : mine / all, commands);
    }

    static bool Foe(string actor) => actor.StartsWith("foe", StringComparison.Ordinal);
}
