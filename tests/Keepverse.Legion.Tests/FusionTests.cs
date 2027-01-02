using System.Text.Json;
using Keepverse.Roster;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>Fusion in the game: who can be given, what it makes, and that nothing of anybody is lost by mistake.</summary>
public class FusionTests
{
    static readonly (LegionPart Legion, AltarPart Altar, PatronPart Patron, FusionPart Fusion) Parts = (new(), new(), new(), new());
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Parts.Legion, Parts.Altar, Parts.Patron, Parts.Fusion);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Parts.Legion, t), t => new AltarPart(Parts.Altar, t), t => new PatronPart(Parts.Patron, t), t => new FusionPart(Parts.Fusion, t));

    static Person Someone(string id, string species, Rung rung = Rung.Chaff) => new(id, char.ToUpperInvariant(id[0]) + id[1..], species)
    {
        Scores = new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Legion = Person.Resting, Origin = new(rung, false, "a test"), Worn = new[] { new Item("club-" + id, "item.club", Rarity.Plain, 1, Array.Empty<string>()) },
    };

    static RunState Camp(params Person[] people) => Do(Purse.Gains(new RunState
    {
        Seed = 5, Named = people.Length, People = people.Prepend(new Person(RunState.HeroId, "H", "kin.root") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 } }).ToArray(),
    }.WithStack("foe.walker", 3), 5000) with { Spoils = new Spoils(new[] { new Item("spare", "item.club", Rarity.Plain, 1, Array.Empty<string>()) }) }, "drop.take", new { item = "spare" });

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static string No(RunState run, string command, object give) => G.Send(run, command, Give(give)).Refusal!;
    static FusionView View(RunState run) => (FusionView)G.Read(run, "fusion").Value!;

    [Fact]
    public void A_star_takes_people_of_the_same_rung_and_nobody_who_is_held()
    {
        var run = Camp(Someone("ann", "kin.plain"), Someone("ben", "kin.plain"), Someone("cid", "foe.walker"), Someone("dot", "foe.boar", Rung.Cultivated), Someone("eve", "kin.plain"));
        string Star(params string[] given) => No(run, "fusion.star", new { who = "ann", given });
        Assert.Contains("takes 2 people", Star("ben"));
        Assert.Contains("not of the same rung", Star("ben", "dot"));
        Assert.Contains("nobody to themselves", Star("ben", "ann"));
        run = Do(run, "person.lock", new { who = "ben" });
        Assert.Contains("held fast", Star("ben", "cid"));
        run = Do(run, "patron.name", new { who = "cid" });
        Assert.Contains("stands behind you", Star("eve", "cid"));
        run = Do(Do(run, "patron.name", new { who = "dot" }), "legion.station", new { who = "eve", marches = true });
        Assert.Contains("marches", Star("eve", "cid"));
        run = Do(Do(run, "person.lock", new { who = "ben" }), "legion.station", new { who = "eve", marches = false });

        int Hp(RunState r) => G.Rules.Stats(r.BuildOf(G.Rules, r.Find("ann")!)).MaxHp;
        var (hp, bag) = (Hp(run), run.Bag.Count);
        run = Do(run, "fusion.star", new { who = "ann", given = new[] { "ben", "cid" } });
        var ann = View(run).People.Single(p => p.Who == "ann");
        Assert.Equal((1, 3, bag + 2, 4), (ann.Stars, ann.Takes, run.Bag.Count, run.People.Count));
        Assert.Equal(new[] { "Ben", "Cid" }, ann.Given);
        Assert.Equal((int)Math.Round(hp * (1 + ann.Strength / 100), MidpointRounding.AwayFromZero), Hp(run));
    }

    [Fact]
    public void Whoever_has_every_star_rises_once()
    {
        var run = Camp(Enumerable.Range(0, 6).Select(n => Someone("p" + n, "foe.boar", Rung.Cultivated)).ToArray());
        Assert.Contains("all 2 stars", No(run, "fusion.rise", new { who = "p0" }));
        run = Do(Do(run, "fusion.star", new { who = "p0", given = new[] { "p1", "p2" } }), "fusion.star", new { who = "p0", given = new[] { "p3", "p4", "p5" } });
        Assert.Equal(("good.hide", 4, 0), View(run).People.Single().Rises!.Select(n => (n.Good, n.Needs, n.Have)).Single());
        Assert.Equal("Needs 4 more hide.", No(run, "fusion.rise", new { who = "p0" }));
        run = Do(run.Carrying(new Dictionary<string, int> { ["good.hide"] = 5 }), "fusion.rise", new { who = "p0" });
        Assert.Equal((Rung.Fused, 2, 1), (run.Find("p0")!.Origin!.Rarity, View(run).People.Single().Stars, run.Goods["good.hide"]));
        Assert.Null(View(run).People.Single().Rises);
    }

    [Fact]
    public void Two_make_a_third_with_the_trait_that_was_picked()
    {
        var run = Camp(Someone("ann", "kin.plain"), Someone("dot", "foe.boar", Rung.Cultivated), Someone("cid", "foe.walker"));
        // The book says who it takes once both are known, and what comes of it once it was made.
        Assert.Equal((null, 2, 2), View(run).Book.Select(b => (b.Makes, b.Of.Count(k => k is not null), b.Ready.Count)).Single());
        Assert.Contains("Nothing comes of", No(run, "fusion.make", new { first = "ann", second = "cid" }));
        var give = new { first = "dot", second = "ann", keep = new[] { "trait.still" } };
        var offer = (FusionOffer)G.Preview(run, "fusion.make", Give(give)).Value!;
        Assert.Equal((null, ("good.tusk", 2), true), (offer.Kind, offer.Needs.Select(n => (n.Good, n.Needs)).Single(), offer.Picks.Single(p => p.Trait == "trait.still").Picked));
        // Two people are enough; only what should be sure asks for more.
        Assert.Contains("2 more tusk", No(run, "fusion.make", give));
        Assert.Null(G.Send(run, "fusion.make", Give(new { first = "dot", second = "ann" })).Refusal);
        run = Do(run.Carrying(new Dictionary<string, int> { ["good.tusk"] = 2 }), "fusion.make", give);
        var made = run.People[^1];
        Assert.Equal(("foe.bird", "Dot", 1, Rung.Heirloom, "Dot and Ann"), (made.Species, made.Name, made.Level(C), made.Origin!.Rarity, made.Origin.From));
        Assert.Contains("trait.still", made.Traits);
        Assert.Equal((0, 3), (run.Goods.Count, run.People.Count));
        Assert.Equal(("foe.bird", 0), (View(run).Book.Single().Makes, View(run).Book.Single().Ready.Count));
        Assert.Equal(2, run.Bag.Count(i => i.Id.StartsWith("club-")));
    }
}
