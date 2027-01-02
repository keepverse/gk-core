using System.Text.Json;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>The people of the real pack: any kind in any place, what a build makes of somebody, and where the gear of the dead
/// goes.</summary>
[Trait("Category", "ContentVerdict")]
public class PeopleOfThePackTests
{
    readonly Xunit.Abstractions.ITestOutputHelper _out;
    public PeopleOfThePackTests(Xunit.Abstractions.ITestOutputHelper output) => _out = output;

    static readonly (LegionPart Legion, AltarPart Altar, WoundPart Wounds) Parts = (new(), new(), new());
    static readonly Game G = new(RpgContent.Load(Pack.Folder, Parts.Legion, Parts.Altar, Parts.Wounds, new Keepverse.Band.BandPart()), () => 1, t => new LegionGamePart(Parts.Legion, t), t => new AltarPart(Parts.Altar, t), t => new WoundPart(Parts.Wounds, t));
    static RpgContent C => G.Rules.Content;

    public static TheoryData<string> Species => new(Pack.Content.Species.All.Select(s => s.Id).ToArray());

    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, JsonSerializer.SerializeToElement(give, Game.Json));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static int XpOf(int level) => Levels.At(C, level);
    static RunState Camp(RunState run) => Do(run with { Spoils = new Spoils(new[] { new Item("spare", C.Tuning.StartArmour, Rarity.Plain, 1, Array.Empty<string>()) }) }, "drop.take", new { item = "spare" });

    /// <summary>Hero, commander and stack are places. Bare and at level 1 the same body stands in all three.</summary>
    [Theory]
    [MemberData(nameof(Species))]
    public void Any_kind_stands_in_any_place_as_the_same_body(string species)
    {
        Person Bare(string id) => new(id, id, species) { Scores = Build.ScoresOf(C, species, 0) };
        var run = Camp(new RunState { Seed = 3, People = new[] { Bare(RunState.HeroId), Bare("ada") } }.WithStack(species, 1));
        run = Do(run, "contract.take", new { contract = run.Offers[0].Id });
        var ours = run.Live!.Fighters.Where(f => f.Side == Side.Warband).ToArray();
        Assert.Equal(3, ours.Length);
        Assert.Single(ours.Select(f => (f.MaxHp, f.Stats.Power, f.Stats.Armour, f.Stats.Move, f.Stats.Crowd, f.Stats.Sweep, string.Join(",", f.Stats.Actor.Actions.Except(C.Tuning.Learn)))).Distinct());
    }

    /// <summary>The same fights with the same commander, once bare and once as their level, points, nodes and gear make them.</summary>
    [Fact]
    public void A_built_commander_is_worth_far_more_than_a_bare_one()
    {
        const int level = 8;
        var hero = GrownHero.Of("Captain", level);
        (int Won, int Felled, int Fell) Fights(bool built)
        {
            var (won, felled, fell) = (0, 0, 0);
            foreach (var seed in Enumerable.Range(1, 6))
            {
                var smith = GrownHero.Of("Ram", level);
                var ada = new Person("ada", "Ada", "species.korrin") { Xp = XpOf(level), Scores = built ? smith.Scores : C.Attributes.All.ToDictionary(a => a.Id, _ => 1), Nodes = built ? smith.Nodes : Array.Empty<string>(), Worn = built ? smith.Gear : Array.Empty<Item>() };
                var run = Camp(new RunState { Seed = (ulong)(seed * 7919), People = new[] { new Person(RunState.HeroId, "H", hero.Species) { Xp = XpOf(level), Scores = hero.Scores, Nodes = hero.Nodes, Worn = hero.Gear }, ada } }
                    .WithStack("species.spearman", 9).WithStack("species.bowman", 7));
                run = Do(run, "contract.take", new { contract = run.Offers.First(o => o.Kind == "Even").Id });
                while (run.Live!.Outcome == Outcome.None) run = G.Send(run, "battle.act", JsonSerializer.SerializeToElement(Greedy.Choose(run.Live), Game.Json)).Run!;
                var name = run.Live.Fighters.Single(f => f.Build.Id == "ada").Name;
                won += run.Live.Outcome == Outcome.Won ? 1 : 0;
                felled += FightStory.Of(G.Rules, run).Fallen.Count(f => f.Side == Side.Enemy && f.By == name);
                fell += run.Live.Fighters.Single(f => f.Build.Id == "ada").Fell ? 1 : 0;
            }
            return (won, felled, fell);
        }
        var (bare, full) = (Fights(false), Fights(true));
        _out.WriteLine($"six fights, the same commander bare: won {bare.Won}, felled {bare.Felled}, fell {bare.Fell} times; built: won {full.Won}, felled {full.Felled}, fell {full.Fell} times");
        Assert.True(full.Felled >= 3 * Math.Max(1, bare.Felled) && full.Fell < bare.Fell && full.Won >= bare.Won, $"bare {bare}, built {full}");
    }

    [Fact]
    public void The_captain_of_the_hardest_contract_wears_what_a_dead_commander_wore()
    {
        var hero = GrownHero.Of("Ram", 5);
        var lost = new Item("plate-of-ada", "base.plate", Rarity.Wrought, 4, new[] { "affix.stout", "affix.plated" }) { Once = "Ada" };
        var run = Camp(new RunState { Seed = 11, Lost = new[] { lost }, People = new[] { new Person(RunState.HeroId, "H", hero.Species) { Xp = XpOf(5), Scores = hero.Scores, Nodes = hero.Nodes, Worn = hero.Gear } } }.WithStack("species.spearman", 9));
        var bold = run.Offers.Single(o => o.Kind == "Bold");
        Assert.Equal(("plate-of-ada", "Ada"), (bold.Promised.Id, bold.Fight.Captain!.Wears!.Once));
        var mourned = run with { Dead = new[] { new Person("ada", "Ada", "species.korrin") { Scores = hero.Scores, Worn = new[] { lost } } }, Kept = run.Kept.With(WoundPart.Name, new Graves(new[] { new Grave("ada", 1, "a field", null) }, Array.Empty<string>())) };
        Assert.Equal((LeftView.Captain, bold.Fight.Captain.Title, bold.Id), ((WoundsView)G.Read(mourned, "wounds").Value!).Graves.Single().Left.Select(l => (l.Where, l.By, l.Offer!)).Single());
        // Beaten, they give it back; otherwise they go on wearing it.
        run = Do(Do(run, "contract.take", new { contract = bold.Id }), "battle.leave", new { });
        Assert.Equal("plate-of-ada", run.Offers.Single(o => o.Kind == "Bold").Promised.Id);
    }

    /// <summary>A captain who falls under the seal serves as often as the page said, and comes as they were.</summary>
    [Fact]
    public void A_sealed_captain_may_serve_as_often_as_it_was_told()
    {
        var loaded = new CapturePart();
        var rules = new RpgRules(RpgContent.Load(Pack.Folder, loaded, new Keepverse.Band.BandPart()));
        var part = new CapturePart(loaded, new GameTable(rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>()));
        var hero = GrownHero.Of("Ram", 6);
        var run = Camp(new RunState { People = new[] { new Person(RunState.HeroId, "H", hero.Species) { Xp = XpOf(6), Scores = hero.Scores, Nodes = hero.Nodes, Worn = hero.Gear } } }.WithStack("species.spearman", 9));
        run = Do(run, "contract.take", new { contract = run.Offers.Single(o => o.Kind == "Bold").Id });
        var captain = run.Live!.Fighters.First(f => f.Side == Side.Enemy && f.Build.Unique);
        var told = ((CapturesView)part.Pages.Single().Read(run).Value!).Here.First(c => c.Actor == captain.Name);
        Assert.Equal((captain.Build.Name, false), (told.Name, told.Bound));
        FightStory Story(params string[] ails)
        {
            var told = new FightStory(run.Battle!.Fight, Outcome.Won, 3, 50, 0, 0, new[] { new Fallen(captain.Name, captain.Build.Species, Side.Enemy, ails) },
                new[] { new Remains(captain.Name, captain.Build.Name, captain.Build.Species, Side.Enemy, true, 1, 0, false) });
            return told with { Alive = part.Spares(run, told) };
        }

        Assert.Equal(run.People.Count, part.Ended(run, Story("status.burning"), run).People.Count);
        var taken = 0;
        for (ulong seed = 1; seed <= 2000; seed++)
        {
            var after = part.Ended(run with { Seed = seed }, Story("status.sealed"), run with { Seed = seed });
            if (after.People.Count == run.People.Count) continue;
            taken++;
            var who = after.People[^1];
            Assert.Equal((captain.Build.Name, captain.Build.Level, captain.Build.Species, run.Battle!.Fight.Title), (who.Name, who.Level(C), who.Species, who.Origin!.From));
            Assert.Equal(captain.Build.Scores, who.Scores);
        }
        Assert.InRange(taken / 20m, told.Chance - 4, told.Chance + 4);
        // Burning as well, and having lost one before, makes it likelier.
        var lost = Enumerable.Range(1, 99).Select(n => part.Ended(run with { Seed = (ulong)n }, Story("status.sealed"), run with { Seed = (ulong)n })).First(r => r.People.Count == run.People.Count);
        // Who got away may lead others another day; who serves does not stand on the other side again.
        var dead = lost with { Fallen = new[] { captain.Build.Name } };
        Assert.All(Enumerable.Range(1, 20).Select(n => part.Ended(dead with { Seed = (ulong)n }, Story("status.sealed"), dead with { Seed = (ulong)n })), r => Assert.Equal(r.People.Count > dead.People.Count, r.Fallen.Count == 1));
        var again = ((CapturesView)part.Pages.Single().Read(part.Ended(lost, Story("status.sealed", "status.burning"), lost)).Value!).Last.Single();
        Assert.Equal(Math.Min(95, told.Chance + 25), again.Chance);
    }
}
