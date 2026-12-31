using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed class GameWeather
{
    public double? Version { get; set; }
    public string Type { get; set; } = "clear";
    public double Temperature { get; set; }
    public string? Description { get; set; }
    public string Wind { get; set; } = "calm";
    public string Visibility { get; set; } = "clear";
    public string Biome { get; set; } = "temperate";
    public string Season { get; set; } = "spring";
    public double DayIndex { get; set; }
    public int Slot { get; set; }
    public string PlaceId { get; set; } = "";
    public string? SeedCursor { get; set; }
    public string? MigratedAt { get; set; }
}

public sealed record PlaceClimate(string PlaceId, string Biome, double? ClimateOffsetC);

public sealed record GameClimateModel(double Version, string DefaultBiome, IReadOnlyList<PlaceClimate> Places);

public sealed record BiomeResolution(string Biome, string Source, string? Warning = null);

public sealed record WeatherSlot(int DayIndex, int Slot);

public sealed record WeatherAtInput(
    double Seed,
    string? Biome = null,
    string? Season = null,
    double DayIndex = 0,
    double Slot = 0,
    string? PlaceId = null,
    PlaceClimate? Place = null,
    string? PrevType = null,
    double? ClimateOffsetC = null,
    string? Cause = null);

public sealed record WeatherAtOptions(double? ClimateOffsetC = null, string? PrevType = null);

public sealed record GameWeatherFallback(string? PlaceId = null, string? Biome = null, string? Season = null, double? DayIndex = null, double? Slot = null);

public sealed record ShouldChangeWeatherContext(
    double Seed,
    string PlaceId,
    double DayIndex,
    string? Cause = null,
    string? Biome = null,
    string? Season = null,
    double? ClimateOffsetC = null,
    GameWeather? Next = null);

/// <summary>
/// W1 weather pure deterministic core from snapshot <c>shared/features/ext/weather.ts</c>
/// (W8 T8.3-4b-1, U3): the weather is a pure function of seed + place + season + dayIndex
/// + slot (no I/O, no Math.random, no Date.now). Prose <c>[weather:]</c> tag parser and
/// proposal resolver stay outside this slice (D11 prose tags DROP; proposals in 4b-2).
/// </summary>
public static class WeatherCore
{
    public const int WeatherBlockMax = 120;

    public static readonly IReadOnlyList<string> WeatherTypes = new[]
    {
        "clear", "cloudy", "overcast", "rain", "heavy_rain", "storm", "snow", "blizzard", "fog", "wind",
        "hail", "sandstorm", "heat_wave",
    };

    public static readonly IReadOnlyList<string> Biomes = new[]
    {
        "temperate", "tropical", "arctic", "desert", "mountain", "coastal", "underground", "urban",
    };

    public static readonly IReadOnlyList<string> Seasons = new[] { "spring", "summer", "autumn", "winter" };
    static readonly string[] WindValues = { "calm", "breezy", "windy", "gale" };
    static readonly string[] VisibilityValues = { "clear", "reduced", "poor" };

    static readonly IReadOnlyDictionary<string, string> TypeAliases = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["rainy"] = "rain", ["snowy"] = "snow", ["windy"] = "wind", ["stormy"] = "storm", ["foggy"] = "fog", ["sunny"] = "clear",
    };

    static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Type, double Weight)>> BiomeWeather =
        new Dictionary<string, IReadOnlyList<(string, double)>>(StringComparer.Ordinal)
        {
            ["temperate"] = P(("clear", 30), ("cloudy", 25), ("overcast", 15), ("rain", 15), ("fog", 5), ("wind", 5), ("storm", 3), ("snow", 2)),
            ["tropical"] = P(("clear", 25), ("cloudy", 20), ("rain", 25), ("heavy_rain", 15), ("storm", 10), ("fog", 3), ("heat_wave", 2)),
            ["arctic"] = P(("clear", 10), ("cloudy", 15), ("overcast", 15), ("snow", 25), ("blizzard", 15), ("fog", 10), ("wind", 10)),
            ["desert"] = P(("clear", 40), ("heat_wave", 20), ("sandstorm", 15), ("wind", 15), ("cloudy", 10)),
            ["mountain"] = P(("clear", 20), ("cloudy", 20), ("overcast", 15), ("wind", 15), ("fog", 10), ("snow", 10), ("storm", 5), ("blizzard", 5)),
            ["coastal"] = P(("clear", 25), ("cloudy", 20), ("fog", 15), ("wind", 15), ("rain", 10), ("storm", 10), ("overcast", 5)),
            ["underground"] = P(("clear", 100)),
            ["urban"] = P(("clear", 25), ("cloudy", 25), ("overcast", 15), ("rain", 15), ("fog", 10), ("wind", 5), ("storm", 5)),
        };

    static IReadOnlyList<(string, double)> P(params (string, double)[] pairs) => pairs;

    static readonly IReadOnlyDictionary<string, IReadOnlyList<(string Type, double Mod)>> SeasonModifiers =
        new Dictionary<string, IReadOnlyList<(string, double)>>(StringComparer.Ordinal)
        {
            ["spring"] = P(("rain", 10), ("fog", 5), ("clear", -5)),
            ["summer"] = P(("clear", 15), ("heat_wave", 5), ("storm", 5), ("snow", -15), ("blizzard", -15)),
            ["autumn"] = P(("overcast", 10), ("fog", 10), ("wind", 5), ("rain", 5), ("clear", -10)),
            ["winter"] = P(("snow", 15), ("blizzard", 5), ("fog", 5), ("clear", -10), ("rain", -5), ("heat_wave", -10)),
        };

    static readonly IReadOnlyDictionary<string, (double Min, double Max)> BaseTemp =
        new Dictionary<string, (double, double)>(StringComparer.Ordinal)
        {
            ["temperate"] = (5, 28), ["tropical"] = (22, 38), ["arctic"] = (-30, 5), ["desert"] = (15, 50),
            ["mountain"] = (-10, 18), ["coastal"] = (10, 30), ["underground"] = (12, 18), ["urban"] = (8, 32),
        };

    static readonly IReadOnlyDictionary<string, string[]> Descriptions = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["clear"] = new[] { "Clear skies stretch overhead.", "The sky is bright and cloudless.", "A beautiful clear day." },
        ["cloudy"] = new[] { "Scattered clouds drift across the sky.", "A partly cloudy sky hangs above." },
        ["overcast"] = new[] { "Grey clouds blanket the sky.", "A thick overcast covers everything." },
        ["rain"] = new[] { "A steady rain falls.", "Raindrops patter against every surface." },
        ["heavy_rain"] = new[] { "Heavy rain pours down in sheets.", "A torrential downpour drenches everything." },
        ["storm"] = new[] { "Thunder rumbles as lightning splits the sky.", "A violent storm rages overhead." },
        ["snow"] = new[] { "Gentle snowflakes drift down.", "A light snowfall dusts the ground." },
        ["blizzard"] = new[] { "A howling blizzard reduces visibility to nothing.", "Wind-driven snow blinds everything." },
        ["fog"] = new[] { "A thick fog clings to the ground.", "Mist swirls through the air, limiting sight." },
        ["wind"] = new[] { "Strong gusts whip through the area.", "The wind howls relentlessly." },
        ["hail"] = new[] { "Pellets of ice clatter from the sky.", "Hailstones bounce off every surface." },
        ["sandstorm"] = new[] { "Sand swirls in blinding clouds.", "A choking sandstorm obscures everything." },
        ["heat_wave"] = new[] { "The air shimmers with oppressive heat.", "A relentless heat wave bakes the land." },
    };

    static readonly IReadOnlyDictionary<string, string[]> WeatherWind = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["clear"] = new[] { "calm", "breezy" }, ["cloudy"] = new[] { "calm", "breezy" }, ["overcast"] = new[] { "calm", "breezy" },
        ["rain"] = new[] { "breezy", "windy" }, ["heavy_rain"] = new[] { "windy", "gale" }, ["storm"] = new[] { "windy", "gale" },
        ["snow"] = new[] { "calm", "breezy", "windy" }, ["blizzard"] = new[] { "gale" }, ["fog"] = new[] { "calm" },
        ["wind"] = new[] { "windy", "gale" }, ["hail"] = new[] { "windy", "gale" }, ["sandstorm"] = new[] { "gale" },
        ["heat_wave"] = new[] { "calm", "breezy" },
    };

    static readonly IReadOnlyDictionary<string, string[]> WeatherVisibility = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["clear"] = new[] { "clear" }, ["cloudy"] = new[] { "clear" }, ["overcast"] = new[] { "clear", "reduced" },
        ["rain"] = new[] { "reduced" }, ["heavy_rain"] = new[] { "reduced", "poor" }, ["storm"] = new[] { "poor" },
        ["snow"] = new[] { "reduced" }, ["blizzard"] = new[] { "poor" }, ["fog"] = new[] { "poor" },
        ["wind"] = new[] { "clear", "reduced" }, ["hail"] = new[] { "reduced" }, ["sandstorm"] = new[] { "poor" },
        ["heat_wave"] = new[] { "clear", "reduced" },
    };

    static readonly IReadOnlyDictionary<string, double> SeasonTempMod = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["spring"] = 0, ["summer"] = 5, ["autumn"] = -3, ["winter"] = -10,
    };

    static readonly IReadOnlyDictionary<string, double> WeatherTempMod = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["clear"] = 2, ["heat_wave"] = 8, ["storm"] = -3, ["snow"] = -5, ["blizzard"] = -10, ["rain"] = -2, ["fog"] = -1,
    };

    public const double TransitionWeight = 6;

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static double JsTrunc(double value) => Math.Truncate(value);

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    static uint NormalizeSeed(double seed) =>
        double.IsFinite(seed) ? ToUint32(Math.Abs(JsTrunc(seed))) : 0;

    static uint ToUint32(double value)
    {
        var abs = Math.Abs(JsTrunc(value));
        return (uint)(abs % 4294967296.0);
    }

    static uint IntOrUint(double? value, uint fallback) =>
        value is double v && double.IsFinite(v) ? unchecked((uint)JsTrunc(v)) : fallback;

    static bool IsBiome(string? value) => value is not null && Biomes.Contains(value);
    static bool IsSeason(string? value) => value is not null && Seasons.Contains(value);

    public static bool IsBiome(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) && IsBiome(s);
    public static bool IsSeason(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) && IsSeason(s);

    public static string NormalizeBiome(string? value) => IsBiome(value) ? value! : "temperate";
    public static string NormalizeSeason(string? value) => IsSeason(value) ? value! : "spring";

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    static double IntOr(double? value, double fallback) =>
        value is double v && double.IsFinite(v) ? JsTrunc(v) : fallback;

    static double IntOr(JsonNode? value, double fallback) => IntOr(Num(value), fallback);

    static int NormalizeSlot(double? value)
    {
        var slot = IntOr(value, 0) % 4;
        return slot < 0 ? (int)(slot + 4) : (int)slot;
    }

    static int NormalizeSlot(JsonNode? value) => NormalizeSlot(Num(value));

    static string JsStringOf(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    public static string? NormalizeWeatherType(JsonNode? value) => value is JsonValue v && v.TryGetValue<string>(out var s) ? NormalizeWeatherType(s) : null;

    public static string? NormalizeWeatherType(string? value)
    {
        if (value is null) return null;
        var key = System.Text.RegularExpressions.Regex.Replace(value.Trim().ToLowerInvariant(), "[ -]+", "_");
        if (WeatherTypes.Contains(key)) return key;
        return TypeAliases.TryGetValue(key, out var alias) ? alias : null;
    }

    /// <summary>FNV-1a label hash followed by mulberry32 (kernel stream intent, no global RNG).</summary>
    static Func<double> Stream(double seed, params object?[] labels)
    {
        var parts = new List<string> { NormalizeSeed(seed).ToString(CultureInfo.InvariantCulture) };
        foreach (var label in labels)
            parts.Add(label switch
            {
                null => "",
                double d => JsNum(d),
                bool b => b ? "true" : "false",
                _ => label.ToString() ?? "",
            });
        uint state = SimHash.String(string.Join("|", parts));
        return () =>
        {
            unchecked
            {
                state += 0x6d2b79f5;
                uint t = (state ^ (state >> 15)) * (1u | state);
                t = (t + (t ^ (t >> 7)) * (61u | t)) ^ t;
                return (t ^ (t >> 14)) / 4294967296.0;
            }
        };
    }

    static string WeightedType(string biome, string season, string? prevType, double unit)
    {
        var order = new List<string>();
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (type, weight) in BiomeWeather[biome])
        {
            order.Add(type);
            weights[type] = weight;
        }
        foreach (var (type, mod) in SeasonModifiers[season])
            if (weights.ContainsKey(type)) weights[type] = Math.Max(0, weights[type] + mod);
        if (prevType is not null && weights.ContainsKey(prevType) && weights[prevType] > 0)
            weights[prevType] += TransitionWeight;
        var entries = order.Where(type => weights[type] > 0).Select(type => (Type: type, Weight: weights[type])).ToList();
        if (entries.Count == 0) return "clear";
        var total = entries.Sum(e => e.Weight);
        var roll = Math.Max(0, Math.Min(0.999999999, unit)) * total;
        foreach (var (type, weight) in entries)
        {
            roll -= weight;
            if (roll < 0) return type;
        }
        return entries[^1].Type;
    }

    static T Pick<T>(IReadOnlyList<T> values, double unit)
    {
        var index = Math.Min(values.Count - 1, Math.Max(0, (int)Math.Floor(unit * values.Count)));
        return values[index];
    }

    static GameWeather WeatherFor(double seed, string? biomeInput, string? seasonInput, double dayIndexInput,
        double slotInput, string? placeIdInput, double offsetC, string? prevType, string? forcedType = null)
    {
        var biome = NormalizeBiome(biomeInput);
        var season = NormalizeSeason(seasonInput);
        var dayIndex = Math.Max(0, IntOr((double?)dayIndexInput, 0));
        var slot = NormalizeSlot(slotInput);
        var placeId = placeIdInput ?? "";
        var cursor = $"{JsNum(dayIndex)}:{slot}:{placeId}";
        var rng = Stream(seed, "weather", placeId, dayIndex, slot);
        var typeUnit = rng();
        var tempUnit = rng();
        var windUnit = rng();
        var visUnit = rng();
        var descUnit = rng();

        var prev = !string.IsNullOrEmpty(prevType) ? NormalizeWeatherType(prevType) : null;
        var type = WeightedType(biome, season, prev, typeUnit);
        if (!string.IsNullOrEmpty(forcedType)) type = forcedType!;
        if (biome == "underground") type = "clear";

        var (minT, maxT) = BaseTemp[biome];
        var offset = double.IsFinite(offsetC) ? JsTrunc(offsetC) : 0;
        var temperature = JsRound(minT + tempUnit * (maxT - minT) + SeasonTempMod[season]
            + (WeatherTempMod.TryGetValue(type, out var wtm) ? wtm : 0) + offset);
        if (biome == "underground") temperature = Math.Max(12, Math.Min(18, temperature));

        var wind = Pick(WeatherWind.TryGetValue(type, out var winds) ? winds : new[] { "calm" }, windUnit);
        var visibility = Pick(WeatherVisibility.TryGetValue(type, out var vis) ? vis : new[] { "clear" }, visUnit);
        var description = Pick(Descriptions.TryGetValue(type, out var descs) ? descs : Descriptions["clear"], descUnit);

        return new GameWeather
        {
            Version = 2,
            Type = type,
            Temperature = temperature,
            Description = description,
            Wind = wind,
            Visibility = visibility,
            Biome = biome,
            Season = season,
            DayIndex = dayIndex,
            Slot = slot,
            PlaceId = placeId,
            SeedCursor = cursor,
        };
    }

    /// <summary>Deterministic weather for a slot; positional signature is canonical W1.</summary>
    public static GameWeather WeatherAt(double seed, string? biome, string? season, double dayIndex, double slot,
        string? placeId, WeatherAtOptions? options = null) =>
        WeatherFor(seed, biome, season, dayIndex, slot, placeId, options?.ClimateOffsetC ?? 0, options?.PrevType);

    /// <summary>Object form from w1-weather.md §4.</summary>
    public static GameWeather WeatherAt(WeatherAtInput input)
    {
        var place = input.Place;
        return WeatherFor(
            input.Seed,
            input.Biome ?? place?.Biome ?? "temperate",
            input.Season,
            input.DayIndex,
            input.Slot,
            input.PlaceId ?? place?.PlaceId ?? "",
            input.ClimateOffsetC ?? place?.ClimateOffsetC ?? 0,
            input.PrevType);
    }

    /// <summary>Slot 0..3 (6h each). Numeric minute form returns the slot; object form returns dayIndex/slot.</summary>
    public static int WeatherSlotOf(double minuteInput)
    {
        var minute = double.IsFinite(minuteInput) ? Math.Max(0, Math.Floor(minuteInput)) : 0;
        return (int)(Math.Floor(minute / 360) % 4);
    }

    public static WeatherSlot WeatherSlotOfObject(JsonObject? time)
    {
        var dayIndex = Math.Max(0, IntOr(time?["day"], 0));
        var hour = Math.Max(0, IntOr(time?["hour"], 0));
        var minute = Math.Max(0, IntOr(time?["minute"], 0));
        var slot = Math.Min(3, Math.Max(0, (int)Math.Floor((hour * 60 + minute) / 360)));
        return new WeatherSlot((int)dayIndex, slot);
    }

    public static GameClimateModel NormalizeGameClimate(JsonNode? raw)
    {
        var source = raw as JsonObject ?? new JsonObject();
        var defaultBiome = IsBiome(Str(source["defaultBiome"])) ? Str(source["defaultBiome"])! : "temperate";
        var order = new List<string>();
        var byPlace = new Dictionary<string, PlaceClimate>(StringComparer.Ordinal);
        if (source["places"] is JsonArray places)
        {
            foreach (var item in places)
            {
                if (item is not JsonObject record) continue;
                var placeId = Str(record["placeId"]);
                if (placeId is null || placeId.Trim().Length == 0) continue;
                if (!IsBiome(Str(record["biome"]))) continue;
                double? offset = null;
                if (record["climateOffsetC"] is JsonValue ov && ov.TryGetValue<double>(out var od) && double.IsFinite(od))
                    offset = JsTrunc(od);
                if (!byPlace.ContainsKey(placeId)) order.Add(placeId);
                byPlace[placeId] = new PlaceClimate(placeId, Str(record["biome"])!, offset);
            }
        }
        return new GameClimateModel(1, defaultBiome, order.Select(id => byPlace[id]).ToList());
    }

    /// <summary>Biome by canonical placeId: declared place → supplied world biome → dungeon/town convention → climate default → temperate.</summary>
    public static BiomeResolution ResolveBiomeForPlace(string? placeId) => ResolveBiomeForPlace(placeId, null, null, false);

    /// <summary><paramref name="climateProvided"/> mirrors JS undefined vs null: omitted climate skips the default-biome branch, explicit null normalizes to the default climate.</summary>
    public static BiomeResolution ResolveBiomeForPlace(string? placeId, JsonNode? climate, JsonNode? worldBiome = null, bool climateProvided = true)
    {
        var climateState = climateProvided ? NormalizeGameClimate(climate) : null;
        var id = placeId ?? "";
        var declared = climateState?.Places.FirstOrDefault(place => place.PlaceId == id);
        if (declared is not null) return new BiomeResolution(declared.Biome, "place");
        if (worldBiome is JsonValue wv && wv.TryGetValue<string>(out var wb) && IsBiome(wb))
            return new BiomeResolution(wb, "world");
        if (id.StartsWith("dungeon/", StringComparison.Ordinal)) return new BiomeResolution("underground", "placeId_convention");
        if (id.StartsWith("town/", StringComparison.Ordinal)) return new BiomeResolution("urban", "placeId_convention");
        if (climateState is not null) return new BiomeResolution(climateState.DefaultBiome, "climate_default", "default_biome_used");
        return new BiomeResolution("temperate", "fallback", "climate_missing_default_temperate");
    }

    public static string BiomeForPlace(string? placeId, JsonNode? climate, JsonNode? worldBiome = null, bool climateProvided = true) =>
        ResolveBiomeForPlace(placeId, climate, worldBiome, climateProvided).Biome;

    public static string BiomeForPlace(string? placeId) => ResolveBiomeForPlace(placeId, null, null, false).Biome;

    public static double ClimateOffsetForPlace(string? placeId, JsonNode? climate, bool climateProvided = true)
    {
        var climateState = climateProvided ? NormalizeGameClimate(climate) : null;
        var offset = climateState?.Places.FirstOrDefault(place => place.PlaceId == placeId)?.ClimateOffsetC;
        return offset is double o && double.IsFinite(o) ? o : 0;
    }

    public static double ClimateOffsetForPlace(string? placeId) => ClimateOffsetForPlace(placeId, null, false);

    /// <summary>Whether the slot transition changes emitted weather (type/temperature/wind/visibility); same seedCursor never re-emits.</summary>
    public static bool ShouldChangeWeather(GameWeather? current, double nextSlot, ShouldChangeWeatherContext ctx)
    {
        if (current is null) return true;
        var nextSlotNormalized = NormalizeSlot(nextSlot);
        var nextDay = Math.Max(0, IntOr((double?)ctx.DayIndex, 0));
        var currentCursor = current.SeedCursor
            ?? $"{IntOr((double?)current.DayIndex, 0)}:{NormalizeSlot(current.Slot)}:{current.PlaceId ?? ""}";
        var nextCursor = $"{JsNum(nextDay)}:{nextSlotNormalized}:{ctx.PlaceId ?? ""}";
        if (currentCursor == nextCursor) return false;
        var next = ctx.Next ?? WeatherFor(
            ctx.Seed,
            ctx.Biome ?? current.Biome,
            ctx.Season ?? current.Season,
            nextDay,
            nextSlotNormalized,
            ctx.PlaceId,
            ctx.ClimateOffsetC ?? 0,
            current.Type);
        return current.Type != next.Type
            || current.Temperature != next.Temperature
            || current.Wind != next.Wind
            || current.Visibility != next.Visibility;
    }

    public const double WeatherProposalRollThreshold = 0.85;

    public sealed record WeatherRollRecord(string Channel, uint Seed, double Cursor, string Die, IReadOnlyList<int> Results);

    public sealed record WeatherProposalContext(
        double Seed,
        string? Biome = null,
        string? Season = null,
        double DayIndex = 0,
        double Slot = 0,
        string? PlaceId = null,
        GameWeather? Current = null,
        double? ClimateOffsetC = null,
        bool? HasValidSourceRef = null,
        double? RollThreshold = null,
        double? AtMinute = null,
        JsonNode? SourceRef = null);

    public sealed record WeatherProposalResult(
        bool Ok,
        GameWeather? Weather = null,
        string? Cause = null,
        double RollUnit = 0,
        WeatherRollRecord? Roll = null,
        string? Code = null);

    public sealed record WeatherChangedData(
        string PlaceId,
        string? From,
        string To,
        double DayIndex,
        int Slot,
        double Temperature,
        string Wind,
        string Visibility,
        string Cause);

    public sealed record WeatherChangedEvent(
        string EventId,
        string Kind,
        string Owner,
        double AtMinute,
        JsonNode SourceRef,
        WeatherChangedData Data);

    public sealed record ApplyWeatherProposalResult(
        bool Accepted,
        GameWeather? Weather = null,
        WeatherChangedEvent? Event = null,
        WeatherRollRecord? Roll = null,
        string? RefusalCode = null,
        string? ReasonKey = null);

    /// <summary>Fixed per-slot proposal roll; slot+biome+season determine whether a proposal may override.</summary>
    public static WeatherRollRecord WeatherProposalRoll(double seed, string? placeId, double dayIndex, double slot,
        string? biome, string? season)
    {
        var day = Math.Max(0, IntOr((double?)dayIndex, 0));
        var s = NormalizeSlot(slot);
        var cursor = day * 4 + s;
        var unit = Stream(seed, "weather-proposal", placeId ?? "", day, s, NormalizeBiome(biome), NormalizeSeason(season))();
        var results = new[] { (int)Math.Floor(unit * 1000) };
        return new WeatherRollRecord("weather", NormalizeSeed(seed), cursor, "weights", results);
    }

    static bool IsValidSourceRefLike(JsonNode? raw)
    {
        if (raw is not JsonObject record) return false;
        if (record["messageId"] is not JsonValue mv || !mv.TryGetValue<string>(out var messageId)) return false;
        if (messageId.Trim().Length == 0) return false;
        if (record["swipeIndex"] is not JsonValue sv) return false;
        if (sv.TryGetValue<double>(out var d)) return double.IsFinite(d);
        if (sv.TryGetValue<long>(out var l)) return true;
        if (sv.TryGetValue<int>(out var i)) return true;
        return false;
    }

    public static WeatherProposalResult ResolveWeatherProposal(JsonNode? proposal, WeatherProposalContext ctx)
    {
        if (proposal is not JsonObject record) return new WeatherProposalResult(false, Code: "bad_syntax");
        if (record.ContainsKey("temperature")) return new WeatherProposalResult(false, Code: "temperature_not_allowed");
        var typeNode = record.TryGetPropertyValue("set", out var setNode) && setNode is not null ? setNode : record["type"];
        var type = NormalizeWeatherType(typeNode);
        if (type is null) return new WeatherProposalResult(false, Code: "bad_syntax");

        var roll = WeatherProposalRoll(ctx.Seed, ctx.PlaceId, ctx.DayIndex, ctx.Slot, ctx.Biome, ctx.Season);
        var rollUnit = (roll.Results.Count > 0 ? roll.Results[0] : 0) / 1000.0;
        var threshold = ctx.RollThreshold is double rt && double.IsFinite(rt) ? rt : WeatherProposalRollThreshold;
        var evidence = ctx.HasValidSourceRef == true || IsValidSourceRefLike(record["sourceRef"]);
        if (!evidence && rollUnit < threshold) return new WeatherProposalResult(false, Code: "no_evidence", RollUnit: rollUnit, Roll: roll);

        var weather = WeatherFor(ctx.Seed, ctx.Biome, ctx.Season, ctx.DayIndex, ctx.Slot, ctx.PlaceId ?? "",
            ctx.ClimateOffsetC ?? 0, ctx.Current?.Type, type);
        return new WeatherProposalResult(true, weather, "gm_proposal", rollUnit, roll);
    }

    static double DayIndexToMinute(double dayIndex, double slot)
    {
        var day = Math.Max(0, IntOr((double?)dayIndex, 0));
        return day * 1440 + NormalizeSlot(slot) * 360;
    }

    /// <summary>Pure proposal apply: refusal leaves previous weather untouched, accepted emits one event.</summary>
    public static ApplyWeatherProposalResult ApplyWeatherProposal(GameWeather? current, JsonNode? proposal, WeatherProposalContext ctx)
    {
        var withCurrent = ctx with { Current = current };
        var result = ResolveWeatherProposal(proposal, withCurrent);
        if (!result.Ok)
        {
            return new ApplyWeatherProposalResult(false, RefusalCode: result.Code, ReasonKey: $"weather.{result.Code}");
        }
        var weather = result.Weather!;
        var atMinute = ctx.AtMinute ?? DayIndexToMinute(weather.DayIndex, weather.Slot);
        var sourceRef = ctx.SourceRef ?? JsonNode.Parse("{\"owner\":\"W1\",\"revision\":1}")!;
        var eventId = $"ev:W1:{JsNum(weather.DayIndex)}:{weather.Slot}:{weather.PlaceId}:weather.changed:proposal";
        var evt = new WeatherChangedEvent(
            eventId, "weather.changed", "W1", atMinute, sourceRef,
            new WeatherChangedData(weather.PlaceId, current?.Type, weather.Type, weather.DayIndex, weather.Slot,
                weather.Temperature, weather.Wind, weather.Visibility, "gm_proposal"));
        return new ApplyWeatherProposalResult(true, weather, evt, result.Roll);
    }

    static string JsValueOr(JsonObject obj, string key, string fallback) =>
        obj.TryGetPropertyValue(key, out var node) && node is not null ? JsStringOf(node) : fallback;

    /// <summary>Short English prompt line for the reused &lt;weather_update&gt; block; never includes seed/roll.</summary>
    public static string FormatWeatherUpdate(JsonNode? weather, double maxChars = WeatherBlockMax)
    {
        if (weather is not JsonObject obj) return "";
        if (obj["type"] is not JsonValue tv || !tv.TryGetValue<string>(out var type)) return "";
        var text = $"Day {JsValueOr(obj, "dayIndex", "0")}, {JsValueOr(obj, "season", "spring")}, " +
                   $"{JsValueOr(obj, "biome", "temperate")}, {JsValueOr(obj, "temperature", "0")}°C, " +
                   $"{type}, visibility {JsValueOr(obj, "visibility", "clear")}.";
        return CapWeatherText(text, maxChars);
    }

    public static string FormatWeatherUpdate(GameWeather? weather, double maxChars = WeatherBlockMax)
    {
        if (weather is null) return "";
        var text = $"Day {JsNum(weather.DayIndex)}, {weather.Season}, {weather.Biome}, " +
                   $"{JsJson.NumberToString(weather.Temperature)}°C, {weather.Type}, visibility {weather.Visibility}.";
        return CapWeatherText(text, maxChars);
    }

    static string CapWeatherText(string text, double maxChars)
    {
        var cap = double.IsFinite(maxChars) ? Math.Max(0, JsTrunc(maxChars)) : WeatherBlockMax;
        if (text.Length <= cap) return text;
        if (cap <= 1) return text.Substring(0, (int)Math.Min(cap, text.Length));
        return text.Substring(0, (int)cap - 1).TrimEnd() + "\u2026";
    }

    public sealed record CombatWeather(double Version, string Type, string Wind, string Visibility, string Exposure);

    static readonly string[] IndoorsEnvironments = { "dungeon", "cave", "spaceship", "mansion" };
    static readonly string[] OutdoorsEnvironments = { "forest", "desert", "snow", "water", "wasteland", "plains", "mountains", "swamp", "volcanic" };

    /// <summary>Resolve once at combat start. Unknown scene/exposure never invents an outdoor hazard.</summary>
    public static CombatWeather? ResolveCombatWeather(JsonNode? raw, string? environment = null, string? exposure = null)
    {
        JsonNode? typeNode;
        JsonObject? source = null;
        if (raw is JsonValue rv && rv.TryGetValue<string>(out var rawText))
        {
            typeNode = JsonValue.Create(rawText);
        }
        else if (raw is JsonObject ro)
        {
            source = ro;
            typeNode = ro["type"];
        }
        else
        {
            typeNode = null;
        }
        var type = NormalizeWeatherType(typeNode);
        if (type is null) return null;
        var windSource = source?["wind"];
        var wind = WeatherWind.TryGetValue(type, out var winds)
            ? (windSource is JsonValue wv && wv.TryGetValue<string>(out var ws) && winds.Contains(ws) ? ws : winds[0])
            : "calm";
        var visSource = source?["visibility"];
        var visibility = WeatherVisibility.TryGetValue(type, out var visList)
            ? (visSource is JsonValue vv && vv.TryGetValue<string>(out var vs) && visList.Contains(vs) ? vs : visList[0])
            : "clear";
        var env = (environment ?? "").Trim().ToLowerInvariant();
        var resolvedExposure = exposure ?? (IndoorsEnvironments.Contains(env) ? "sheltered"
            : OutdoorsEnvironments.Contains(env) ? "exposed" : "unknown");
        return new CombatWeather(1, type, wind, visibility, resolvedExposure);
    }

    public static bool IsLegacyGameWeather(JsonNode? raw)
    {
        if (raw is not JsonObject obj) return false;
        var version = Num(obj["version"]);
        return version != 2 && obj.ContainsKey("type");
    }

    /// <summary>Parse legacy v1 or v2 weather without writing/migrating; legacy lacks version/migratedAt.</summary>
    public static GameWeather? NormalizeGameWeather(JsonNode? raw, GameWeatherFallback? fallback = null)
    {
        fallback ??= new GameWeatherFallback();
        if (raw is not JsonObject record) return null;
        var type = NormalizeWeatherType(record["type"]);
        if (type is null) return null;
        var rawTemperature = Num(record["temperature"]);
        if (rawTemperature is not double t || !double.IsFinite(t)) return null;
        var temperature = JsRound(t);
        var windRaw = Str(record["wind"]);
        var wind = windRaw is not null && WindValues.Contains(windRaw)
            ? windRaw
            : (WeatherWind.TryGetValue(type, out var winds) && winds.Length > 0 ? winds[0] : "calm");
        var visRaw = Str(record["visibility"]);
        var visibility = visRaw is not null && VisibilityValues.Contains(visRaw)
            ? visRaw
            : (WeatherVisibility.TryGetValue(type, out var vis) && vis.Length > 0 ? vis[0] : "clear");
        var description = Str(record["description"]);
        var v2 = Num(record["version"]) == 2;
        var biome = IsBiome(Str(record["biome"])) ? Str(record["biome"])! : NormalizeBiome(fallback.Biome);
        var season = IsSeason(Str(record["season"])) ? Str(record["season"])! : NormalizeSeason(fallback.Season);
        var dayIndex = Math.Max(0, Num(record["dayIndex"]) is double di && double.IsFinite(di)
            ? JsTrunc(di)
            : IntOr((double?)fallback.DayIndex, 0));
        var slot = Num(record["slot"]) is double sl && double.IsFinite(sl)
            ? NormalizeSlot(sl)
            : NormalizeSlot((double?)fallback.Slot);
        var placeId = Str(record["placeId"]) is string pid ? pid
            : fallback.PlaceId is string fpid ? fpid : "";
        var seedCursor = Str(record["seedCursor"]) is string sc && sc.Length > 0
            ? sc
            : $"{JsNum(dayIndex)}:{slot}:{placeId}";
        return new GameWeather
        {
            Version = v2 ? 2 : null,
            Type = type,
            Temperature = temperature,
            Description = description,
            Wind = wind,
            Visibility = visibility,
            Biome = biome,
            Season = season,
            DayIndex = dayIndex,
            Slot = slot,
            PlaceId = placeId,
            SeedCursor = seedCursor,
            MigratedAt = v2 && Str(record["migratedAt"]) is string migrated ? migrated : null,
        };
    }
}
