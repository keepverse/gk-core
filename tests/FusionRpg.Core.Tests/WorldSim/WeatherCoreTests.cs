using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-4b-1 parity with snapshot <c>shared/features/ext/weather.ts</c> deterministic
/// weather core (tables, FNV+mulberry32 stream, weatherAt, slots, climate/biome resolution,
/// change detection, legacy/v2 normalization). Golden vectors executed from snapshot TS
/// under Node 25 (U3). Proposals/resolver and prose tags are outside this slice (D11).
/// </summary>
public class WeatherCoreTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonNode? N(string json) => JsonNode.Parse(json);
    static GameWeather WithoutCursor(GameWeather src) => new()
    {
        Version = src.Version, Type = src.Type, Temperature = src.Temperature, Description = src.Description,
        Wind = src.Wind, Visibility = src.Visibility, Biome = src.Biome, Season = src.Season,
        DayIndex = src.DayIndex, Slot = src.Slot, PlaceId = src.PlaceId, SeedCursor = null,
    };

    [Fact]
    public void Weather_type_and_biome_normalization_match_golden()
    {
        (string? Input, string? Result)[] typeCases =
        {
            ("Sunny", WeatherCore.NormalizeWeatherType(JsonValue.Create("Sunny"))),
            (" heavy-rain ", WeatherCore.NormalizeWeatherType(JsonValue.Create(" heavy-rain "))),
            ("  RAINY ", WeatherCore.NormalizeWeatherType(JsonValue.Create("  RAINY "))),
            ("stormy", WeatherCore.NormalizeWeatherType(JsonValue.Create("stormy"))),
            ("nope", WeatherCore.NormalizeWeatherType(JsonValue.Create("nope"))),
            ("", WeatherCore.NormalizeWeatherType(JsonValue.Create(""))),
            ("5", WeatherCore.NormalizeWeatherType(JsonValue.Create(5))),
            (null, WeatherCore.NormalizeWeatherType(null)),
        };
        Assert.Equal(new (string?, string?)[]
        {
            ("Sunny", "clear"), (" heavy-rain ", "heavy_rain"), ("  RAINY ", "rain"), ("stormy", "storm"),
            ("nope", null), ("", null), ("5", null), (null, null),
        }, typeCases);
        Assert.Null(WeatherCore.NormalizeWeatherType(JsonValue.Create("nope")));
        Assert.Null(WeatherCore.NormalizeWeatherType(JsonValue.Create("")));
        Assert.Null(WeatherCore.NormalizeWeatherType(JsonValue.Create(5)));

        Assert.Equal(new object?[]
        {
            true, false, false, "arctic", "temperate", true, false, "winter", "spring",
        }, new object?[]
        {
            WeatherCore.IsBiome(JsonValue.Create("temperate")),
            WeatherCore.IsBiome(JsonValue.Create("nope")),
            WeatherCore.IsBiome(JsonValue.Create(5)),
            WeatherCore.NormalizeBiome("arctic"),
            WeatherCore.NormalizeBiome("nope"),
            WeatherCore.IsSeason(JsonValue.Create("winter")),
            WeatherCore.IsSeason(JsonValue.Create("x")),
            WeatherCore.NormalizeSeason("winter"),
            WeatherCore.NormalizeSeason("x"),
        });
        Assert.Equal(120, WeatherCore.WeatherBlockMax);
        Assert.Equal(6, WeatherCore.TransitionWeight);
    }

    [Fact]
    public void Weather_at_positional_and_object_forms_match_golden()
    {
        (string Type, double Temp, string Desc, string Wind, string Vis, string Biome, string Season, double Day, int Slot, string Place, string Cursor) Row(GameWeather w) =>
            (w.Type, w.Temperature, w.Description ?? "", w.Wind, w.Visibility, w.Biome, w.Season, w.DayIndex, w.Slot, w.PlaceId, w.SeedCursor ?? "");
        var expected = new[]
        {
            ("fog", 12.0, "Mist swirls through the air, limiting sight.", "calm", "poor", "temperate", "spring", 0.0, 0, "gate", "0:0:gate"),
            ("rain", 23.0, "Raindrops patter against every surface.", "windy", "reduced", "temperate", "spring", 0.0, 1, "gate", "0:1:gate"),
            ("heavy_rain", 31.0, "Heavy rain pours down in sheets.", "windy", "reduced", "tropical", "summer", 3.0, 2, "port", "3:2:port"),
            ("overcast", -19.0, "A thick overcast covers everything.", "calm", "clear", "arctic", "winter", 10.0, 3, "ice", "10:3:ice"),
            ("heat_wave", 50.0, "The air shimmers with oppressive heat.", "breezy", "clear", "desert", "summer", 5.0, 0, "dune", "5:0:dune"),
            ("overcast", 7.0, "Grey clouds blanket the sky.", "breezy", "reduced", "mountain", "autumn", 0.0, 3, "", "0:3:"),
            ("fog", 13.0, "A thick fog clings to the ground.", "calm", "poor", "mountain", "autumn", 1.0, 1, "", "1:1:"),
            ("clear", 18.0, "A beautiful clear day.", "calm", "clear", "underground", "summer", 2.0, 3, "dungeon/x", "2:3:dungeon/x"),
            ("clear", 16.0, "The sky is bright and cloudless.", "breezy", "clear", "urban", "winter", 0.0, 0, "town/a", "0:0:town/a"),
            ("fog", 12.0, "Mist swirls through the air, limiting sight.", "calm", "poor", "temperate", "spring", 0.0, 0, "gate", "0:0:gate"),
            ("fog", 12.0, "Mist swirls through the air, limiting sight.", "calm", "poor", "temperate", "spring", 0.0, 0, "gate", "0:0:gate"),
            ("wind", 6.0, "Strong gusts whip through the area.", "windy", "reduced", "coastal", "winter", 2.0, 1, "village", "2:1:village"),
            ("clear", 45.0, "The sky is bright and cloudless.", "breezy", "clear", "tropical", "summer", 2.0, 1, "x", "2:1:x"),
        };
        var actual = new[]
        {
            Row(WeatherCore.WeatherAt(42, "temperate", "spring", 0, 0, "gate")),
            Row(WeatherCore.WeatherAt(42, "temperate", "spring", 0, 1, "gate")),
            Row(WeatherCore.WeatherAt(42, "tropical", "summer", 3, 2, "port", new WeatherAtOptions(2.9))),
            Row(WeatherCore.WeatherAt(-5, "arctic", "winter", 10, 3, "ice", new WeatherAtOptions(null, "snow"))),
            Row(WeatherCore.WeatherAt(123456789, "desert", "summer", 5, 0, "dune")),
            Row(WeatherCore.WeatherAt(7, "mountain", "autumn", -2, -1, "")),
            Row(WeatherCore.WeatherAt(7, "mountain", "autumn", 1.9, 5.9, "")),
            Row(WeatherCore.WeatherAt(9, "underground", "summer", 2, 3, "dungeon/x")),
            Row(WeatherCore.WeatherAt(double.NaN, "urban", "winter", 0, 0, "town/a", new WeatherAtOptions(null, "bogus"))),
            Row(WeatherCore.WeatherAt(42, "temperate", "spring", 0, 0, "gate", new WeatherAtOptions(null, "rain"))),
            Row(WeatherCore.WeatherAt(42, "temperate", "spring", 0, 0, "gate", new WeatherAtOptions(null, "blizzard"))),
            Row(WeatherCore.WeatherAt(new WeatherAtInput(42, Season: "winter", DayIndex: 2, Slot: 1, Place: new PlaceClimate("village", "coastal", -3.7)))),
            Row(WeatherCore.WeatherAt(new WeatherAtInput(42, Biome: "tropical", Season: "summer", DayIndex: 2, Slot: 1, PlaceId: "x", ClimateOffsetC: 1))),
        };
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void Slots_climate_biome_and_change_detection_match_golden()
    {
        Assert.Equal(new[] { 0, 0, 1, 1, 0, 0, 0, 0 },
            new[] { 0, 359.9, 360, 719, 1440, 1450, -5, double.NaN }.Select(WeatherCore.WeatherSlotOf).ToArray());
        Assert.Equal(new[] { new WeatherSlot(3, 0), new WeatherSlot(3, 1), new WeatherSlot(0, 3), new WeatherSlot(0, 0), new WeatherSlot(0, 0) },
            new[] { Obj("{\"day\":3,\"hour\":5,\"minute\":59}"), Obj("{\"day\":3,\"hour\":6,\"minute\":0}"), Obj("{\"day\":0,\"hour\":23,\"minute\":59}"), Obj("{\"day\":-2,\"hour\":-3,\"minute\":-4}"), new JsonObject() }
                .Select(WeatherCore.WeatherSlotOfObject).ToArray());

        var stringClimate = WeatherCore.NormalizeGameClimate(JsonValue.Create("x"));
        Assert.Equal((1.0, "temperate"), (stringClimate.Version, stringClimate.DefaultBiome));
        Assert.Empty(stringClimate.Places);
        Assert.Empty(WeatherCore.NormalizeGameClimate(null).Places);
        Assert.Empty(WeatherCore.NormalizeGameClimate(new JsonArray()).Places);
        var messy = WeatherCore.NormalizeGameClimate(Obj("""
        {"defaultBiome":"arctic","places":[
          {"placeId":" p1 ","biome":"desert","climateOffsetC":3.9},
          {"placeId":"p1","biome":"coastal","climateOffsetC":-2},
          {"placeId":"p2","biome":"bogus"},
          {"placeId":"p3","biome":"urban","climateOffsetC":"x"},
          {"placeId":"","biome":"urban"}, null
        ]}
        """));
        Assert.Equal((1.0, "arctic"), (messy.Version, messy.DefaultBiome));
        Assert.Equal(3, messy.Places.Count);
        Assert.Equal((" p1 ", "desert", 3.0), (messy.Places[0].PlaceId, messy.Places[0].Biome, messy.Places[0].ClimateOffsetC!.Value));
        Assert.Equal(("p1", "coastal", -2.0), (messy.Places[1].PlaceId, messy.Places[1].Biome, messy.Places[1].ClimateOffsetC!.Value));
        Assert.Equal(("p3", "urban", (double?)null), (messy.Places[2].PlaceId, messy.Places[2].Biome, messy.Places[2].ClimateOffsetC));
        Assert.Equal("temperate", WeatherCore.NormalizeGameClimate(Obj("{\"defaultBiome\":\"bogus\",\"places\":\"bad\"}")).DefaultBiome);

        var climate = Obj("{\"defaultBiome\":\"mountain\",\"places\":[{\"placeId\":\"p1\",\"biome\":\"desert\",\"climateOffsetC\":-4},{\"placeId\":\"p2\",\"biome\":\"coastal\"}]}");
        var resolutions = new[]
        {
            WeatherCore.ResolveBiomeForPlace("p1", climate),
            WeatherCore.ResolveBiomeForPlace("p2", climate),
            WeatherCore.ResolveBiomeForPlace("p3", climate),
            WeatherCore.ResolveBiomeForPlace("p3", climate, JsonValue.Create("arctic")),
            WeatherCore.ResolveBiomeForPlace("dungeon/abc", climate, JsonValue.Create("arctic")),
            WeatherCore.ResolveBiomeForPlace("town/abc"),
            WeatherCore.ResolveBiomeForPlace("other", null, JsonValue.Create("nope"), false),
            WeatherCore.ResolveBiomeForPlace("other"),
            WeatherCore.ResolveBiomeForPlace("p1", null), // explicit null climate still normalizes to default climate
        };
        Assert.Equal(new[]
        {
            new BiomeResolution("desert", "place"), new BiomeResolution("coastal", "place"),
            new BiomeResolution("mountain", "climate_default", "default_biome_used"),
            new BiomeResolution("arctic", "world"),
            new BiomeResolution("arctic", "world"), new BiomeResolution("urban", "placeId_convention"),
            new BiomeResolution("temperate", "fallback", "climate_missing_default_temperate"),
            new BiomeResolution("temperate", "fallback", "climate_missing_default_temperate"),
            new BiomeResolution("temperate", "climate_default", "default_biome_used"),
        }, resolutions);
        Assert.Equal("urban", WeatherCore.BiomeForPlace("town/x"));
        Assert.Equal(new[] { -4.0, 0.0, 0.0, 0.0, 2.0 }, new[]
        {
            WeatherCore.ClimateOffsetForPlace("p1", climate),
            WeatherCore.ClimateOffsetForPlace("p2", climate),
            WeatherCore.ClimateOffsetForPlace("nope", climate),
            WeatherCore.ClimateOffsetForPlace("p1"),
            WeatherCore.ClimateOffsetForPlace("p1", Obj("{\"defaultBiome\":\"x\",\"places\":[{\"placeId\":\"p1\",\"biome\":\"urban\",\"climateOffsetC\":2.9}]}")),
        }.ToArray());

        var cur = WeatherCore.WeatherAt(42, "temperate", "spring", 0, 1, "gate");
        var sameNext = new GameWeather
        {
            SeedCursor = "x:2:gate", Type = cur.Type, Temperature = cur.Temperature, Wind = cur.Wind, Visibility = cur.Visibility,
        };
        var changedWind = new GameWeather
        {
            SeedCursor = "x:2:gate", Type = cur.Type, Temperature = cur.Temperature,
            Wind = cur.Wind == "calm" ? "gale" : "calm", Visibility = cur.Visibility,
        };
        Assert.Equal(new[] { true, false, true, false, true, false, true, false, true, true },
            new[]
            {
                WeatherCore.ShouldChangeWeather(null, 1, new ShouldChangeWeatherContext(42, "gate", 0)),
                WeatherCore.ShouldChangeWeather(cur, 1, new ShouldChangeWeatherContext(42, "gate", 0)),
                WeatherCore.ShouldChangeWeather(cur, 2, new ShouldChangeWeatherContext(42, "gate", 0)),
                WeatherCore.ShouldChangeWeather(cur, 2, new ShouldChangeWeatherContext(42, "gate", 0, Next: sameNext)),
                WeatherCore.ShouldChangeWeather(cur, 2, new ShouldChangeWeatherContext(42, "gate", 0, Next: changedWind)),
                WeatherCore.ShouldChangeWeather(WithoutCursor(cur), 1, new ShouldChangeWeatherContext(42, "gate", 0)),
                WeatherCore.ShouldChangeWeather(WithoutCursor(cur), 2, new ShouldChangeWeatherContext(42, "gate", 0)),
                WeatherCore.ShouldChangeWeather(new GameWeather { Type = cur.Type, Temperature = cur.Temperature, Wind = cur.Wind, Visibility = cur.Visibility, DayIndex = 0, Slot = 0, PlaceId = "" }, 0, new ShouldChangeWeatherContext(42, "", 0)),
                WeatherCore.ShouldChangeWeather(cur, 2, new ShouldChangeWeatherContext(99, "gate", 0)),
                WeatherCore.ShouldChangeWeather(cur, 2, new ShouldChangeWeatherContext(99, "gate", 1, Biome: "desert", Season: "summer")),
            }.ToArray());
    }

    [Fact]
    public void Legacy_weather_flag_and_normalization_match_golden()
    {
        Assert.Equal(new[] { true, false, false, false, false, false, true },
            new[]
            {
                WeatherCore.IsLegacyGameWeather(Obj("{\"type\":\"rain\"}")),
                WeatherCore.IsLegacyGameWeather(Obj("{\"type\":\"rain\",\"version\":2}")),
                WeatherCore.IsLegacyGameWeather(Obj("{\"version\":1}")),
                WeatherCore.IsLegacyGameWeather(new JsonArray()),
                WeatherCore.IsLegacyGameWeather(null),
                WeatherCore.IsLegacyGameWeather(JsonValue.Create("x")),
                WeatherCore.IsLegacyGameWeather(Obj("{\"type\":\"rain\",\"version\":\"2\"}")),
            }.ToArray());

        var full = WeatherCore.NormalizeGameWeather(Obj("{\"version\":2,\"type\":\"Rain\",\"temperature\":12.6,\"description\":\"d\",\"wind\":\"gale\",\"visibility\":\"poor\",\"biome\":\"coastal\",\"season\":\"autumn\",\"dayIndex\":3.9,\"slot\":5.2,\"placeId\":\"p\",\"seedCursor\":\"c\",\"migratedAt\":\"m\"}"))!;
        Assert.Equal((2.0, "rain", 13.0, "d", "gale", "poor", "coastal", "autumn", 3.0, 1, "p", "c", "m"),
            (full.Version!.Value, full.Type, full.Temperature, full.Description, full.Wind, full.Visibility, full.Biome, full.Season, full.DayIndex, full.Slot, full.PlaceId, full.SeedCursor, full.MigratedAt));

        var v1 = WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"sunny\",\"temperature\":10}"))!;
        Assert.Equal((null, "clear", 10.0, "calm", "clear", "temperate", "spring", 0.0, 0, "", "0:0:", (string?)null),
            (v1.Version, v1.Type, v1.Temperature, v1.Wind, v1.Visibility, v1.Biome, v1.Season, v1.DayIndex, v1.Slot, v1.PlaceId, v1.SeedCursor, v1.MigratedAt));

        var fallback = new GameWeatherFallback("fp", "arctic", "winter", 4, 2);
        var v1Fallback = WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"sunny\",\"temperature\":10.4}"), fallback)!;
        Assert.Equal(("clear", 10.0, "arctic", "winter", 4.0, 2, "fp", "4:2:fp"), (v1Fallback.Type, v1Fallback.Temperature, v1Fallback.Biome, v1Fallback.Season, v1Fallback.DayIndex, v1Fallback.Slot, v1Fallback.PlaceId, v1Fallback.SeedCursor));

        var badFields = WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"rain\",\"temperature\":10,\"wind\":\"bad\",\"visibility\":\"bad\",\"biome\":\"bad\",\"season\":\"bad\",\"dayIndex\":-3,\"slot\":-1,\"placeId\":5,\"seedCursor\":\"\"}"), fallback)!;
        Assert.Equal(("breezy", "reduced", "arctic", "winter", 0.0, 3, "fp", "0:3:fp"), (badFields.Wind, badFields.Visibility, badFields.Biome, badFields.Season, badFields.DayIndex, badFields.Slot, badFields.PlaceId, badFields.SeedCursor));
        Assert.Null(badFields.Version);
        Assert.Null(badFields.Description);

        var stringVersion = WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"rain\",\"temperature\":10,\"version\":\"2\",\"migratedAt\":\"m\"}"))!;
        Assert.Null(stringVersion.Version);
        Assert.Null(stringVersion.MigratedAt);

        var emptyDescription = WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"rain\",\"temperature\":10,\"description\":\"\"}"))!;
        Assert.Equal("", emptyDescription.Description);

        Assert.Null(WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"nope\",\"temperature\":10}")));
        Assert.Null(WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"rain\",\"temperature\":\"10\"}")));
        Assert.Null(WeatherCore.NormalizeGameWeather(Obj("{\"type\":\"rain\",\"temperature\":1e999}")));
        Assert.Null(WeatherCore.NormalizeGameWeather(null));
        Assert.Null(WeatherCore.NormalizeGameWeather(new JsonArray()));
        Assert.Null(WeatherCore.NormalizeGameWeather(JsonValue.Create("x")));
        Assert.Null(WeatherCore.NormalizeGameWeather(Obj("{\"version\":2,\"type\":\"clear\",\"temperature\":1e999}"), fallback));
    }
}
