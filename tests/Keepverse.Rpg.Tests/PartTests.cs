using System.Text.Json;
using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A system comes from outside and brings all it needs. Nothing in the game is edited for it.</summary>
public class PartTests
{
    /// <summary>Warmth: a number of its own, raised by a tag of its own, kept in the save, with a page, a command and a fight.</summary>
    sealed class Warmth : IActorPart, IGamePart
    {
        public sealed record Coals(int Left);

        readonly GameTable? _table;
        public Warmth(GameTable? table = null) => _table = table;

        public string Id => "warmth";
        public Vocabulary Words => new(new[] { new ChannelWord("heat", 0, "heat") }, tags: new[] { "Liquid" }, actorTags: new[] { "Warm" });
        public IEnumerable<PerPoint> PerPoint(RpgContent content) => new[] { new PerPoint("red", "heat", Op.Flat, 2, TagSet.Any) };
        public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver();

        sealed class Giver : IContributor<Subject>
        {
            public string Id => "warmth";
            public Contributed From(Subject s) => Contributed.Of(new[] { new Contribution("coals", new Gift.Number("heat", Op.Flat, 5, TagSet.Of("Liquid")), Need.None), new Contribution("coals", new Gift.Tag("Warm"), Need.None) }
                .Concat(s.Build.Known.Of<Coals>("warmth") is { } c ? new[] { new Contribution("blanket", new Gift.Number("heat", Op.Flat, c.Left * 100, TagSet.Any), Need.None) } : Array.Empty<Contribution>()), "-");
        }

        /// <summary>Only stacks get blankets, as many as there are coals when they are asked.</summary>
        public object? Knows(RpgRules rules, RunState run, string who) => who == RunState.HeroId ? null : Of(run);

        static Coals Of(RunState run) => run.Kept.Of<Coals>("warmth") ?? new(3);
        public IEnumerable<Page> Pages => new[] { new Page("warmth", run => new(Of(run))) };
        public IEnumerable<Command> Commands => new[]
        {
            new Command("warmth.burn", (run, _) => Of(run) is { Left: > 0 } c ? Step(run with { Kept = run.Kept.With("warmth", new Coals(c.Left - 1)) }) : new(run, Array.Empty<BattleEvent>(), "No coals are left.")),
            new Command("warmth.fight", (run, _) => _table!.Begin(run, new("warmth", "Cold", 1, 6, new[] { new Foe("foe.post", 2, false, null, new(1, 0)) }, null, Array.Empty<string>(), Array.Empty<GroundAt>(), _table.Rules.Content.Openings.All[0].Id))),
        };
        public RunStep Settle(RunState run) => Step(run with { Battle = null, Live = null, Kept = run.Kept.With("warmth", new Coals(99)) });
        static RunStep Step(RunState run) => new(run, Array.Empty<BattleEvent>());
    }

    static readonly RpgContent Content = RpgContent.Load(Small.Folder, new Warmth());
    static readonly JsonElement Nothing = JsonDocument.Parse("{}").RootElement;
    static Game NewGame() => new(Content, () => 1, t => new Warmth(t));
    static RunState SomeRun(Game g) => new()
    {
        Seed = 1, Stacks = new[] { new Stack("stack-1", "foe.post", 2) }, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 3, ["blue"] = 1 }, Worn = new[] { Small.Item("club") } } }, };

    [Fact]
    public void Its_channel_points_and_tags_reach_the_actor()
    {
        var actor = new RpgRules(Content).Stats(Small.Hero(red: 3)).Actor;
        Assert.Equal((6, 11), (actor.Number("heat"), actor.Number("heat", TagSet.Of("Liquid"))));
        Assert.True(actor.Tags.Has("Warm"));
        Assert.Equal("heat", Content.Words.Channel("heat"));
    }

    [Fact]
    public void Its_page_and_command_answer_and_its_state_outlives_the_save()
    {
        var game = NewGame();
        var run = SomeRun(game);
        Assert.Equal(new Warmth.Coals(3), game.Read(run, "warmth").Value);
        Assert.Null(game.Preview(run, "warmth.burn", Nothing).Refusal);
        run = game.Load(game.Save(game.Send(run, "warmth.burn", Nothing).Run!));
        Assert.Equal(new Warmth.Coals(2), game.Read(run, "warmth").Value);
        // A game without the part carries its state along.
        var without = new Game(Small.Rules.Content, () => 1);
        Assert.Equal(new Warmth.Coals(2), game.Read(game.Load(without.Save(without.Load(game.Save(run)))), "warmth").Value);
        Assert.Equal("There is no page 'warmth'.", without.Read(run, "warmth").Refusal);
        Assert.Equal("There is no command 'warmth.burn'.", without.Send(run, "warmth.burn", Nothing).Refusal);
    }

    /// <summary>A system says once what it knows of each of the player's people; its contributor reads that, in the fight and out.</summary>
    [Fact]
    public void What_it_knows_of_someone_reaches_their_numbers_and_stays_for_the_fight()
    {
        var (game, rules) = (NewGame(), new RpgRules(Content));
        var run = SomeRun(game);
        var (hero, stack) = (run.HeroBuild(rules), run.March(rules, run.Leaders(rules)).Single());
        Assert.Equal((RunState.HeroId, run.Stacks[0].Id), (hero.Id, stack.Id));
        // Two for each point of red, and everybody has points.
        Assert.Equal((6, 300 + 2 * stack.Scores["red"]), (rules.Stats(hero).Actor.Number("heat"), rules.Stats(stack).Actor.Number("heat")));
        Assert.Equal(2 * stack.Scores["red"], rules.StatsWithout(stack, "warmth").Actor.Number("heat"));
        Assert.Throws<ActorRuleException>(() => rules.StatsWithout(stack, "nobody"));
        run = game.Send(run, "warmth.fight", Nothing).Run!;
        run = game.Load(game.Save(run));
        Assert.Equal(300 + 2 * stack.Scores["red"], run.Live!.Fighters[1].Stats.Actor.Number("heat"));
    }

    [Fact]
    public void It_makes_a_fight_and_settles_it()
    {
        var game = NewGame();
        var run = game.Send(SomeRun(game), "warmth.fight", Nothing).Run!;
        Assert.Equal(("battle", 6), (run.Place, ((BattleView)game.Read(run, "battle").Value!).Radius));
        run = game.Send(game.Load(game.Save(run)), "battle.leave", Nothing).Run!;
        Assert.Equal(("camp", 99), (run.Place, run.Kept.Of<Warmth.Coals>("warmth")!.Left));
    }

    /// <summary>The best contract is an even one here, whoever changed it.</summary>
    sealed class Even : IGamePart
    {
        public string Id => "even";
        public IEnumerable<Command> Commands => new[]
        {
            new Command("even.add", (run, _) => new(run with { Best = run.Best + 1 }, Array.Empty<BattleEvent>(), run.Best > 3 ? "That is enough." : null)) { Shows = (_, step, _) => step.Run.Best, Gives = step => step.Run.Best },
        };
        public RunState Tidied(RunState run) => run.Best % 2 == 0 ? run : run with { Best = run.Best + 1 };
    }

    [Fact]
    public void A_part_puts_the_run_right_after_every_command_and_when_a_save_is_opened()
    {
        var game = new Game(Small.Rules.Content, () => 1, _ => new Even());
        var run = SomeRun(game);
        Assert.Equal(2, game.Preview(run, "even.add", Nothing).Value);
        var reply = game.Send(run, "even.add", Nothing);
        Assert.Equal((2, 2), (reply.Run!.Best, reply.Result));
        run = game.Load(game.Save(run with { Best = 5 }));
        Assert.Equal(6, run.Best);
        // Nothing was done, so nothing is put right.
        Assert.Same(run, game.Send(run, "even.add", Nothing).Run);
    }

    [Fact]
    public void A_name_has_one_owner_and_a_pack_gets_what_it_needs()
    {
        Assert.Contains("brought twice", Assert.Throws<ArgumentException>(() => new Game(Content, () => 1, t => new Warmth(t), t => new Warmth(t))).Message);
        Assert.Contains("channel 'heat' is brought by", Assert.Throws<ContentException>(() => RpgContent.Load(Small.Folder, new Warmth(), new Warmth())).Message);
        var files = RpgContent.Files.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(Small.Folder, f + ".json")));
        files["tuning"] = files["tuning"].Insert(files["tuning"].IndexOf('{') + 1, "\"needs\": [\"warmth\"],");
        Assert.Contains("'warmth' is missing", Assert.Throws<ActorRuleException>(() => new RpgRules(RpgContent.Parse(files))).Message);
        Assert.NotNull(new RpgRules(RpgContent.Parse(files, new Warmth())));
    }
}
