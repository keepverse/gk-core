using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>Packs on the ground in a fight: who puts them there, who takes them and where to, and whose they are in the end.</summary>
public sealed class PileTests
{
    /// <summary>Walkers and cowards here would rather have a pack than anything else. With one they go a hex less and much later.</summary>
    static readonly Camp Camp = new((file, json) =>
    {
        if (file != "species") return;
        foreach (var thief in new[] { "foe.walker", "foe.coward" }) (Camp.Of(json, thief)["mind"]!["packs"], Camp.Of(json, thief)["hp"]) = (1000, 30);
    });

    /// <summary>These care little for a pack.</summary>
    static readonly Camp Careless = new((file, json) =>
    {
        if (file == "species") Camp.Of(json, "foe.walker")["mind"]!["packs"] = 1;
    });

    [Fact]
    public void A_thief_fights_on_with_what_is_not_worth_leaving_for()
    {
        Build Mine(string species, Side side, params (string, int)[] pack) =>
            Build.Stack(Careless.Content, species, 1, 1, side) with { Known = pack.Length == 0 ? Kept.Nothing : Kept.Nothing.With("band", new Burden("burden.heavy", 100, Packs.Of(pack))) };
        var s = Field(Careless, Mine("kin.plain", Side.Warband, ("good.lead", 1)), new(-1, 0), new[] { (Mine("foe.walker", Side.Enemy), new Hex(4, 0)), (Mine("foe.post", Side.Enemy), new Hex(0, 4)) }, "");
        s = Battle.Apply(s, BattleCommand.Down).State;
        s = Battle.Apply(s, BattleCommand.Move(new(-4, 0))).State;
        for (var turn = 0; turn < 3 && s.Piles.All(p => p.By is null); turn++) s = Battle.Apply(s, BattleCommand.End).State;
        var pile = See(s).Piles.Single();
        Assert.Equal(("foe-1", true, (int?)null), (pile.By, pile.Stays, pile.Off));
        for (var turn = 0; turn < 3; turn++) s = Battle.Apply(s, BattleCommand.End).State;
        Assert.False(s.Fighters[1].Left);
    }

    static Build Of(string species, Side side, string level = "burden.heavy", params (string, int)[] pack) =>
        Build.Stack(Camp.Content, species, 1, 1, side) with { Known = pack.Length == 0 ? Kept.Nothing : Kept.Nothing.With("band", new Burden(level, 100, Packs.Of(pack))) };

    static BattleState Field(Build hero, Hex at, Build foe, Hex there) => Field(Camp, hero, at, new[] { (foe, there) }, "");
    static BattleState Field(Camp camp, Build hero, Hex at, (Build Who, Hex At)[] foes, string ground, params Hex[] where) => Battle.Start(camp.Rules, new BattleSetup(4, new Placed[] { new("hero", hero, at) },
        foes.Select((f, i) => new Placed($"foe-{i + 1}", f.Who, f.At)).ToArray(), where.ToDictionary(h => h, _ => ground), Array.Empty<string>(), Array.Empty<Arrival>())).State;

    static readonly Fight Scene = new("test", "", 1, 4, Array.Empty<Foe>(), null, Array.Empty<string>(), Array.Empty<GroundAt>(), "");
    static BattleView See(BattleState s) => BattlePages.View(s, Scene);
    static readonly Build Strong = Of("kin.plain", Side.Warband, pack: new[] { ("good.lead", 1), ("good.bead", 5) }) with { Bodies = 3 };
    static Build Walker => Of("foe.walker", Side.Enemy);
    static string Holds(PileView p) => string.Join(",", p.Holds.Select(h => $"{h.Name} {h.Value}"));

    /// <summary>The player passes until the first enemy has had a turn: one that is slower does not have one for each of theirs.</summary>
    static BattleStep Pass(BattleState s)
    {
        var told = new List<BattleEvent>();
        do
        {
            var step = Battle.Apply(s, BattleCommand.End);
            told.AddRange(step.Events);
            s = step.State;
        }
        while (s.Outcome == Outcome.None && !told.Any(e => e is Turn { Actor: "foe-1" }));
        return new(s, told);
    }

    [Fact]
    public void A_pack_put_down_takes_the_turn_and_weighs_no_more()
    {
        var s = Field(Of("kin.plain", Side.Warband, pack: ("good.lead", 2)), new(-4, 0), Of("foe.post", Side.Enemy), new(4, 0));
        Assert.Equal((true, 8), (s.Current!.Carries, s.Current.Stats.Speed));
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
    public void An_enemy_takes_it_as_it_said_and_is_gone_with_it_when_it_said()
    {
        var s = Field(Strong, new(-1, 0), Walker, new(4, 0));
        s = Battle.Apply(s, BattleCommand.Down).State;
        s = Battle.Apply(s, BattleCommand.Move(new(-4, 0))).State;
        var plan = See(s).Intents.Single();
        Assert.Equal((new TakeView("hero", new(-1, 0)), (int?)3, false), (plan.Takes.Single(), plan.Off, plan.Leaves));
        var step = Battle.Apply(s, BattleCommand.End);
        Assert.Equal(("foe-1", "hero"), step.Events.OfType<TakenUp>().Single() is var e ? (e.Actor, e.Owner) : default);
        var (pile, thief) = (See(step.State).Piles.Single(), step.State.Fighters[1]);
        Assert.Equal((new Hex(-1, 0), "foe-1", 2, "bead 5,lead 1"), (pile.At, pile.By, pile.Off, Holds(pile)));
        Assert.Equal((3, 9, "status.sack"), (thief.Stats.Move, thief.Stats.Speed, See(step.State).Actors[1].Statuses.Single().Id));
        // Nobody in its way: it does what it said, turn by turn, and that ends the fight.
        for (var left = 2; left > 0; left--)
        {
            Assert.Equal((left, left == 1, 0), See(step.State).Intents.Single() is var i ? (i.Off, i.Leaves, i.Takes.Count) : default);
            step = Pass(step.State);
        }
        Assert.Equal(("foe-1", "hero"), step.Events.OfType<CarriedOff>().Single() is var off ? (off.Actor, off.Owner) : default);
        Assert.Equal((Outcome.Won, 0), (step.State.Outcome, See(step.State).Piles.Count));
    }

    [Fact]
    public void Who_fells_the_thief_has_the_pack_there_whole_and_the_next_may_take_it()
    {
        var s = Field(Camp, Strong, new(-1, 0), new[] { (Walker, new Hex(4, 0)), (Of("foe.walker", Side.Enemy, "burden.light", ("good.pole", 3)), new Hex(4, -4)) }, "");
        s = Battle.Apply(s, BattleCommand.Down).State;
        s = Battle.Apply(s, BattleCommand.Move(new(-2, 0))).State;
        s = Battle.Apply(s, BattleCommand.End).State;
        var thief = s.Fighters[See(s).Piles.Single().By == "foe-1" ? 1 : 2];
        Assert.Equal(1, s.Fighters[0].Hex.DistanceTo(thief.Hex));
        var step = Battle.Apply(s, BattleCommand.Use("skill.hit", thief.Hex));
        Assert.Equal(new Dropped(thief.Name, thief.Hex, "hero") { Beat = 0, Source = "packs" }, step.Events.OfType<Dropped>().Single() with { Beat = 0 });
        var pile = See(step.State).Piles.Single(p => p.Owner == "hero");
        Assert.Equal((thief.Hex, null, null, "bead 5,lead 1"), (pile.At, pile.By, pile.Off, Holds(pile)));
        s = Battle.Apply(step.State, BattleCommand.End).State;
        Assert.NotEqual(thief.Name, See(s).Piles.Single(p => p.Owner == "hero").By ?? thief.Name);
    }

    /// <summary>The hero stands in a corner with one way to it, and that is where the pack lies.</summary>
    [Fact]
    public void Only_who_has_a_mind_for_it_takes_it_and_nobody_while_somebody_stands_on_it()
    {
        IReadOnlyList<BattleEvent> Play(Camp camp, bool leaves)
        {
            var s = Field(camp, Strong, new(-3, 0), new[] { (Walker, new Hex(0, 0)) }, "ground.rock", new(-3, -1), new(-4, 1));
            s = Battle.Apply(s, BattleCommand.Down).State;
            if (leaves) s = Battle.Apply(s, BattleCommand.Move(new(-4, 0))).State;
            var step = Battle.Apply(s, BattleCommand.End);
            Assert.Equal(new Hex(leaves ? -3 : -2, 0), leaves ? step.State.Fighters[1].Hex : new Hex(-2, 0));
            return step.Events;
        }
        Assert.Single(Play(Camp, leaves: true).OfType<TakenUp>());
        Assert.Empty(Play(Camp, leaves: false).OfType<TakenUp>());
        Assert.Empty(Play(Camp.Small, leaves: true).OfType<TakenUp>());
    }

    /// <summary>One that goes a single hex a turn with its load stands behind stone, or water it cannot wade.</summary>
    [Theory]
    [InlineData("ground.rock")]
    [InlineData("ground.lake")]
    public void It_finds_the_way_around_what_it_cannot_enter(string ground)
    {
        var s = Field(Camp, Strong, new(1, 0), new[] { (Of("foe.coward", Side.Enemy), new Hex(0, 0)) }, ground, new(2, 0), new(2, -1), new(1, 1));
        s = Battle.Apply(s, BattleCommand.Down).State;
        s = Battle.Apply(s, BattleCommand.Move(new(-2, 2))).State;
        var step = Battle.Apply(s, BattleCommand.End);
        Assert.Equal(new Hex(1, 0), step.Events.OfType<TakenUp>().Single().At);
        for (var left = See(step.State).Piles.Single().Off!.Value; left > 0; left--)
        {
            Assert.Equal(left, See(step.State).Piles.Single().Off);
            step = Pass(step.State);
        }
        Assert.Single(step.Events.OfType<CarriedOff>());
    }

    [Fact]
    public void The_last_round_does_not_end_a_fight_in_which_only_a_thief_is_left()
    {
        foreach (var another in new[] { false, true })
        {
            var s = Field(Camp, Strong, new(-1, 0), new[] { (Walker, new Hex(4, 0)) }.Concat(another ? new[] { (Of("foe.post", Side.Enemy), new Hex(4, 0) + new Hex(0, -4)) } : Array.Empty<(Build, Hex)>()).ToArray(), "");
            s = Battle.Apply(s, BattleCommand.Down).State;
            while (s.Round < Camp.Content.Tuning.Rounds - 1) s = Battle.Apply(s, BattleCommand.End).State;
            s = Battle.Apply(Battle.Apply(s, BattleCommand.Move(Battle.Moves(s).OrderByDescending(h => h.DistanceTo(s.Fighters[1].Hex)).First())).State, BattleCommand.End).State;
            while (s.Outcome == Outcome.None) s = Battle.Apply(s, BattleCommand.End).State;
            Assert.Equal((another ? Outcome.Lost : Outcome.Won, !another), (s.Outcome, s.Round > Camp.Content.Tuning.Rounds));
        }
    }

    [Fact]
    public void Who_falls_leaves_a_pack_and_ones_own_people_take_nothing_up()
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
        Assert.Empty(events.OfType<TakenUp>());
        Assert.Equal((1, null), (s.Piles.Single().Owner, s.Piles.Single().By));
    }

    /// <summary>In the game: chosen before the first order, kept in the save, and settled afterwards.</summary>
    [Fact]
    public void Packs_are_put_down_before_the_fight_and_the_winner_has_what_was_not_carried_off()
    {
        var (won, lost) = (0, 0);
        for (var seed = 1UL; won * lost == 0; seed++)
        {
            Assert.True(seed < 60, $"{won} won, {lost} lost");
            var run = Camp.With(Camp.Start(seed, ("foe.bird", 4)), ("good.bead", 48));
            var bare = run.Goods["good.bead"];
            run = Camp.Send(run, "contract.take", new { contract = run.Offers[0].Id });
            var seen = (BattleView)Camp.Game.Preview(run, "battle.down", Camp.Give(new { who = new[] { "hero", "troops" } })).Value!;
            run = Camp.Send(run, "battle.down", new { who = new[] { "hero", "troops" } });
            Assert.Equal((2, true), (seen.Piles.Count, run.Live!.Fighters[0].Down && run.Live.Fighters[1].Down));
            Assert.Equal(seen.Piles.Select(p => p.At), ((BattleView)Camp.Game.Read(run, "battle").Value!).Piles.Select(p => p.At));
            // As often as one likes, until something is ordered.
            run = Camp.Send(run, "battle.down", new { who = new[] { "troops" } });
            Assert.Single(run.Live!.Piles);
            Assert.Equal("'foe-1' bears nothing.", Camp.No(run, "battle.down", new { who = new[] { "foe-1" } }));
            // Everybody goes out of the way of whoever wants the pack, and lets them go with it.
            BattleCommand Away(BattleState s) => Battle.Legal(s).Where(c => c.Do == "move").OrderByDescending(c => c.To!.Value.DistanceTo(s.Field.Hexes[s.Piles[0].At])).FirstOrDefault(BattleCommand.End);
            // Every other time they give up in the third round, and that is a fight lost.
            while (run.Live!.Outcome == Outcome.None && (seed % 2 == 0 || run.Live.Round < 3)) run = Camp.Game.Send(run, "battle.act", Camp.Give(run.Live.Round > 5 ? Greedy.Choose(run.Live) : Away(run.Live))).Run!;
            Assert.StartsWith("The fight is on.", Camp.No(run, "battle.down", new { who = Array.Empty<string>() }));

            var story = FightStory.Of(Camp.Rules, run);
            static int Beads(IEnumerable<Lain> piles) => piles.Sum(p => p.Known.Of<Burden>("band")!.Pack.GetValueOrDefault("good.bead"));
            var (ours, theirs) = (story.Piles.ToLookup(p => p.Side == Side.Warband)[true].ToArray(), story.Piles.Where(p => p.Side == Side.Enemy && p.Is == Whereabouts.Lying));
            if (story.Won && ours.Any(p => p.Is == Whereabouts.Gone))
            {
                won++;
                var gone = Beads(ours.Where(p => p.Is == Whereabouts.Gone));
                run = Camp.Send(run, "battle.leave");
                Assert.Equal(bare - gone + Beads(theirs), run.Goods.GetValueOrDefault("good.bead") + Camp.Lying(run, "good.bead"));
                Assert.Equal(("bead", gone), Camp.Burden(run).Last!.Stolen.Single() is var l ? (l.Name, l.N) : default);
                Assert.Empty(Camp.Burden(run).Last!.Lost);
            }
            else if (!story.Won && !run.Live.Fighters[0].Fell)
            {
                lost++;
                run = Camp.Send(run, "battle.leave");
                // What was on the hero's back came home; what was off a back did not, wherever it was.
                Assert.Equal(bare - Beads(ours), run.Goods.GetValueOrDefault("good.bead") + Camp.Lying(run, "good.bead"));
                // It is told who has it now: the field, or an enemy.
                var last = Camp.Burden(run).Last!;
                Assert.Equal((Beads(ours.Where(p => p.Is == Whereabouts.Lying)), Beads(ours.Where(p => p.Is != Whereabouts.Lying))), (last.Lost.Sum(t => t.N), last.Stolen.Sum(t => t.N)));
            }
        }
    }
}
