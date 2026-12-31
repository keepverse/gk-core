using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using FusionRpg.Core.Actions;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-5b-1 parity with snapshot simulation-travel map/quote/usage helpers
/// and nativePlace/nativeLegs. Golden vectors from snapshot TS under Node 25
/// (action-stamp internals stubbed to isolate checkTravelQuote branch logic).
/// </summary>
public class TravelRoutingTests
{
    static readonly string ValidateExpected = "[null,null,{\"status\":400,\"body\":{\"error\":\"No such cell on this map.\",\"code\":\"unknown_cell\"}},{\"status\":400,\"body\":{\"error\":\"Cells must be adjacent.\",\"code\":\"not_adjacent\"}},null,{\"status\":400,\"body\":{\"error\":\"The party is not on that map.\",\"code\":\"map_mismatch\"}},{\"status\":400,\"body\":{\"error\":\"Invalid position for this map.\",\"code\":\"bad_position\"}},null,null,null,{\"status\":400,\"body\":{\"error\":\"No such node on this map.\",\"code\":\"unknown_node\"}},{\"status\":400,\"body\":{\"error\":\"Invalid position for this map.\",\"code\":\"bad_position\"}},null,{\"status\":400,\"body\":{\"error\":\"The party is not on that map.\",\"code\":\"map_mismatch\"}},{\"status\":400,\"body\":{\"error\":\"No such cell on this map.\",\"code\":\"unknown_cell\"}},{\"status\":400,\"body\":{\"error\":\"Cells must be adjacent.\",\"code\":\"not_adjacent\"}},{\"status\":400,\"body\":{\"error\":\"Invalid position for this map.\",\"code\":\"bad_position\"}},{\"status\":400,\"body\":{\"error\":\"No such cell on this map.\",\"code\":\"unknown_cell\"}},null]";
    static readonly string QuoteExpected = "[{\"res\":null,\"body\":{}},{\"res\":null,\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"stale_revision\",\"message\":\"A complete quote is required\"},\"body\":{\"quoteId\":\"q\"}},{\"res\":{\"ok\":false,\"code\":\"conflict\",\"message\":\"Finish the current trip first\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"conflict\",\"message\":\"Travel unavailable\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"conflict\",\"message\":\"Travel unavailable\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"stale_revision\",\"message\":\"A complete quote is required\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"conflict\",\"message\":\"Travel unavailable\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"conflict\",\"message\":\"Travel unavailable\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"stale_revision\",\"message\":\"A complete quote is required\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"conflict\",\"message\":\"Travel unavailable\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"stale_revision\",\"message\":\"A complete quote is required\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"stale_revision\",\"message\":\"A complete quote is required\"},\"body\":{}},{\"res\":{\"ok\":false,\"code\":\"stale_revision\",\"message\":\"A complete quote is required\"},\"body\":{\"quoteId\":\"q\"}}]";
    static readonly string UsesExpected = "[false,true,true,true,true,false]";
    static readonly string PlaceExpected = "[{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p3\"},{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p9\"},{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p3\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"local\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"local\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"wid\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"walkto\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"pp\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"spaced\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"local\"},{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"local\"}]";
    static readonly string LegsExpected = "[{\"from\":{\"kind\":\"place\",\"place\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p3\"}},\"to\":{\"kind\":\"place\",\"place\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p4\"}},\"edgeId\":\"p3->p4:road\",\"minutes\":1728},{\"from\":{\"kind\":\"place\",\"place\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p4\"}},\"to\":{\"kind\":\"place\",\"place\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p9\"}},\"edgeId\":\"p4->p9:trail\",\"minutes\":480},{\"from\":{\"kind\":\"place\",\"place\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p9\"}},\"to\":{\"kind\":\"place\",\"place\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p3\"}},\"edgeId\":\"p9->p3:river\",\"minutes\":0}]";
    static readonly string LegsEmptyExpected = "[[],[{\"from\":{\"kind\":\"place\",\"place\":{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"a\"}},\"to\":{\"kind\":\"place\",\"place\":{\"worldId\":\"native\",\"regionId\":\"local\",\"placeId\":\"local\"}},\"edgeId\":\"a->local:x\",\"minutes\":3600}]]";
    static JsonNode? Cl(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static string Ser(JsonNode? n) => n is null ? "null" : n.ToJsonString();
    static JsonNode? Refusal(RouteRefusalResult? r) => r is null ? null : new JsonObject { ["status"] = r.Status, ["body"] = Cl(r.Body) };

    [Fact]
    public void Travel_routing_map_step_quote_usage_place_and_legs_match_golden()
    {
        var grid = JsonNode.Parse("{\"id\":\" g1 \",\"name\":\"Grid Name\",\"type\":\"grid\",\"partyPosition\":{\"x\":1,\"y\":1},\"cells\":[{\"x\":0,\"y\":1},{\"x\":1,\"y\":1},{\"x\":2,\"y\":1},{\"x\":1,\"y\":2},{}]}")!.AsObject();
        var node = JsonNode.Parse("{\"name\":\"My Node Map!\",\"type\":\"node\",\"partyPosition\":\"b\",\"nodes\":[{\"id\":\"a\"},{\"id\":\"b\"},{\"id\":\"c\"}],\"edges\":[{\"from\":\"a\",\"to\":\"b\"},{\"from\":\"c\",\"to\":\"b\"}]}")!.AsObject();
        JsonObject M(string json) => JsonNode.Parse(json)!.AsObject();
        JsonNode? J(string json) => JsonNode.Parse(json);
        var validate = new JsonArray(
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("{\"x\":2,\"y\":1}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("{\"x\":0,\"y\":1}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("{\"x\":9,\"y\":9}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("{\"x\":1,\"y\":1}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("{\"x\":2,\"y\":1}"), "g1")),
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("{\"x\":2,\"y\":1}"), "wrong")),
            Refusal(TravelRoutingCore.ValidateMapStep(grid, J("\"bad\""))),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("\"a\""))),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("\"c\""))),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("\"b\""))),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("\"z\""))),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("{\"x\":1}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("\"a\""), "my-node-map")),
            Refusal(TravelRoutingCore.ValidateMapStep(node, J("\"a\""), "map-1")),
            Refusal(TravelRoutingCore.ValidateMapStep(M("{\"type\":\"grid\",\"cells\":[],\"partyPosition\":null}"), J("{\"x\":1,\"y\":1}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(M("{\"type\":\"grid\",\"cells\":[{\"x\":1,\"y\":1}],\"partyPosition\":{\"x\":1,\"y\":1}}"), J("{\"x\":1,\"y\":1}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(M("{\"type\":\"other\"}"), J("\"a\""))),
            Refusal(TravelRoutingCore.ValidateMapStep(M("{\"type\":\"grid\",\"name\":\"\",\"cells\":[],\"partyPosition\":null}"), J("{\"x\":1,\"y\":0}"))),
            Refusal(TravelRoutingCore.ValidateMapStep(M("{\"type\":\"node\",\"nodes\":[{\"id\":\"n\"}],\"partyPosition\":null}"), J("\"n\""))));
        Assert.True(Matches(ValidateExpected, validate), "validate: " + Ser(validate));

        var quote = new JsonArray();
        JsonObject TQ(string bodyJson, string metaJson, string key = "map.walk:x", double minutes = 30)
        {
            var body = M(bodyJson);
            var meta = M(metaJson);
            var res = TravelRoutingCore.CheckTravelQuote(body, "chat", meta, minutes, key);
            return new JsonObject { ["res"] = Cl(res), ["body"] = body };
        }
        quote.Add(TQ("{}", "{}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":false}}"));
        quote.Add(TQ("{\"quoteId\":\"q\"}", "{\"gameExtensions\":{\"SIM2\":false}}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"OPEN_WORLD\":true},\"gameTransitStop\":{\"at\":1}}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameSituation\":{}}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameDefeat\":true}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameActiveState\":\"travel_rest\"}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameActiveState\":\"combat\"}"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameDungeonMap\":{\"id\":\"d\"}}", "overworld.walk:x"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameDungeonMap\":{\"id\":\"d\"}}", "map.walk:dungeon"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameWorldRegions\":{\"current\":{}}}", "overworld.walk:main"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true},\"gameWorldRegions\":{\"current\":{}}}", "map.walk:town"));
        quote.Add(TQ("{}", "{\"gameExtensions\":{\"SIM2\":true}}"));
        quote.Add(TQ("{\"quoteId\":\"q\"}", "{\"gameExtensions\":{\"SIM2\":true}}"));
        Assert.True(Matches(QuoteExpected, quote), "quote: " + Ser(quote));

        var uses = new JsonArray(
            TravelRoutingCore.UsesSimulationTravel(new JsonObject(), new JsonObject()),
            TravelRoutingCore.UsesSimulationTravel(M("{\"gameExtensions\":{\"SIM2\":true}}"), new JsonObject()),
            TravelRoutingCore.UsesSimulationTravel(M("{\"gameExtensions\":{\"F1\":{\"enabled\":true}}}"), new JsonObject()),
            TravelRoutingCore.UsesSimulationTravel(new JsonObject(), M("{\"quoteId\":\"q\"}")),
            TravelRoutingCore.UsesSimulationTravel(new JsonObject(), M("{\"requestId\":\"r\"}")),
            TravelRoutingCore.UsesSimulationTravel(M("{\"gameExtensions\":{\"SIM2\":false}}"), M("{\"quoteId\":\"\",\"requestId\":\"\"}")));
        Assert.True(Matches(UsesExpected, uses), "uses: " + Ser(uses));

        var mp = M("{\"gameCampaignId\":\"camp-9\",\"gameWorldRegions\":{\"current\":{\"worldId\":\"w1\",\"regionId\":\"r2\",\"placeId\":\"p3\"}},\"gameWorldPlaceId\":\"direct\",\"herePlaceId\":\"here\"}");
        var place = new JsonArray(
            TravelRoutingCore.NativePlace(mp),
            TravelRoutingCore.NativePlace(mp, "p9"),
            TravelRoutingCore.NativePlace(mp, ""),
            TravelRoutingCore.NativePlace(new JsonObject()),
            TravelRoutingCore.NativePlace(M("{\"gameCampaignId\":\"\",\"gameWorldRegions\":{\"current\":{}}}")),
            TravelRoutingCore.NativePlace(M("{\"gameWorldHere\":{\"id\":\"wid\"}}")),
            TravelRoutingCore.NativePlace(M("{\"gameWorldWalk\":{\"to\":\"walkto\"}}")),
            TravelRoutingCore.NativePlace(M("{\"gameWorld\":{\"partyPlaceId\":\"pp\"}}")),
            TravelRoutingCore.NativePlace(M("{\"gameWorldPlaceId\":\"  spaced  \"}")),
            TravelRoutingCore.NativePlace(M("{\"herePlaceId\":\"\"}")),
            TravelRoutingCore.NativePlace(M("{\"gameWorldRegions\":{\"current\":{\"placeId\":\"\"}},\"gameCampaignId\":0}")));
        Assert.True(Matches(PlaceExpected, place), "place: " + Ser(place));

        var route = M("{\"path\":[\"p3\",\"p4\",\"p9\"],\"legs\":[{\"way\":\"road\",\"days\":1.2},{\"way\":\"trail\",\"days\":0.333333},{\"way\":\"river\",\"days\":0}]}");
        var legs = TravelRoutingCore.NativeLegs(mp, route);
        Assert.True(Matches(LegsExpected, legs), "legs: " + Ser(legs));
        var legsEmpty = new JsonArray(
            TravelRoutingCore.NativeLegs(new JsonObject(), M("{\"path\":[],\"legs\":[]}")),
            TravelRoutingCore.NativeLegs(new JsonObject(), M("{\"path\":[\"a\"],\"legs\":[{\"way\":\"x\",\"days\":2.5}]}")));
        Assert.True(Matches(LegsEmptyExpected, legsEmpty), "legsEmpty: " + Ser(legsEmpty));
    }
}
