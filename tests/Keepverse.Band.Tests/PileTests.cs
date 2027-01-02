using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>Packs on the ground in a fight: who puts them there, who comes for them, and what is left of them for whom.</summary>
public sealed class PileTests
{
    /// <summary>Walkers here would rather have a pack than anything else.</summary>
    static readonly Camp Camp = new((file, json) => { if (file == "species") (Camp.Of(json, "foe.walker")["mind"]!["packs"], Camp.Of(json, "foe.walker")["hp"]) = (1000, 30); });

    static Build Of(string species, Side side, string level = "burden.heavy", params (string, int)[] pack) =>
        Build.Stack(Camp.Content, species, 1, 1, side) with { Known = pack.Length == 0 ? Kept.Nothing : Kept.Nothing.With("band", new Burden(level, 100, Packs.Of(pack))) };

    static BattleState Field(Build hero, Hex at, Build foe, Hex there) => Battle.Start(Camp.Rules, new BattleSetup(4, new Placed[] { new("hero", hero, at) }, new Placed[] { new("foe-1", foe, there) },
        new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;

    [Fact]
    public void A_pack_put_down_takes_the_turn_and_weighs_no_more()
    {
        var s = Field(Of("kin.plain", Side.Warband, pack: ("good.lead", 2)), new(-4, 0), Of("foe.post", Side.Enemy), new(4, 0));
        Assert.Equal((true, 2), (s.Current!.Carries, s.Current.Stats.Speed));
        s = Battle.Apply(s, BattleCommand.Move(new(-3, 0))).State;
        var step = Battle.Apply(s, BattleCommand.Down);
        Assert.Equal(new Hex(-3, 0), step.Events.OfType<PutDown>().Single().At);
        var hero = step.State.Fighters[0];
        Assert.Equal((false, true, 10, 2), (hero.Carries, hero.Down, hero.Stats.Speed, step.State.Round));
        Assert.Equal("Its pack is down already.", Battle.Refuse(step.State, BattleCommand.Down));
        // Whoever has struck has no turn left to give.
        s = Field(Of("kin.plain", Side.Warband, pack: ("good.lead", 2)), default, Of("foe.post", Side.Enemy), new(1, 0));
        while (s.Current!.Side != Side.Warband) s = Battle.Apply(s, BattleCommand.End).State;
        Assert.Equal("It takes the whole turn, and it has already acted.", Battle.Refuse(Battle.Apply(s, BattleCommand.Use("skill.hit", new(1, 0))).State, BattleCommand.Down));
        Assert.Equal("It bears nothing.", Battle.Refuse(Field(Of("kin.plain", Side.Warband), default, Of("foe.post", Side.Enemy), new(3, 0)), BattleCommand.Down));
    }

    [Fact]
    public void An_enemy_goes_for_it_as_it_said_and_spoils_half_each_time()
    {
        var s = Field(Of("kin.plain", Side.Warband, pack: new[] { ("good.lead", 1), ("good.bead", 5) }), new(-1, 0), Of("foe.walker", Side.Enemy), new(4, 0));
        // It lies between them, and the walker stands on it at the end of its turn.
        s = Battle.Apply(s, BattleCommand.Down).State;
        s = Battle.Apply(s, BattleCommand.Move(new(-4, 0))).State;
        var plan = BattlePages.View(s, Scene).Intents.Single();
        Assert.Equal(new SpoilView("hero", new(-1, 0), 50), plan.Spoils.Single());
        var end = Battle.Apply(s, BattleCommand.End);
        Assert.Equal(("foe-1", 50), end.Events.OfType<Spoiled>().Single() is var e ? (e.Actor, e.Left) : default);
        var pile = BattlePages.View(end.State, Scene).Piles.Single();
        // Of one lead nothing is left, and of five beads two.
        Assert.Equal((new Hex(-1, 0), 50, "bead 2"), (pile.At, pile.Left, string.Join(",", pile.Holds.Select(h => $"{h.Name} {h.Value}"))));
    }

    static readonly Fight Scene = new("test", "", 1, 4, Array.Empty<Foe>(), null, Array.Empty<string>(), Array.Empty<GroundAt>(), "");

    [Fact]
    public void Who_falls_leaves_a_pack_and_ones_own_people_harm_nothing()
    {
        var s = Field(Of("kin.plain", Side.Warband), default, Of("foe.walker", Side.Enemy, "burden.light", ("good.pole", 3)) with { Bodies = 1 }, new(1, 0));
        var events = new List<BattleEvent>();
        while (s.Outcome == Outcome.None)
        {
            var step = Battle.Apply(s, Battle.Refuse(s, BattleCommand.Use("skill.hit", s.Fighters[1].Hex)) is null ? BattleCommand.Use("skill.hit", s.Fighters[1].Hex) : BattleCommand.End);
            events.AddRange(step.Events);
            s = step.State;
        }
        Assert.Equal(s.Fighters[1].Hex, events.OfType<LeftBehind>().Single().At);
        Assert.Empty(events.OfType<Spoiled>());
        Assert.Equal((1, 0), (s.Piles.Single().Owner, s.Piles.Single().Times));
    }

    /// <summary>In the game: chosen before the first order, kept in the save, and settled afterwards.</summary>
    [Fact]
    public void Packs_are_put_down_before_the_fight_and_the_winner_takes_what_is_left()
    {
        var (won, lost) = (0, 0);
        for (var seed = 1UL; won * lost == 0; seed++)
        {
            Assert.True(seed < 60, $"{won} won, {lost} lost");
            var run = Camp.With(Camp.Start(seed, ("foe.bird", 4)), ("good.bead", 48));
            var (bare, taken) = (run.Goods["good.bead"], run.Offers[0].Fight.Foes.Select(f => f.Kept!.Of<Burden>("band")!.Pack).Aggregate(Packs.Empty, Packs.Plus));
            run = Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id });
            var seen = (BattleView)Camp.Game.Preview(run, "battle.down", Camp.Give(new { who = new[] { "hero", "troops" } })).Value!;
            run = Camp.Send(run, "battle.down", new { who = new[] { "hero", "troops" } });
            Assert.Equal((2, true), (seen.Piles.Count, run.Live!.Fighters[0].Down && run.Live.Fighters[1].Down));
            Assert.Equal(seen.Piles.Select(p => p.At), ((BattleView)Camp.Game.Read(run, "battle").Value!).Piles.Select(p => p.At));
            // As often as one likes, until something is ordered.
            run = Camp.Send(run, "battle.down", new { who = new[] { "troops" } });
            Assert.Single(run.Live!.Piles);
            Assert.Equal("'foe-1' bears nothing.", Camp.No(run, "battle.down", new { who = new[] { "foe-1" } }));
            // At first everybody goes out of the way of whoever wants the pack.
            BattleCommand Away(BattleState s) => Battle.Legal(s).Where(c => c.Do == "move").OrderByDescending(c => c.To!.Value.DistanceTo(s.Field.Hexes[s.Piles[0].At])).FirstOrDefault(BattleCommand.End);
            // Every other time they give up in the third round, and that is a fight lost.
            while (run.Live!.Outcome == Outcome.None && (seed % 2 == 0 || run.Live.Round < 3)) run = Camp.Game.Send(run, "battle.act", Camp.Give(run.Live.Round > 2 ? Greedy.Choose(run.Live) : Battle.Moves(run.Live).Count == 0 ? BattleCommand.End : Away(run.Live))).Run!;
            Assert.StartsWith("The fight is on.", Camp.No(run, "battle.down", new { who = Array.Empty<string>() }));

            var (mine, hero) = (run.Live.Piles.First(p => p.Owner == 1), run.Live.Fighters[0]);
            var pack = Camp.State(run).Backs["stack-1"].Pack["good.bead"];
            var left = Camp.Content.Tuning.Piles.Left(pack, mine.Times);
            if (run.Live.Outcome == Outcome.Won && mine.Times > 0)
            {
                won++;
                run = Camp.Send(run, "battle.leave");
                Assert.Equal(bare - pack + left + taken.GetValueOrDefault("good.bead"), run.Goods["good.bead"] + Camp.Lying(run, "good.bead"));
                Assert.Equal(pack - left, Camp.Burden(run).Last!.Lost.Sum(l => l.N));
            }
            else if (run.Live.Outcome != Outcome.Won && !hero.Fell)
            {
                lost++;
                run = Camp.Send(run, "battle.leave");
                // What was on the hero's back came home; what lay on the field did not.
                Assert.Equal(bare - pack, run.Goods.GetValueOrDefault("good.bead") + Camp.Lying(run, "good.bead"));
            }
        }
    }
}
