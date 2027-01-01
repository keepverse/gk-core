using Xunit;

namespace Keepverse.World.Tests;

public class ChronicleTests
{
    static readonly FactKind Fight = new("fight", new[] { "rounds", "left" }, new[] { "result" })
    {
        Streak = "result", Records = new FactKind.Record[] { new("longest", "rounds", true), new("narrowest", "left", false, When: "won") },
    };

    static Chronicle Add(Chronicle c, string key, string result, int rounds, int left, string foe = "boar", string knownTo = Chronicle.Everyone) =>
        c.Write(Fight, key, 1, "ford", new[] { "wren", foe }, new Dictionary<string, int> { ["rounds"] = rounds, ["left"] = left }, new Dictionary<string, string> { ["result"] = result }, new[] { knownTo });

    [Fact]
    public void A_cause_leaves_one_fact_however_often_it_is_sent()
    {
        var c = Add(Add(new(), "a", "won", 4, 50), "a", "lost", 9, 0);
        Assert.Equal((1, "won"), (Assert.Single(c.Facts).Number, c.Facts[0].Words["result"]));
    }

    [Fact]
    public void What_is_worth_telling_is_known_when_it_is_written()
    {
        var c = Add(Add(Add(new(), "a", "won", 4, 50), "b", "won", 6, 80), "c", "won", 5, 20);
        Assert.Equal(new[] { "first" }, c.Facts[0].Notable);
        Assert.Equal(new[] { "longest" }, c.Facts[1].Notable);
        Assert.Equal(new[] { "narrowest", "won-3" }, c.Facts[2].Notable);
        // Someone new is a first time again; a loss is never the narrowest win and ends the row.
        Assert.Equal(new[] { "first" }, Add(c, "d", "lost", 3, 0, "wyrm").Facts[3].Notable);
    }

    [Fact]
    public void Nobody_reads_what_they_could_not_know()
    {
        var c = Add(Add(new(), "a", "won", 4, 50), "b", "won", 4, 50, knownTo: "wren");
        Assert.Equal(2, c.Read(knownTo: "wren").Count());
        Assert.Equal(new[] { "a" }, c.Read(knownTo: "stranger").Select(f => f.Key));
        Assert.Equal(new[] { "b" }, c.Read(since: 1, about: "boar", place: "ford", kinds: new[] { "fight" }).Select(f => f.Key));
        Assert.Empty(c.Read(about: "wyrm"));
    }

    [Fact]
    public void A_fact_has_all_its_kind_is_made_of()
    {
        Assert.Throws<ArgumentException>(() => new Chronicle().Write(Fight, "a", 1, "ford", new[] { "wren" }, new Dictionary<string, int> { ["rounds"] = 1 }, new Dictionary<string, string> { ["result"] = "won" }, Array.Empty<string>()));
        Assert.Throws<ArgumentException>(() => new Chronicle().Write(Fight, "a", 1, "ford", Array.Empty<string>(), new Dictionary<string, int> { ["rounds"] = 1, ["left"] = 1 }, new Dictionary<string, string> { ["result"] = "won" }, Array.Empty<string>()));
    }
}
