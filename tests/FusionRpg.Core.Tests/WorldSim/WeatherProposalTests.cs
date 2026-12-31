using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-4b-2 parity with snapshot weather proposal surface: weatherProposalRoll,
/// resolveWeatherProposal, applyWeatherProposal and formatWeatherUpdate. Prose
/// <c>[weather:]</c> tag parsing (parseWeatherTags) is DROPPED per D11 — weather intent
/// arrives as structured gateway proposals. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class WeatherProposalTests
{
    static JsonNode? P(string json) => JsonNode.Parse(json);

    static WeatherCore.WeatherProposalContext Ctx(double seed, string? biome = "temperate", string? season = "spring",
        double dayIndex = 2, double slot = 1, string? placeId = "gate", GameWeather? current = null,
        double? climateOffsetC = null, bool? hasValidSourceRef = null, double? rollThreshold = null,
        double? atMinute = null, JsonNode? sourceRef = null) =>
        new(seed, biome, season, dayIndex, slot, placeId, current, climateOffsetC, hasValidSourceRef, rollThreshold, atMinute, sourceRef);

    [Fact]
    public void Proposal_roll_matches_golden()
    {
        var r0 = WeatherCore.WeatherProposalRoll(42, "gate", 2, 1, "temperate", "spring");
        Assert.Equal(("weather", 42u, 9.0, "weights"), (r0.Channel, r0.Seed, r0.Cursor, r0.Die));
        Assert.Equal(new[] { 70 }, r0.Results);

        var r1 = WeatherCore.WeatherProposalRoll(0, "", 0, 0, "arctic", "winter");
        Assert.Equal((0u, 0.0), (r1.Seed, r1.Cursor));
        Assert.Equal(new[] { 29 }, r1.Results);

        var r2 = WeatherCore.WeatherProposalRoll(double.NaN, "x", -1, 5, "bogus", "bogus");
        Assert.Equal((0u, 1.0), (r2.Seed, r2.Cursor));
        Assert.Equal(new[] { 617 }, r2.Results);
        Assert.Equal(0.85, WeatherCore.WeatherProposalRollThreshold);
    }

    [Fact]
    public void Resolve_proposal_syntax_temperature_evidence_and_forced_weather_match_golden()
    {
        Assert.Equal("bad_syntax", WeatherCore.ResolveWeatherProposal(null, Ctx(42)).Code);
        Assert.Equal("bad_syntax", WeatherCore.ResolveWeatherProposal(P("[]"), Ctx(42)).Code);
        Assert.Equal("bad_syntax", WeatherCore.ResolveWeatherProposal(P("\"x\""), Ctx(42)).Code);
        Assert.Equal("temperature_not_allowed", WeatherCore.ResolveWeatherProposal(P("{\"temperature\":null}"), Ctx(42)).Code);
        Assert.Equal("temperature_not_allowed", WeatherCore.ResolveWeatherProposal(P("{\"temperature\":20,\"set\":\"storm\"}"), Ctx(42)).Code);

        // Seed 42 rollUnit is 0.07 (< 0.85 threshold): no evidence refuses, threshold 0 allows.
        var refused = WeatherCore.ResolveWeatherProposal(P("{\"set\":\"Sunny\"}"), Ctx(42));
        Assert.Equal((false, "no_evidence"), (refused.Ok, refused.Code));
        var acceptedByRoll = WeatherCore.ResolveWeatherProposal(P("{\"set\":\"Sunny\"}"), Ctx(42, rollThreshold: 0));
        Assert.True(acceptedByRoll.Ok);
        Assert.Equal("gm_proposal", acceptedByRoll.Cause);
        Assert.Equal(0.07, acceptedByRoll.RollUnit);
        Assert.Equal(("weather", 42u, 9.0, "weights"), (acceptedByRoll.Roll!.Channel, acceptedByRoll.Roll.Seed, acceptedByRoll.Roll.Cursor, acceptedByRoll.Roll.Die));
        Assert.Equal(new[] { 70 }, acceptedByRoll.Roll.Results);
        var w = acceptedByRoll.Weather!;
        Assert.Equal(("clear", 13.0, "Clear skies stretch overhead.", "calm", "clear", "temperate", "spring", 2.0, 1, "gate", "2:1:gate", 2.0),
            (w.Type, w.Temperature, w.Description, w.Wind, w.Visibility, w.Biome, w.Season, w.DayIndex, w.Slot, w.PlaceId, w.SeedCursor, w.Version!.Value));

        Assert.Equal("no_evidence", WeatherCore.ResolveWeatherProposal(P("{\"set\":\"Sunny\"}"), Ctx(42, rollThreshold: 1)).Code);

        var typeFallback = WeatherCore.ResolveWeatherProposal(P("{\"type\":\"Rainy\"}"), Ctx(42, hasValidSourceRef: true));
        Assert.True(typeFallback.Ok);
        Assert.Equal((0.07, "rain", 9.0, "breezy", "reduced"), (typeFallback.RollUnit, typeFallback.Weather!.Type, typeFallback.Weather.Temperature, typeFallback.Weather.Wind, typeFallback.Weather.Visibility));

        var setNullFallsBack = WeatherCore.ResolveWeatherProposal(P("{\"set\":null,\"type\":\"snow\"}"), Ctx(42, hasValidSourceRef: true));
        Assert.Equal(("snow", 6.0, "calm", "reduced"), (setNullFallsBack.Weather!.Type, setNullFallsBack.Weather.Temperature, setNullFallsBack.Weather.Wind, setNullFallsBack.Weather.Visibility));
        Assert.Equal("bad_syntax", WeatherCore.ResolveWeatherProposal(P("{\"set\":\"bogus\"}"), Ctx(42, hasValidSourceRef: true)).Code);

        var falseFlagStillThreshold = WeatherCore.ResolveWeatherProposal(P("{\"set\":\"rain\"}"), Ctx(42, hasValidSourceRef: false, rollThreshold: 0));
        Assert.True(falseFlagStillThreshold.Ok);
        Assert.Equal(9.0, falseFlagStillThreshold.Weather!.Temperature);

        var sourceEdge = WeatherCore.ResolveWeatherProposal(P("{\"set\":\"rain\",\"sourceRef\":{\"messageId\":\" m1 \",\"swipeIndex\":1}}"), Ctx(42, rollThreshold: 1));
        Assert.True(sourceEdge.Ok);
        Assert.Equal(9.0, sourceEdge.Weather!.Temperature);

        Assert.Equal("no_evidence", WeatherCore.ResolveWeatherProposal(P("{\"set\":\"rain\",\"sourceRef\":{\"messageId\":\" \",\"swipeIndex\":1}}"), Ctx(42, rollThreshold: 1)).Code);
        Assert.Equal("no_evidence", WeatherCore.ResolveWeatherProposal(P("{\"set\":\"rain\",\"sourceRef\":{\"messageId\":\"m\",\"swipeIndex\":\"1\"}}"), Ctx(42, rollThreshold: 1)).Code);
        Assert.Equal("no_evidence", WeatherCore.ResolveWeatherProposal(P("{\"set\":\"rain\",\"sourceRef\":[]}"), Ctx(42, rollThreshold: 1)).Code);

        var underground = WeatherCore.ResolveWeatherProposal(P("{\"set\":\"storm\"}"), Ctx(7, biome: "underground", season: "winter", dayIndex: 3, slot: 2,
            placeId: "dungeon/a", current: new GameWeather { Type = "rain" }, climateOffsetC: 99, hasValidSourceRef: true));
        Assert.True(underground.Ok);
        Assert.Equal((0.928, "clear", 18.0, "A beautiful clear day.", "breezy", "clear", "underground", "winter", 3.0, 2, "dungeon/a", "3:2:dungeon/a"),
            (underground.RollUnit, underground.Weather!.Type, underground.Weather.Temperature, underground.Weather.Description, underground.Weather.Wind, underground.Weather.Visibility, underground.Weather.Biome, underground.Weather.Season, underground.Weather.DayIndex, underground.Weather.Slot, underground.Weather.PlaceId, underground.Weather.SeedCursor));
        Assert.Equal(14.0, underground.Roll!.Cursor);

        // NaN threshold falls back to 0.85; seed 7 roll 0.891 passes without evidence; negative day/slot normalize.
        var nanThreshold = WeatherCore.ResolveWeatherProposal(P("{\"set\":\"rain\"}"), Ctx(7, biome: "bogus", season: "bogus", dayIndex: -2, slot: -1, placeId: "gate",
            hasValidSourceRef: false, rollThreshold: double.NaN));
        Assert.True(nanThreshold.Ok);
        Assert.Equal((0.891, "rain", 4.0, "Raindrops patter against every surface.", "breezy", "reduced", "temperate", "spring", 0.0, 3, "0:3:gate"),
            (nanThreshold.RollUnit, nanThreshold.Weather!.Type, nanThreshold.Weather.Temperature, nanThreshold.Weather.Description, nanThreshold.Weather.Wind, nanThreshold.Weather.Visibility, nanThreshold.Weather.Biome, nanThreshold.Weather.Season, nanThreshold.Weather.DayIndex, nanThreshold.Weather.Slot, nanThreshold.Weather.SeedCursor));
        Assert.Equal(3.0, nanThreshold.Roll!.Cursor);
    }

    [Fact]
    public void Apply_proposal_event_source_at_minute_and_refusals_match_golden()
    {
        var a0 = WeatherCore.ApplyWeatherProposal(null, P("{\"set\":\"storm\"}"), Ctx(42, hasValidSourceRef: true, atMinute: 123));
        Assert.True(a0.Accepted);
        Assert.Equal(("storm", 8.0, "Thunder rumbles as lightning splits the sky.", "windy", "poor"), (a0.Weather!.Type, a0.Weather.Temperature, a0.Weather.Description, a0.Weather.Wind, a0.Weather.Visibility));
        var e0 = a0.Event!;
        Assert.Equal(("ev:W1:2:1:gate:weather.changed:proposal", "weather.changed", "W1", 123.0),
            (e0.EventId, e0.Kind, e0.Owner, e0.AtMinute));
        Assert.Equal("{\"owner\":\"W1\",\"revision\":1}", e0.SourceRef.ToJsonString());
        Assert.Equal(("gate", (string?)null, "storm", 2.0, 1, 8.0, "windy", "poor", "gm_proposal"),
            (e0.Data.PlaceId, e0.Data.From, e0.Data.To, e0.Data.DayIndex, e0.Data.Slot, e0.Data.Temperature, e0.Data.Wind, e0.Data.Visibility, e0.Data.Cause));
        Assert.Equal(new[] { 70 }, a0.Roll!.Results);

        var a1 = WeatherCore.ApplyWeatherProposal(new GameWeather { Type = "rain" }, P("{\"set\":\"storm\",\"sourceRef\":{\"messageId\":\"m2\",\"swipeIndex\":0}}"),
            Ctx(42, hasValidSourceRef: true, sourceRef: P("{\"owner\":\"custom\",\"revision\":9}")));
        Assert.True(a1.Accepted);
        Assert.Equal(3240.0, a1.Event!.AtMinute);
        Assert.Equal("{\"owner\":\"custom\",\"revision\":9}", a1.Event.SourceRef.ToJsonString());
        Assert.Equal("rain", a1.Event.Data.From);
        Assert.Equal("storm", a1.Event.Data.To);

        var a2 = WeatherCore.ApplyWeatherProposal(new GameWeather { Type = "rain" }, P("{\"set\":\"snow\"}"), Ctx(42, hasValidSourceRef: true));
        Assert.True(a2.Accepted);
        Assert.Equal(("snow", 6.0, "rain", 3240.0, "{\"owner\":\"W1\",\"revision\":1}"),
            (a2.Weather!.Type, a2.Weather.Temperature, a2.Event!.Data.From, a2.Event.AtMinute, a2.Event.SourceRef.ToJsonString()));

        var a3 = WeatherCore.ApplyWeatherProposal(new GameWeather { Type = "rain" }, P("{\"temperature\":5,\"set\":\"snow\"}"), Ctx(42, hasValidSourceRef: true));
        Assert.Equal((false, "temperature_not_allowed", "weather.temperature_not_allowed"), (a3.Accepted, a3.RefusalCode, a3.ReasonKey));

        var a4 = WeatherCore.ApplyWeatherProposal(null, P("{\"set\":\"bogus\"}"), Ctx(42, hasValidSourceRef: true));
        Assert.Equal((false, "bad_syntax", "weather.bad_syntax"), (a4.Accepted, a4.RefusalCode, a4.ReasonKey));

        var a5 = WeatherCore.ApplyWeatherProposal(null, P("{\"set\":\"sunny\"}"), Ctx(42, rollThreshold: 1));
        Assert.Equal((false, "no_evidence", "weather.no_evidence"), (a5.Accepted, a5.RefusalCode, a5.ReasonKey));
    }

    [Fact]
    public void Format_weather_update_caps_and_defaults_match_golden()
    {
        Assert.Equal("", WeatherCore.FormatWeatherUpdate((JsonNode?)null));
        Assert.Equal("", WeatherCore.FormatWeatherUpdate(P("{}")));
        Assert.Equal("", WeatherCore.FormatWeatherUpdate(P("{\"type\":5}")));
        Assert.Equal("Day 0, spring, temperate, 0°C, , visibility clear.", WeatherCore.FormatWeatherUpdate(P("{\"type\":\"\"}")));
        Assert.Equal("Day 3, winter, arctic, -7°C, rain, visibility poor.",
            WeatherCore.FormatWeatherUpdate(P("{\"type\":\"rain\",\"dayIndex\":3,\"season\":\"winter\",\"biome\":\"arctic\",\"temperature\":-7,\"visibility\":\"poor\"}")));
        Assert.Equal("Day 0, spring, temperate, 0°C, clear, visibility clear.", WeatherCore.FormatWeatherUpdate(P("{\"type\":\"clear\",\"dayIndex\":0,\"temperature\":0}")));

        var reduced = "{\"type\":\"rain\",\"dayIndex\":1,\"season\":\"summer\",\"biome\":\"tropical\",\"temperature\":31.5,\"visibility\":\"reduced\"}";
        Assert.Equal("Day 1, summer, tropical, 31.5…", WeatherCore.FormatWeatherUpdate(P(reduced), 30));
        Assert.Equal("Day 1, su…", WeatherCore.FormatWeatherUpdate(P(reduced), 10));
        Assert.Equal("D", WeatherCore.FormatWeatherUpdate(P(reduced), 1));
        Assert.Equal("", WeatherCore.FormatWeatherUpdate(P(reduced), 0));
        Assert.Equal("Day 1, summer, tropical, 31.5°C, rain, visibility reduced.", WeatherCore.FormatWeatherUpdate(P(reduced), double.NaN));
        Assert.Equal("Day 0, spring, temperate, 0°C, clear, visibility clear.", WeatherCore.FormatWeatherUpdate(P("{\"type\":\"clear\"}"), 500));

        // Typed overload emits the same line from GameWeather.
        Assert.Equal("Day 0, spring, temperate, 23°C, rain, visibility reduced.",
            WeatherCore.FormatWeatherUpdate(WeatherCore.WeatherAt(42, "temperate", "spring", 0, 1, "gate")));
        Assert.Equal("", WeatherCore.FormatWeatherUpdate((GameWeather?)null));
        Assert.Equal(120, WeatherCore.WeatherBlockMax);
    }
}
