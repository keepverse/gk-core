using System.Text.Json;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>What bodies have left goes with them, whatever is done with the stacks they stand in.</summary>
public class PoolTests
{
    static readonly LegionPart Part = new();
    static readonly Game G = new(RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Part), () => 1, t => new LegionGamePart(Part, t), t => new Recruits(t));

    /// <summary>Calls bodies in, as an altar or a land does.</summary>
    sealed class Recruits : IGamePart
    {
        readonly GameTable _table;
        public Recruits(GameTable table) => _table = table;
        public string Id => "recruits";
        public IEnumerable<Command> Commands => new[] { new Command("recruits.call", (run, give) => _table.Welcome(run, "foe.post", give.GetProperty("bodies").GetInt32())) };
    }

    static RunState Put(RunState run) => G.Load(G.Save(run));
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, JsonSerializer.SerializeToElement(give, Game.Json));
        Assert.Null(reply.Refusal);
        return Put(reply.Run!);
    }

    static RunState Start(int bodies) => Put(new RunState
    {
        Seed = 5, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 }, Worn = Array.Empty<Item>() } },
    }.WithStack("foe.post", bodies));

    static int Left(RunState run, string who) => PoolState.Of(run, who)!.By["breath"].Left;
    static RunState To(RunState run, string who, int left) => PoolState.Of(run).With(who, PoolState.Of(run, who)!.Moved("breath", left - Left(run, who))).In(run);
    static long All(RunState run) => run.Stacks.Sum(s => (long)s.Bodies * Left(run, s.Id));

    [Fact]
    public void A_split_keeps_it_for_both_a_join_weighs_it_by_bodies_and_who_comes_is_full()
    {
        var run = Do(To(Start(10), "stack-1", 31), "legion.split", new { stack = "stack-1", bodies = 3 });
        Assert.Equal((31, 31), (Left(run, "stack-1"), Left(run, "stack-2")));
        // 7 of 60 and 3 of 31 are 513 for 10.
        run = Do(To(run, "stack-1", 60), "legion.join", new { stack = "stack-2", into = "stack-1" });
        Assert.Equal(51, Left(run, "stack-1"));
        Assert.Equal(new[] { "hero", "stack-1" }, PoolState.Of(run).Who.Keys);
        // 10 of 51 and 5 of 100 are 1010 for 15.
        run = Do(run, "recruits.call", new { bodies = 5 });
        Assert.Equal((15, 67), (run.Stacks.Single().Bodies, Left(run, "stack-1")));
        // Sent away they keep it, and back among their own they are weighed again.
        run = Do(run, "legion.send", new { stack = "stack-1", bodies = 5, legion = "new" });
        var away = run.Stacks.Single(s => s.Legion is not null);
        Assert.Equal((67, 67), (Left(run, "stack-1"), Left(run, away.Id)));
        run = Do(To(run, away.Id, 10), "legion.send", new { stack = away.Id, bodies = 5, legion = (string?)null });
        Assert.Equal(48, Left(run, "stack-1"));
    }

    [Fact]
    public void However_often_they_part_and_meet_nobody_gains_by_it()
    {
        for (var seed = 1ul; seed <= 40; seed++)
        {
            var (draw, run) = (RandomStream.Of(seed, "pools"), To(Start(23), "stack-1", 77));
            for (var n = 0; n < 25; n++)
            {
                var before = All(run);
                var stack = draw.Pick(run.Stacks);
                if (run.Stacks.Count < 5 && stack.Bodies > 1) run = Do(run, "legion.split", new { stack = stack.Id, bodies = draw.Between((1, stack.Bodies - 1)) });
                else if (run.Stacks.Count > 1) run = Do(run, "legion.join", new { stack = stack.Id, into = draw.Pick(run.Stacks.Where(s => s != stack).ToArray()).Id });
                Assert.InRange(All(run), before - 23, before);
                if (draw.Chance(50)) run = To(run, run.Stacks[0].Id, draw.Between((0, Left(run, run.Stacks[0].Id))));
            }
        }
    }
}
