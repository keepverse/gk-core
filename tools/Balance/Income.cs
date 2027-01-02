using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;

namespace Keepverse.Balance;

/// <summary>What a won contract pays, by the game's own commands. Turned round, it says what a thing is worth: as many won
/// fights as it takes to come by it. That one number stands behind every resource.</summary>
sealed class Income(Arena arena)
{
    /// <param name="Gained">Of each resource, in one win on the average.</param>
    /// <param name="Shown">How often a win offers it, by the id of a base, an affix or a fabled item, and by rarity.</param>
    public sealed record Of(int Level, int Wins, IReadOnlyDictionary<string, double> Gained, IReadOnlyDictionary<string, double> Shown);

    /// <summary>Enemies so weak that even a bad build wins: what they leave behind does not depend on how strong they were.</summary>
    const double Easy = 0.2;

    public IReadOnlyList<Of> Play(TimeSpan time, int cores, IReadOnlyList<int> levels)
    {
        var (clock, next, wins) = (Stopwatch.StartNew(), 0, new ConcurrentBag<(int Level, Dictionary<string, double> Gained, HashSet<string> Shown)>());
        var game = arena.Game(Easy);
        Parallel.For(0, cores, new ParallelOptions { MaxDegreeOfParallelism = cores }, _ =>
        {
            while (clock.Elapsed < time)
            {
                var seed = Interlocked.Increment(ref next);
                var (dice, level) = (new Random(seed * 15485863), levels[seed % levels.Count]);
                var run = Draft.Random(game.Rules, level, dice).Run(game.Rules, (ulong)seed * 32452843);
                var before = Held(run);
                run = game.Send(run, "contract.take", JsonSerializer.SerializeToElement(new { contract = run.Offers.Single(o => o.Kind == "Even").Id })).Run!;
                while (run.Live!.Outcome == Outcome.None) run = new Run(game.Rules).Act(run, Greedy.Choose(run.Live)).Run;
                if (run.Live.Outcome != Outcome.Won) continue;
                run = game.Send(run, "battle.leave", default).Run!;
                var after = Held(run);
                var shown = (run.Spoils?.Items ?? Array.Empty<Item>()).SelectMany(i => i.Affixes.Append(i.Fabled ?? i.Base).Append($"({i.Rarity.ToString().ToLowerInvariant()} item)")).ToHashSet();
                wins.Add((level, after.ToDictionary(x => x.Key, x => x.Value - before.GetValueOrDefault(x.Key)), shown));
            }
        });
        return wins.GroupBy(w => w.Level).OrderBy(g => g.Key).Select(g =>
        {
            double Mean(Func<(int, Dictionary<string, double> Gained, HashSet<string> Shown), double> of) => g.Average(of);
            return new Of(g.Key, g.Count(), g.SelectMany(w => w.Gained.Keys).Distinct().ToDictionary(k => k, k => Mean(w => w.Gained.GetValueOrDefault(k))),
                g.SelectMany(w => w.Shown).Distinct().ToDictionary(k => k, k => Mean(w => w.Shown.Contains(k) ? 1 : 0)));
        }).ToArray();
    }

    /// <summary>Everything that can be spent, by name. A new kind of resource shows up here once the run holds it.</summary>
    static Dictionary<string, double> Held(RunState run)
    {
        var held = run.Goods.ToDictionary(g => g.Key, g => (double)g.Value);
        held["experience"] = run.Hero.Xp;
        held["souls"] = Purse.Of(run);
        return held;
    }
}
