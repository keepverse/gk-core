using System.Collections.Concurrent;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What the plans of the other side say about who is hurt, held against what then happens, on the real pack.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class HarmTests
{
    /// <summary>Everyone who lost health or Ward in these events, by how much, and whether they fell.</summary>
    public static IReadOnlyList<Harm> Done(IReadOnlyList<BattleEvent> events) => events
        .Select(e => e switch { Hit h => (h.Actor, h.Amount), Impact i => (i.Actor, i.Amount), Tick t => (t.Actor, t.Amount), _ => (Actor: "", Amount: 0) })
        .Where(x => x.Amount > 0).GroupBy(x => x.Actor).OrderBy(g => g.Key, StringComparer.Ordinal)
        .Select(g => new Harm(g.Key, g.Sum(x => x.Amount), events.Any(e => e is ActorFell f && f.Actor == g.Key))).ToArray();

    [Fact]
    public void What_a_sure_plan_leaves_out_never_happens()
    {
        var wrong = new ConcurrentBag<string>();
        var (told, fallen) = (0, 0);
        Parallel.ForEach(from path in new[] { "Ram", "Kiln", "Captain" } from level in new[] { 2, 6, 10 } from seed in Enumerable.Range(1, 2) select (path, level, seed), x =>
        {
            var random = new Random(x.seed);
            var run = GrownHero.Of(x.path, x.level).Run((ulong)x.seed * 15485863);
            foreach (var offer in run.Offers)
            {
                var s = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, offer.Fight)).State;
                while (s.Outcome == Outcome.None)
                {
                    var end = Battle.Apply(s, BattleCommand.End);
                    var turns = new Dictionary<string, int>();
                    foreach (var i in Forecast.Intents(s).Where(i => i.Sure))
                    {
                        // Who is quick has more than one before the player can answer.
                        var nth = turns[i.Actor] = turns.GetValueOrDefault(i.Actor) + 1;
                        var own = end.Events.SkipWhile(e => e is not Turn t || t.Actor != i.Actor || --nth > 0).Skip(1).TakeWhile(e => e is not (Turn or RoundEnd)).ToArray();
                        var (said, done) = (i.Harms.OrderBy(h => h.Actor, StringComparer.Ordinal).ToArray(), Done(own));
                        if (!said.SequenceEqual(done)) wrong.Add($"{x.path} {x.level} {offer.Kind} seed {x.seed} round {s.Round}, {i.Actor} {i.Skill} {i.Quick?.Skill}: said {string.Join(", ", said.Select(h => h.ToString()))}; did {string.Join(", ", done.Select(h => h.ToString()))}");
                        Interlocked.Add(ref told, done.Count);
                        Interlocked.Add(ref fallen, done.Count(h => h.Falls));
                    }
                    var legal = Battle.Legal(s);
                    s = Battle.Apply(s, x.seed % 2 == 0 ? legal[random.Next(legal.Count)] : Greedy.Choose(s)).State;
                }
            }
        });
        Assert.True(told > 1000 && fallen > 50, $"only {told} hurt, {fallen} fell");
        Assert.True(wrong.IsEmpty, $"{wrong.Count} plans\n" + string.Join("\n", wrong.OrderBy(w => w).Take(12)));
    }
}
