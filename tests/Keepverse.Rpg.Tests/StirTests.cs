using Keepverse.Kernel;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Enemies of the real pack, against a player who thinks and one who does not.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class StirTests
{
    [Fact]
    public void An_enemy_that_can_reach_someone_by_its_next_turn_does_not_stand_still()
    {
        var still = new System.Collections.Concurrent.ConcurrentBag<string>();
        var turns = 0;
        Parallel.ForEach(from path in new[] { "Ram", "Kiln", "Captain" } from level in new[] { 2, 5, 8, 10 } from seed in Enumerable.Range(1, 12) select (path, level, seed), x =>
        {
            var (hero, random) = (GrownHero.Of(x.path, x.level), new Random(x.seed));
            var run = hero.Run((ulong)x.seed * 104729);
            foreach (var offer in run.Offers)
            {
                var s = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, offer.Fight)).State;
                while (s.Outcome == Outcome.None)
                {
                    var legal = Battle.Legal(s);
                    var step = Battle.Apply(s, x.seed % 3 == 0 ? legal[random.Next(legal.Count)] : Greedy.Choose(s));
                    foreach (var (idle, why) in Turns(s, step))
                    {
                        Interlocked.Increment(ref turns);
                        if (idle) still.Add($"{x.path} {x.level} {offer.Kind} seed {x.seed}: {why}");
                    }
                    s = step.State;
                }
            }
        });
        Assert.True(turns > 1000, $"only {turns} turns");
        // One that would die on its way may stay, and this check does not know every way to die.
        Assert.True(still.Count * 1000 <= turns, $"{still.Count} of {turns} turns\n" + string.Join("\n", still.OrderBy(l => l).Take(20)));
    }

    /// <summary>The turns of enemies who could reach someone, and whether they let that pass.</summary>
    static IEnumerable<(bool Idle, string Who)> Turns(BattleState before, BattleStep step)
    {
        if (before.Waiting) yield break;
        var (field, events) = (before.Field, step.Events);
        var at = before.Living.ToDictionary(f => f.Name, f => f.Hex);
        for (var i = 0; i < events.Count; i++)
        {
            if (events[i] is Turn turn && before.Living.FirstOrDefault(f => f.Name == turn.Actor && f.Side == Side.Enemy) is { } f && at.ContainsKey(f.Name) && !Frozen(before, f))
            {
                var own = events.Skip(i + 1).TakeWhile(e => e is not (Turn or RoundStart)).ToArray();
                // Much may have befallen it between the player's order and its turn.
                var now = step.State.Fighters[f.Id];
                if (now.Alive && !own.Any(e => e is ActorFell or Ended) && Reaches(before, f, now, at))
                    yield return (!own.Any(e => e is Moved m && m.Actor == f.Name || e is Acted a && a.Actor == f.Name && before.Content.Skills[a.Skill].Slot == Slot.Main || e is Prepared p && p.Actor == f.Name || e is Left l && l.Actor == f.Name),
                        $"round {before.Round}, {f.Name} {f.Build.Species} at {at[f.Name]}, {f.Hp}/{f.MaxHp}");
            }
            switch (events[i])
            {
                case Moved m when at.ContainsKey(m.Actor): at[m.Actor] = m.Path[^1]; break;
                case ActorFell a: at.Remove(a.Actor); break;
                case Left l: at.Remove(l.Actor); break;
            }
        }
    }

    static bool Frozen(BattleState s, Fighter f) => f.Statuses.Any(x => s.Content.Statuses[x.Id].FreezeAt is > 0 and var n && x.Stacks >= n);

    /// <summary>It can Strike someone now, or after one turn's walk, if nobody else moves and it does not bleed to death on the way.</summary>
    static bool Reaches(BattleState s, Fighter f, Fighter now, IReadOnlyDictionary<string, Hex> at)
    {
        var (field, strike, flies) = (s.Field, f.Stats.Ability(f.Stats.Strike!), f.Flies);
        var taken = at.Where(o => o.Key != f.Name).Select(o => field.IndexOf(o.Value)).ToHashSet();
        var targets = s.Living.Where(o => o.Side == Side.Warband && at.ContainsKey(o.Name)).Select(o => field.IndexOf(at[o.Name])).ToArray();
        bool Open(int h) => !taken.Contains(h) && !s.GroundAt(h).BlocksMove;
        IEnumerable<int> Walk(int from) => Ways.From(field, from, f.Stats.Move, h => flies ? 1 : Open(h) ? f.Stats.CostOf(s.GroundAt(h)) : null) is var w
            ? Enumerable.Range(0, field.Count).Where(h => h == from || Open(h) && w.Reaches(h)) : null!;
        bool Strikes(int from) => targets.Any(t => field.Distance(from, t) <= strike.Range && (!strike.Ranged || field.Clear(from, t, h => s.GroundAt(h).BlocksSight)));
        var (start, wound) = (field.IndexOf(at[f.Name]), new[] { f, now }.Max(o => o.Statuses.Sum(x => s.Content.Statuses[x.Id].HexTick > 0 ? x.Amount : 0)));
        var here = Walk(start).ToArray();
        return here.Concat(here.SelectMany(Walk)).Distinct().Any(h => Strikes(h) && wound * field.Distance(start, h) < Math.Min(f.Hp, now.Hp));
    }
}
