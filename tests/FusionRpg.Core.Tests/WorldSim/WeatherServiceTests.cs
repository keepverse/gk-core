using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-4b-2 parity with snapshot <c>services/game/ext/weather.service.ts</c>
/// (seasonAt, resolveWeatherPlace, fallbackWeatherFor, readGameWeather,
/// weatherPromptText, weatherSeedFor, proposeWeather, resolveWeatherProposalInSim)
/// and <c>resolveCombatWeather</c> from legacy weather.service.ts. Golden vectors from
/// snapshot TS under Node 25. Legacy random generator/shouldWeatherChange/inferBiome
/// are dropped (Math.random + prose heuristic), prose [weather:] tags DROP D11.
/// </summary>
public class WeatherServiceTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonObject Meta(string extra = "{}")
    {
        var obj = Obj(extra);
        if (!obj.ContainsKey("gameExtensions")) obj["gameExtensions"] = Obj("{\"W1\":{\"enabled\":true}}");
        return obj;
    }

    [Fact]
    public void Season_place_and_fallback_match_golden()
    {
        Assert.Equal(new string?[] { "spring", "spring", "summer", "winter", "spring", null, "winter", "summer" },
            new[]
            {
                WeatherService.SeasonAt(new JsonObject(), 1),
                WeatherService.SeasonAt(new JsonObject(), 90),
                WeatherService.SeasonAt(new JsonObject(), 91),
                WeatherService.SeasonAt(new JsonObject(), 360),
                WeatherService.SeasonAt(new JsonObject(), -5),
                WeatherService.SeasonAt(new JsonObject(), double.NaN),
                WeatherService.SeasonAt(Obj("{\"gameSeason\":\"winter\"}"), 5),
                WeatherService.SeasonAt(Obj("{\"gameSeason\":\"bogus\"}"), 95),
            }.ToArray());

        Assert.Equal(new[]
        {
            "", "p1", "town/s/3/4", "gate", "grid/5/6",
        }, new[]
        {
            WeatherService.ResolveWeatherPlace(new JsonObject()),
            WeatherService.ResolveWeatherPlace(Obj("{\"gameWorldPlaceId\":\"  p1 \",\"gameDungeonMap\":{\"id\":\"d\",\"at\":{\"x\":1,\"y\":2}}}")),
            WeatherService.ResolveWeatherPlace(Obj("{\"fieldSite\":\"x\",\"gameTownSpot\":{\"settlementId\":\"s\",\"at\":{\"x\":3,\"y\":4}}}")),
            WeatherService.ResolveWeatherPlace(Obj("{\"gameMap\":{\"partyPosition\":\"gate\"}}")),
            WeatherService.ResolveWeatherPlace(Obj("{\"gameMap\":{\"partyPosition\":{\"x\":5,\"y\":6}}}")),
        }.ToArray());

        (string, string, string?, double, double) Row(WeatherFallback f) => (f.PlaceId, f.Biome, f.Season, f.DayIndex, f.Slot);
        Assert.Equal(new (string, string, string?, double, double)[]
        {
            ("", "temperate", "spring", 1, 1),
            ("", "temperate", "spring", 3, 1),
            ("", "temperate", "spring", 1, 0),
            ("town/x", "urban", "spring", 1, 0),
            ("gate", "desert", "spring", 1, 3),
            ("", "temperate", "spring", 1, 0),
            ("", "temperate", "spring", 4, 0),
        }, new[]
        {
            WeatherService.FallbackWeatherFor(new JsonObject()),
            WeatherService.FallbackWeatherFor(Meta("{\"gameTime\":{\"day\":3,\"hour\":7,\"minute\":30}}")),
            WeatherService.FallbackWeatherFor(Meta("{\"gameTime\":{\"day\":3,\"hour\":7,\"minute\":30}}"), 1500),
            WeatherService.FallbackWeatherFor(Meta("{\"gameTime\":{\"day\":3,\"hour\":7,\"minute\":30}}"), 0, "town/x"),
            WeatherService.FallbackWeatherFor(Meta("{\"gameTime\":{\"day\":-2,\"hour\":23,\"minute\":59},\"gameClimate\":{\"defaultBiome\":\"arctic\",\"places\":[{\"placeId\":\"gate\",\"biome\":\"desert\",\"climateOffsetC\":3}]},\"gameMap\":{\"partyPosition\":\"gate\"}}")),
            WeatherService.FallbackWeatherFor(Meta("{\"gameTime\":{\"day\":3,\"hour\":7,\"minute\":30}}"), -100),
            WeatherService.FallbackWeatherFor(Meta("{\"gameTime\":{\"day\":3,\"hour\":7,\"minute\":30}}"), 1440 * 2 + 3000),
        }.Select(Row).ToArray());
    }

    [Fact]
    public void Read_weather_prompt_and_seed_match_golden()
    {
        Assert.Null(WeatherService.ReadGameWeather(new JsonObject()));
        var v2 = WeatherService.ReadGameWeather(Meta("{\"gameWeather\":{\"version\":2,\"type\":\"rain\",\"temperature\":11,\"biome\":\"coastal\",\"season\":\"autumn\",\"dayIndex\":2,\"slot\":1,\"placeId\":\"p\",\"seedCursor\":\"c\",\"migratedAt\":\"m\"}}"))!;
        Assert.Equal((2.0, "rain", 11.0, "breezy", "reduced", "coastal", "autumn", 2.0, 1, "p", "c", "m"),
            (v2.Version!.Value, v2.Type, v2.Temperature, v2.Wind, v2.Visibility, v2.Biome, v2.Season, v2.DayIndex, v2.Slot, v2.PlaceId, v2.SeedCursor, v2.MigratedAt));
        var legacy = WeatherService.ReadGameWeather(Meta("{\"gameWeather\":{\"type\":\"snow\",\"temperature\":1},\"gameTime\":{\"day\":5,\"hour\":12,\"minute\":0}}"), 1500)!;
        Assert.Equal((null, "snow", 1.0, "calm", "reduced", "temperate", "spring", 1.0, 0, "", "1:0:", (string?)null),
            (legacy.Version, legacy.Type, legacy.Temperature, legacy.Wind, legacy.Visibility, legacy.Biome, legacy.Season, legacy.DayIndex, legacy.Slot, legacy.PlaceId, legacy.SeedCursor, legacy.MigratedAt));
        Assert.Null(WeatherService.ReadGameWeather(Meta("{\"gameWeather\":{\"type\":\"bogus\",\"temperature\":1}}")));

        Assert.Equal("", WeatherService.WeatherPromptText(new JsonObject()));
        Assert.Equal("Day 2, spring, temperate, 10°C, rain, visibility reduced.",
            WeatherService.WeatherPromptText(Meta("{\"gameWeather\":{\"type\":\"rain\",\"temperature\":10},\"gameTime\":{\"day\":2,\"hour\":6,\"minute\":0}}")));
        Assert.Equal("Current weather: rain, 12",
            WeatherService.WeatherPromptText(Obj("{\"gameExtensions\":{\"W1\":{\"enabled\":false}}}"), Obj("{\"weather\":\"rain\",\"temperature\":12}")));
        Assert.Equal("Current weather: fog",
            WeatherService.WeatherPromptText(Obj("{\"gameExtensions\":{\"W1\":{\"enabled\":false}}}"), Obj("{\"weather\":\"fog\",\"temperature\":0}")));
        Assert.Equal("Current weather: clear",
            WeatherService.WeatherPromptText(new JsonObject(), Obj("{\"weather\":\"clear\"}")));
        Assert.Equal("", WeatherService.WeatherPromptText(Obj("{\"gameExtensions\":{\"W1\":{\"enabled\":false}}}"), new JsonObject()));

        Assert.Equal(new[] { 42.0, 7.0, 123.0, 3791553574.0, 2947848195.0, 87246190.0, 1509305654.0 }, new[]
        {
            WeatherService.WeatherSeedFor(Obj("{\"gameSim\":{\"seed\":42}}"), "c1"),
            WeatherService.WeatherSeedFor(Obj("{\"gameSim\":{\"seed\":null},\"gameWorld\":{\"seed\":7}}"), "c1"),
            WeatherService.WeatherSeedFor(Obj("{\"gameWorld\":{\"seed\":123.9}}"), "c1"),
            WeatherService.WeatherSeedFor(Obj("{\"gameId\":\"g1\",\"campaignId\":\"camp1\"}"), "c1"),
            WeatherService.WeatherSeedFor(Obj("{\"gameId\":\"g1\"}"), "c1"),
            WeatherService.WeatherSeedFor(new JsonObject(), "c1"),
            WeatherService.WeatherSeedFor(Obj("{\"gameSim\":{},\"gameWorld\":{\"seed\":\"x\"}}"), "c2"),
        }.ToArray());
    }

    [Fact]
    public void Propose_weather_matches_golden()
    {
        var p0 = WeatherService.ProposeWeather(
            Meta("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":4},\"gameSim\":{\"seed\":42}}"), "c",
            new WeatherProposalRouteInput(Type: "storm", SourceRef: Obj("{\"messageId\":\"m1\",\"swipeIndex\":0}")));
        Assert.True(p0.Accepted);
        var w0 = p0.Weather!;
        Assert.Equal((2.0, "storm", 12.0, "A violent storm rages overhead.", "windy", "poor", "temperate", "spring", 2.0, 0, "", "2:0:"),
            (w0.Version!.Value, w0.Type, w0.Temperature, w0.Description, w0.Wind, w0.Visibility, w0.Biome, w0.Season, w0.DayIndex, w0.Slot, w0.PlaceId, w0.SeedCursor));
        Assert.Equal(("ev:W1:2:0::weather.changed:proposal", 3064.0, "{\"messageId\":\"m1\",\"swipeIndex\":0}", (string?)null),
            (p0.Event!.EventId, p0.Event.AtMinute, p0.Event.SourceRef.ToJsonString(), p0.Event.Data.From));
        Assert.Equal((42u, 8.0, "weights"), (p0.Roll!.Seed, p0.Roll.Cursor, p0.Roll.Die));
        Assert.Equal(new[] { 142 }, p0.Roll.Results);

        var p1 = WeatherService.ProposeWeather(
            Meta("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":4},\"gameSim\":{\"seed\":42}}"), "c",
            new WeatherProposalRouteInput(Type: "storm", SourceRef: Obj("{\"messageId\":\" \",\"swipeIndex\":0}")));
        Assert.Equal((false, "no_evidence", "weather.no_evidence"), (p1.Accepted, p1.RefusalCode, p1.ReasonKey));

        var p2 = WeatherService.ProposeWeather(
            Meta("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":4},\"gameSim\":{\"seed\":7},\"gameClimate\":{\"places\":[{\"placeId\":\"p\",\"biome\":\"tropical\",\"climateOffsetC\":2}]}}"), "c",
            new WeatherProposalRouteInput(Type: "rain", Season: "summer", PlaceId: "p", AtMinute: 500, SourceRef: Obj("{\"messageId\":\"m\",\"swipeIndex\":2}")));
        Assert.True(p2.Accepted);
        var w2 = p2.Weather!;
        Assert.Equal(("rain", 41.0, "Raindrops patter against every surface.", "breezy", "reduced", "tropical", "summer", 1.0, 1, "p", "1:1:p"),
            (w2.Type, w2.Temperature, w2.Description, w2.Wind, w2.Visibility, w2.Biome, w2.Season, w2.DayIndex, w2.Slot, w2.PlaceId, w2.SeedCursor));
        Assert.Equal((500.0, "ev:W1:1:1:p:weather.changed:proposal"), (p2.Event!.AtMinute, p2.Event.EventId));
        Assert.Equal(new[] { 336 }, p2.Roll!.Results);
        Assert.Equal((7u, 5.0), (p2.Roll.Seed, p2.Roll.Cursor));

        Assert.Equal("bad_syntax", WeatherService.ProposeWeather(
            Meta("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":4},\"gameSim\":{\"seed\":7},\"gameWeather\":{\"version\":2,\"type\":\"fog\",\"temperature\":5}}"), "c",
            new WeatherProposalRouteInput(Type: "bogus", SourceRef: Obj("{\"messageId\":\"m\",\"swipeIndex\":2}"))).RefusalCode);
        Assert.Equal("bad_syntax", WeatherService.ProposeWeather(
            Meta("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":4},\"gameSim\":{\"seed\":7}}"), "c",
            new WeatherProposalRouteInput()).RefusalCode);
    }

    [Fact]
    public void In_sim_resolver_matches_golden()
    {
        var state = Obj("{\"time\":{\"day\":2,\"hour\":4,\"minute\":0},\"sim\":{\"seed\":42,\"serial\":5},\"extensions\":{\"gameExtensions\":{\"W1\":{\"enabled\":true}}}}");
        var ctx = new SimWeatherProposalContext(5, AtMinute: 77);
        Assert.Equal((false, "no_evidence"),
            (WeatherService.ResolveWeatherProposalInSim(Obj("{\"payload\":{\"tag\":{\"set\":\"storm\"}}}"), state, ctx, "chat1").Ok,
             WeatherService.ResolveWeatherProposalInSim(Obj("{\"payload\":{\"tag\":{\"set\":\"storm\"}}}"), state, ctx, "chat1").Code));
        Assert.Equal("bad_proposal", WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{\"tag\":{\"set\":\"storm\"}}}"),
            Obj("{\"time\":{\"day\":2,\"hour\":4,\"minute\":0},\"sim\":{\"seed\":42,\"serial\":5},\"extensions\":{}}"), ctx, "chat1").Code);
        Assert.Equal("temperature_not_allowed", WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{\"tag\":{\"set\":\"storm\",\"temperature\":null}}}"), state, ctx, "chat1").Code);
        Assert.Equal("temperature_not_allowed", WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{\"tag\":{\"set\":\"storm\",\"temperature\":0}}}"), state, ctx, "chat1").Code);
        Assert.Equal("temperature_not_allowed", WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{\"tag\":{\"set\":\"storm\",\"temperature\":\"5\"}}}"), state, ctx, "chat1").Code);

        var stateRegion = Obj("{\"time\":{\"day\":2,\"hour\":4,\"minute\":0},\"sim\":{\"seed\":42,\"serial\":5},\"extensions\":{\"gameExtensions\":{\"W1\":{\"enabled\":true}},\"w1RegionId\":\"reg-1\"}}");
        var r5 = WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{\"set\":\"sunny\",\"type\":\"storm\"}}"), stateRegion,
            new SimWeatherProposalContext(5, AtMinute: 77, SourceRef: Obj("{\"messageId\":\"mm\",\"swipeIndex\":1}"), ProposalSerial: 2), "chat1");
        Assert.Equal((false, "no_evidence"), (r5.Ok, r5.Code));

        var fullState = Obj("{\"time\":{\"day\":2,\"hour\":4,\"minute\":0},\"sim\":{\"seed\":42,\"serial\":5},\"placeId\":\"p9\",\"weather\":{\"version\":2,\"type\":\"fog\",\"temperature\":4},\"extensions\":{\"gameExtensions\":{\"W1\":{\"enabled\":true}},\"w1RegionId\":5}}");
        var r6 = WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{\"tag\":{\"type\":\"rain\",\"reason\":\"r\",\"season\":\"winter\",\"sourceRef\":{\"messageId\":\"m\",\"swipeIndex\":3}}}}"),
            fullState, new SimWeatherProposalContext(5, AtMinute: 0), "chat1");
        Assert.True(r6.Ok);
        Assert.Equal("{\"weather\":{\"version\":2,\"type\":\"rain\",\"temperature\":8,\"description\":\"A steady rain falls.\",\"wind\":\"breezy\",\"visibility\":\"reduced\",\"biome\":\"temperate\",\"season\":\"winter\",\"dayIndex\":1,\"slot\":0,\"placeId\":\"p9\",\"seedCursor\":\"1:0:p9\"}}",
            r6.State!.ToJsonString());
        Assert.Equal("{\"eventId\":\"ev:W1:1:0:p9:weather.changed:proposal\",\"kind\":\"weather.changed\",\"owner\":\"W1\",\"atMinute\":0,\"sourceRef\":{\"messageId\":\"m\",\"swipeIndex\":3},\"data\":{\"placeId\":\"p9\",\"from\":\"fog\",\"to\":\"rain\",\"dayIndex\":1,\"slot\":0,\"temperature\":8,\"wind\":\"breezy\",\"visibility\":\"reduced\",\"cause\":\"gm_proposal\"}}",
            r6.Events![0]!.ToJsonString());
        Assert.Equal("{\"rollId\":\"roll:5:W1:weather-proposal:1\",\"channel\":\"weather\",\"owner\":\"W1\",\"serial\":5,\"purpose\":\"weather-proposal:p9:1:0\",\"index\":1,\"seed\":42,\"die\":\"weights\",\"value\":673,\"raw\":{\"channel\":\"weather\",\"seed\":42,\"cursor\":4,\"die\":\"weights\",\"results\":[673]}}",
            r6.Rolls![0]!.ToJsonString());

        Assert.Equal("bad_syntax", WeatherService.ResolveWeatherProposalInSim(
            Obj("{\"payload\":{}}"), state, ctx, "chat1").Code);
    }

    [Fact]
    public void Combat_weather_resolution_matches_golden()
    {
        (double, string, string, string, string)? Row(WeatherCore.CombatWeather? c) =>
            c is null ? null : (c.Version, c.Type, c.Wind, c.Visibility, c.Exposure);
        Assert.Equal(new (double, string, string, string, string)?[]
        {
            null,
            (1, "rain", "breezy", "reduced", "unknown"),
            null,
            (1, "snow", "calm", "reduced", "sheltered"),
            (1, "snow", "calm", "reduced", "exposed"),
            (1, "storm", "gale", "poor", "exposed"),
            (1, "storm", "windy", "poor", "exposed"),
            (1, "fog", "calm", "poor", "unknown"),
            null,
            (1, "rain", "breezy", "reduced", "unknown"),
        }, new[]
        {
            WeatherCore.ResolveCombatWeather(null),
            WeatherCore.ResolveCombatWeather(JsonValue.Create("rain")),
            WeatherCore.ResolveCombatWeather(JsonValue.Create(" bogus ")),
            WeatherCore.ResolveCombatWeather(JsonValue.Create("Snow"), "dungeon"),
            WeatherCore.ResolveCombatWeather(JsonValue.Create("Snow"), " FOREST "),
            WeatherCore.ResolveCombatWeather(Obj("{\"type\":\"storm\",\"wind\":\"gale\",\"visibility\":\"poor\"}"), "plains"),
            WeatherCore.ResolveCombatWeather(Obj("{\"type\":\"storm\",\"wind\":\"bogus\",\"visibility\":5}"), "cave", "exposed"),
            WeatherCore.ResolveCombatWeather(Obj("{\"type\":\"fog\",\"wind\":\"windy\",\"visibility\":\"clear\"}")),
            WeatherCore.ResolveCombatWeather(new JsonArray(JsonValue.Create("rain"))),
            WeatherCore.ResolveCombatWeather(Obj("{\"type\":\"Rainy\",\"wind\":\"calm\",\"visibility\":\"reduced\"}"), null, "unknown"),
        }.Select(Row).ToArray());
    }
}
