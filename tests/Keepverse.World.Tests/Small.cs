using System.Text.Json;

namespace Keepverse.World.Tests;

/// <summary>A land for tests: few records, easy numbers, and pages drawn by hand.</summary>
static class Small
{
    const string Places = """[ { "id": "heath", "land": "heath", "only": "-" }, { "id": "ford", "name": "Ford", "text": "-", "only": "-" }, { "id": "mill", "name": "Mill", "text": "-", "only": "-" } ]""";
    public const string Roads = """
        [ { "id": "lane", "name": "Lane", "text": "-", "only": "-", "days": [1, 3], "ground": "open", "water": true, "finds": 20 }, { "id": "track", "name": "Track", "text": "-", "only": "-", "days": [1, 2], "ground": "brush", "finds": 30 },
          { "id": "waste", "name": "Waste", "text": "-", "only": "-", "days": [4, 5], "ground": "ash", "finds": 0, "great": true } ]
        """;

    public static WorldContent With(string rules, string places = Places, string roads = Roads) => WorldContent.Parse(new Dictionary<string, string>
    {
        ["tuning"] = """
            { "effort": 6, "fight": 2, "sight": 3, "creepSight": 5, "creepCost": 2, "crouch": 1, "detour": 3, "fallBack": 2, "landmarks": 1, "signDays": 2, "harmGap": 4, "away": 3, "nearer": 1, "told": 30, "ridge": "stone", "stream": "water", "thicket": "brush", "gate": "thorn",
              "words": { "dry": { "least": 5, "most": 5 }, "wet": { "least": 2, "most": 2 }, "spare": { "some": 35 }, "ridges": { "mixed": 60 }, "gates": { "some": 40 }, "brush": { "some": 12 }, "water": { "some": 4 }, "stone": { "some": 3 } } }
            """,
        ["deeds"] = """
            [ { "id": "burn", "name": "Burn", "text": "-", "only": "-", "effort": 1, "from": ["fire"] }, { "id": "freeze", "name": "Freeze", "text": "-", "only": "-", "effort": 1, "from": ["frost"] },
              { "id": "cut", "name": "Cut", "text": "-", "only": "-", "effort": 10, "shared": true } ]
            """,
        ["grounds"] = """
            [ { "id": "open", "cost": 1, "sign": ".", "tracks": true }, { "id": "brush", "cost": 2, "hides": true, "sign": "b", "on": { "burn": "ember", "cut": "open" } },
              { "id": "water", "cost": 3, "sign": "~", "on": { "freeze": "ice" } }, { "id": "stone", "hides": true, "sign": "#" }, { "id": "thorn", "hides": true, "sign": "&", "on": { "burn": "ember", "cut": "open" } },
              { "id": "ember", "sign": "^", "after": { "days": 1, "to": "ash" }, "spreads": { "over": ["brush", "thorn"], "to": "ember", "chance": 100 } },
              { "id": "ash", "cost": 1, "sign": ",", "after": { "days": 3, "to": "brush" } }, { "id": "ice", "cost": 1, "sign": "=", "after": { "days": 2, "to": "water" } } ]
            """,
        ["things"] = """
            [ { "id": "bush", "name": "Bush", "text": "-", "only": "-", "start": "full", "states": {
                "full": { "name": "Full", "text": "-", "on": [{ "with": "hand", "to": "bare", "effort": 1, "gives": { "berry": 3 } }] },
                "bare": { "name": "Bare", "text": "-", "after": { "days": 2, "to": "full" } } } },
              { "id": "tree", "name": "Tree", "text": "-", "only": "-", "start": "tall", "states": { "tall": { "name": "Tall", "text": "-", "on": [{ "with": "hand", "to": "tall", "effort": 1, "sees": 8 }] } } },
              { "id": "dam", "name": "Dam", "text": "-", "only": "-", "start": "whole", "states": { "whole": { "name": "Whole", "text": "-", "on": [{ "with": "cut", "to": "gone", "lays": { "over": ["water"], "to": "open", "within": 2 } }] }, "gone": { "name": "Gone", "text": "-" } } },
              { "id": "cap", "name": "Cap", "text": "-", "only": "-", "start": "grown", "states": {
                "grown": { "name": "Grown", "text": "-", "on": [{ "with": "hand", "to": "cut", "effort": 1, "gives": { "cap": 1 } }], "finds": { "by": ["boar"], "within": 2, "chance": 30, "to": "eaten", "makes": "lucky", "leaves": { "cap": 2 } } },
                "eaten": { "name": "Eaten", "text": "-", "after": { "days": 3 } }, "cut": { "name": "Cut", "text": "-", "after": { "days": 1 } } } } ]
            """,
        ["rules"] = rules,
        ["lands"] = """
            [ { "id": "heath", "name": "Heath", "text": "-", "only": "-", "wide": 32, "high": 20, "zones": ["camp", "safe", "even", "bold", "bold"], "spare": "some", "ridges": "mixed", "gates": "some",
                "brush": "some", "water": "some", "stone": "some", "wild": [{ "what": "boar", "zone": 1 }, { "what": "boar", "zone": 2 }],
                "things": [{ "what": "bush", "zone": 1 }, { "what": "bush", "zone": 2 }, { "what": "bush", "zone": 3 }], "names": ["A", "B", "C", "D", "E", "F"] } ]
            """,
        ["places"] = places,
        ["roads"] = roads,
    });

    public static readonly WorldContent Content = With("[]");
    public static readonly Land Land = new(Content);
    public static readonly Forge Forge = new(Content, (_, _, draw) => new Dictionary<string, int> { [Marching.Bodies] = draw.Between((3, 9)) });

    /// <summary>A page out of its rows. 'C' is the camp, where the legion enters; 'W' a wild legion of four; 'T' a bush, 'L' a tree to climb, 'D' a dam, 'F' a fortune. All of them stand on open ground.</summary>
    public static World Draw(params string[] rows)
    {
        var (wide, all) = (rows[0].Length, string.Concat(rows));
        var pieces = all.Select((c, h) => c switch
        {
            'W' => new Piece($"wild-{h}", Kinds.Wild, "boar", h, new Dictionary<string, int> { [Marching.Bodies] = 4 }),
            'T' => new Piece($"bush-{h}", Kinds.Thing, "bush", h, new Dictionary<string, int>(), "full", 1),
            'L' => new Piece($"tree-{h}", Kinds.Thing, "tree", h, new Dictionary<string, int>(), "tall", 1),
            'F' => new Piece($"cap-{h}", Kinds.Thing, "cap", h, new Dictionary<string, int>(), "grown", 1),
            'D' => new Piece($"dam-{h}", Kinds.Thing, "dam", h, new Dictionary<string, int>(), "whole", 1),
            _ => null,
        }).OfType<Piece>().ToArray();
        var page = new Page("heath", 0, 7, rows.Select(r => new string(r.Select(c => "CWTLDF".Contains(c) ? '.' : c).ToArray())).ToArray(), rows.Select(_ => new string('a', wide)).ToArray(),
            new[] { new Zone("A", 0, "camp", all.IndexOf('C')) }, all.IndexOf('C'));
        return Enter(new(page, 1, new Dictionary<int, Laid>(), pieces, new Memory(new int[all.Length], new Dictionary<int, string>(), Array.Empty<Sighting>(), Array.Empty<int>()), Array.Empty<Done>()));
    }

    public static World Enter(World w) => Land.Enter(w, new("us", Kinds.Legion, "legion", 0, new Dictionary<string, int> { [Marching.Effort] = 6, [Marching.Day] = 6, [Marching.Bodies] = 5, ["burn"] = 1 }), "enter");

    public static string Text(World w) => JsonSerializer.Serialize(w);
    public static Piece Us(World w) => w.Find("us")!;
}
