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
    static readonly (LegionPart Legion, AltarPart Altar, WoundPart Wounds) Parts = (new(), new(), new());
    static readonly Game G = new(RpgContent.Load(Pack.Folder, Parts.Legion, Parts.Altar, Parts.Wounds), () => 1, t => new LegionGamePart(Parts.Legion, t), t => new AltarPart(Parts.Altar, t), t => new WoundPart(Parts.Wounds, t));
    static RpgContent C => G.Rules.Content;

    public static TheoryData<string> Species => new(Pack.Content.Species.All.Select(s => s.Id).ToArray());

    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, JsonSerializer.SerializeToElement(give, Game.Json));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static int XpOf(int level) => Enumerable.Range(1, level - 1).Sum(n => C.Tuning.LevelXp + C.Tuning.LevelXpStep * (n - 1));
    static RunState Camp(RunState run) => Do(run with { Spoils = new Spoils(new[] { new Item("spare", C.Tuning.StartArmour, Rarity.Plain, 1, Array.Empty<string>()) }) }, "drop.take", new { item = "spare" });

    /// <summary>Hero, commander and stack are places. Bare and at level 1 the same body stands in all three.</summary>
    [Theory]
    [MemberData(nameof(Species))]
    public void Any_kind_stands_in_any_place_as_the_same_body(string species)
    {
        var ones = C.Attributes.All.ToDictionary(a => a.Id, _ => 1);
        Person Bare(string id) => new(id, id, species) { Scores = ones };
        var run = Camp(new RunState { Seed = 3, People = new[] { Bare(RunState.HeroId), Bare("ada") } }.WithStack(species, 1));
        run = Do(run, "contract.take", new { contract = run.Offers[0].Id });
        var ours = run.Live!.Fighters.Where(f => f.Side == Side.Warband).ToArray();
        Assert.Equal(3, ours.Length);
        // The first point of an attribute gives a person what the hero's first point of Command gives a stack, to the rounding.
        Assert.InRange(ours.Max(f => f.MaxHp) - ours.Min(f => f.MaxHp), 0, 1 + ours[0].MaxHp / 50);
        Assert.Single(ours.Select(f => (f.Stats.Power, f.Stats.Armour, f.Stats.Move, f.Stats.Crowd, f.Stats.Sweep, string.Join(",", f.Stats.Actor.Actions))).Distinct());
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
        // Beaten, they give it back; otherwise they go on wearing it.
        run = Do(Do(run, "contract.take", new { contract = bold.Id }), "battle.leave", new { });
        Assert.Equal("plate-of-ada", run.Offers.Single(o => o.Kind == "Bold").Promised.Id);
    }
}
