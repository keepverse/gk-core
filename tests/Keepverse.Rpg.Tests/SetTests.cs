using System.Text.Json;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What is worn together from one species, with the real records.</summary>
public class SetTests
{
    static readonly SetPart Part = new();
    static readonly RpgContent C = RpgContent.Load(Pack.Folder, new Keepverse.Band.BandPart(), Part);
    static readonly Game G = new(C, () => 1, table => new SetPart(Part, table));
    static Item Made(string id) => new(id, $"base.{id}", Rarity.Wrought, 1, Array.Empty<string>());
    static RunState Start(params string[] worn) => new()
    {
        Seed = 5, Goods = new Dictionary<string, int> { ["good.boar-tusk"] = 9, ["good.boar-hide"] = 3 },
        People = new[] { new Person(RunState.HeroId, "H", "species.korrin") { Scores = C.Attributes.All.ToDictionary(a => a.Id, _ => 3), Worn = worn.Select(Made).ToArray() } },
    };
    static int Push(RunState run) => G.Rules.Stats(run.HeroBuild(G.Rules)).Ability("skill.boars-run").Push;
    static SetView Boar(RunState run) => ((IReadOnlyList<SetView>)G.Read(run, "sets").Value!).Single(s => s.Id == "set.boar");
    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);

    [Fact]
    public void Two_pieces_of_one_species_are_more_than_two_and_grow_with_what_it_gives()
    {
        var one = Start("tusk-ram", "coat");
        Assert.Equal((2, false, "Wear all of it first."), (Push(one), Boar(one).Whole, G.Send(one, "set.feed", Give(new { set = "set.boar" })).Refusal));
        // What is made of a piece counts as that piece.
        foreach (var coat in new[] { "bramble-coat", "bled-coat" }) Assert.Equal(3, Push(Start("tusk-ram", coat)));
        var fed = G.Send(Start("tusk-ram", "bramble-coat"), "set.feed", Give(new { set = "set.boar" })).Run!;
        Assert.Equal((4, 6, false), (Push(fed), fed.Goods["good.boar-tusk"], fed.Goods.ContainsKey("good.boar-hide")));
        // The next step costs twice as much, and the save keeps the one that was made.
        Assert.Equal(new[] { 6, 6 }, Boar(fed).Needs.Select(n => n.Needs));
        Assert.Equal("Needs 6 more Bramble Hide.", G.Send(fed, "set.feed", Give(new { set = "set.boar" })).Refusal);
        Assert.Equal(4, Push(G.Load(G.Save(fed))));
        Assert.Equal("The Boar's Own", C.NameOf("set.boar"));
    }
}
