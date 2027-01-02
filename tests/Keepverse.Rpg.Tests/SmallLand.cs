using Keepverse.World;

namespace Keepverse.Rpg.Tests;

/// <summary>A small land in the words of the small pack, for every test that walks.</summary>
static class SmallLand
{
    public static readonly WorldContent World = WorldContent.Parse(new Dictionary<string, string>
    {
        ["tuning"] = """
            { "effort": 12, "fight": 4, "sight": 4, "creepSight": 6, "creepCost": 2, "crouch": 1, "detour": 6, "fallBack": 3, "landmarks": 1, "signDays": 4, "harmGap": 8, "away": 3, "nearer": 1, "told": 30, "ridge": "ground.rock", "stream": "ground.lake", "thicket": "ground.grass", "gate": "ground.coal",
              "words": { "dry": { "least": 4, "most": 8 }, "wet": { "least": 2, "most": 4 }, "eager": { "joins": 0, "leaves": 100, "flees": 0, "attacks": 0, "asks": 10 }, "open": { "joins": 0, "leaves": 100, "flees": 0, "attacks": 0, "asks": 10 }, "wary": { "joins": 0, "leaves": 0, "flees": 100, "attacks": 0, "asks": 10 }, "hostile": { "joins": 0, "leaves": 0, "flees": 0, "attacks": 100, "asks": 10 },
                "strength": { "near": 15, "far": 40 }, "notice": { "base": 2, "bodies": 8, "most": 6, "creeps": 2 }, "spare": { "some": 35 }, "ridges": { "mixed": 60 }, "gates": { "some": 30 }, "brush": { "some": 12 }, "water": { "some": 4 }, "stone": { "some": 3 } } }
            """,
        ["deeds"] = """
            [ { "id": "deed.cut", "name": "cut", "text": "-", "only": "-", "effort": 8, "shared": true }, { "id": "deed.dig", "name": "dig", "text": "-", "only": "-", "effort": 8, "shared": true } ]
            """,
        ["grounds"] = """
            [ { "id": "ground.bare", "cost": 2, "sign": ".", "tracks": true, "on": { "deed.dig": "ground.hole" } }, { "id": "ground.hole", "cost": 2, "sign": "o", "holds": true }, { "id": "ground.grass", "cost": 3, "hides": true, "sign": "g" }, { "id": "ground.lake", "cost": 6, "sign": "~" }, { "id": "ground.rock", "hides": true, "sign": "#" }, { "id": "ground.coal", "hides": true, "sign": "&", "on": { "deed.cut": "ground.bare" }, "gives": { "deed.cut": { "good.tusk": 4 } } } ]
            """,
        ["things"] = """
            [ { "id": "thing.heap", "name": "heap", "text": "-", "only": "-", "start": "full", "states": {
                "full": { "name": "full", "text": "-", "on": [{ "with": "hand", "to": "bare", "effort": 1, "gives": { "good.tusk": 2 } }] }, "bare": { "name": "bare", "text": "-" } } },
              { "id": "thing.luck", "name": "luck", "text": "-", "only": "-", "start": "whole", "states": {
                "whole": { "name": "whole", "text": "-", "on": [{ "with": "hand", "to": "gone", "effort": 1, "gives": { "good.charm": 1 } }], "finds": { "by": ["foe.boar"], "within": 1, "chance": 10, "to": "gone", "makes": "trait.frail", "leaves": { "good.charm": 3 } } },
                "gone": { "name": "gone", "text": "-", "after": { "days": 1 } } } } ]
            """,
        ["rules"] = "[]",
        ["lands"] = """
            [ { "id": "land.small", "name": "small", "text": "-", "only": "-", "wide": 32, "high": 20, "zones": ["camp", "only", "only", "only"], "spare": "some", "ridges": "mixed", "gates": "some", "brush": "some", "water": "some", "stone": "some",
                "wild": [{ "what": "foe.boar", "zone": 1 }], "things": [{ "what": "thing.heap", "zone": 1 }, { "what": "thing.heap", "zone": 2 }], "names": ["A", "B", "C", "D"] },
              { "id": "land.far", "name": "far", "text": "-", "only": "-", "wide": 32, "high": 20, "zones": ["camp", "only", "only", "only"], "spare": "some", "ridges": "mixed", "gates": "some", "brush": "some", "water": "some", "stone": "some",
                "wild": [{ "what": "foe.boar", "zone": 1 }], "things": [{ "what": "thing.heap", "zone": 1 }, { "what": "thing.heap", "zone": 2 }], "names": ["K", "L", "M", "N"] } ]
            """,
        ["places"] = """
            [ { "id": "place.small", "land": "land.small", "only": "-" }, { "id": "place.far", "land": "land.far", "only": "-", "opens": { "land": "land.small", "parts": 2 } }, { "id": "place.keep", "name": "keep", "text": "-", "only": "-", "kitchen": 30, "peddler": true } ]
            """,
        ["roads"] = """
            [ { "id": "road.dale", "name": "dale", "text": "-", "only": "-", "days": [2, 3], "ground": "ground.grass", "water": true, "finds": 50 }, { "id": "road.waste", "name": "waste", "text": "-", "only": "-", "days": [4, 4], "ground": "ground.bare", "finds": 0, "great": true } ]
            """,
    });
}
