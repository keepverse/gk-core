using Xunit;

namespace Keepverse.World.Tests;

/// <summary>What holds of the roads between the places of every tale.</summary>
public class WebTests
{
    static string Places(int count) => $"[{string.Join(",", Enumerable.Range(0, count).Select(n => n == 0 ? """{ "id": "p0", "land": "heath", "only": "-" }""" : $$"""{ "id": "p{{n}}", "name": "P", "text": "-", "only": "-"{{(n % 2 == 1 ? ", \"opens\": { \"land\": \"heath\", \"parts\": 2 }" : "")}} }"""))}]";

    [Theory]
    [InlineData(3, 3)]
    [InlineData(9, 13)]
    public void Every_place_has_a_road_with_water_and_the_great_one_is_shorter_than_the_way_round(int places, int roads)
    {
        var content = Small.With("[]", Places(places));
        var seen = new HashSet<string>();
        for (var seed = 1ul; seed <= 1000; seed++)
        {
            var web = Web.Of(content, seed).Roads;
            Assert.Equal(roads, web.Count);
            Assert.Equal(roads, web.Select(r => (r.A, r.B)).Distinct().Count());
            Assert.All(web, r => Assert.InRange(r.Days, r.Kind.Days.Least, r.Kind.Days.Most));
            var (wet, great) = (web.Where(r => r.Kind.Water).ToArray(), Assert.Single(web, r => r.Kind.Great));
            Assert.All(content.Places.All, p => Assert.True(Web.Days(wet, "p0", p.Id) < int.MaxValue));
            // Nobody has to find anything out to walk beside water between places that everybody knows.
            var known = content.Places.All.Where(p => p.Opens is null).Select(p => p.Id).ToHashSet();
            Assert.All(known, p => Assert.True(Web.Days(wet.Where(r => known.Contains(r.A) && known.Contains(r.B)).ToArray(), "p0", p) < int.MaxValue));
            Assert.All(content.Places.All, p => Assert.Contains(wet, r => r.A == p.Id || r.B == p.Id));
            Assert.InRange(Web.Days(web.Where(r => r != great).ToArray(), great.A, great.B), great.Days + 1, 99);
            seen.Add(string.Join(" ", web));
        }
        Assert.True(seen.Count > 5);
        Assert.Equal(Web.Of(content, 7).Roads, Web.Of(Small.With("[]", Places(places)), 7).Roads);
    }

    [Fact]
    public void Roads_that_cannot_hold_the_laws_are_refused()
    {
        string Refusal(string roads) => Assert.Throws<ContentException>(() => Small.With("[]", roads: roads)).Message;
        Assert.Contains("never shorter", Refusal(Small.Roads.Replace("[4, 5]", "[9, 9]")));
        Assert.Contains("it has no water", Refusal(Small.Roads.Replace("\"great\": true", "\"great\": true, \"water\": true")));
        Assert.Contains("none of them has water", Refusal(Small.Roads.Replace("\"water\": true, ", "")));
    }
}
