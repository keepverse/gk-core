using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.Time;

namespace FusionRpg.Core.WorldSim;

public sealed record WeatherFallback(string PlaceId, string Biome, string? Season, double DayIndex, double Slot);

public sealed record WeatherProposalRouteInput(
    string? Type = null,
    string? Reason = null,
    JsonNode? SourceRef = null,
    string? Season = null,
    string? Location = null,
    double? AtMinute = null,
    string? PlaceId = null);

public sealed record SimWeatherProposalContext(
    double Serial,
    double? ProposalSerial = null,
    double? AtMinute = null,
    JsonNode? SourceRef = null);

public sealed record SimWeatherProposalResult(
    bool Ok,
    JsonObject? State = null,
    JsonArray? Events = null,
    JsonArray? Rolls = null,
    string? Code = null);

/// <summary>
/// W1 server weather glue from snapshot <c>services/game/ext/weather.service.ts</c>
/// (W8 T8.3-4b-2): pure metadata reads, fallback slot, prompt line, seed, proposal
/// routing and the F1 in-sim structured proposal resolver. The legacy
/// <c>weather.service.ts</c> random generator/shouldWeatherChange/inferBiome are
/// DROPPED (Math.random + location prose heuristic superseded by W1 deterministic
/// core and canonical placeId biome resolution); <c>resolveCombatWeather</c> is kept
/// in <see cref="WeatherCore"/>. Prose <c>[weather:]</c> tags and DB reply-tag glue
/// stay host side (D11).
/// </summary>
public static class WeatherService
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static bool Truthy(JsonNode? node)
    {
        if (node is null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            if (v.TryGetValue<double>(out var d)) return d != 0 && !double.IsNaN(d);
            if (v.TryGetValue<long>(out var l)) return l != 0;
            if (v.TryGetValue<int>(out var i)) return i != 0;
            return true;
        }
        return true;
    }

    static string JsText(JsonNode? node)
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

    static double JsNumValue(double value) => value;

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static (double Day, double Hour, double Minute) TimeParts(JsonObject? meta)
    {
        if (meta?["gameTime"] is not JsonObject time) return (1, 8, 0);
        TryNumber(time["day"], out var day);
        TryNumber(time["hour"], out var hour);
        TryNumber(time["minute"], out var minute);
        return (day, hour, minute);
    }

    static double FiniteOr(double? value, double fallback) =>
        value is double v && double.IsFinite(v) ? v : fallback;

    public static string? SeasonAt(JsonObject meta, double day)
    {
        var overrideSeason = meta["gameSeason"];
        if (overrideSeason is JsonValue ov && ov.TryGetValue<string>(out var season) && WeatherCore.IsSeason(season))
            return season;
        return WorldCalendar.WorldSeason(day);
    }

    public static string ResolveWeatherPlace(JsonObject meta) =>
        Places.HerePlaceId(meta) ?? Places.FieldSite(meta) ?? "";

    static WeatherFallback FallbackForTime(JsonObject meta, double? atMinute, string? placeIdOverride)
    {
        var (day, hour, minute) = TimeParts(meta);
        var placeId = placeIdOverride ?? ResolveWeatherPlace(meta);
        var fallbackMinute = day * 1440 + hour * 60 + minute;
        var minuteInput = atMinute ?? fallbackMinute;
        var timeObject = meta["gameTime"] as JsonObject ?? new JsonObject { ["day"] = 1, ["hour"] = 8, ["minute"] = 0 };
        var slotInfo = WeatherCore.WeatherSlotOfObject(timeObject);
        var dayIndex = Math.Max(1, Math.Floor(Math.Max(0, minuteInput) / 1440));
        if (double.IsNaN(dayIndex) || dayIndex == 0) dayIndex = slotInfo.DayIndex;
        var slot = atMinute.HasValue
            ? Math.Min(3, Math.Max(0, Math.Floor((Math.Max(0, atMinute.Value) % 1440) / 360)))
            : slotInfo.Slot;
        return new WeatherFallback(
            placeId,
            WeatherCore.BiomeForPlace(placeId, meta["gameClimate"]),
            SeasonAt(meta, dayIndex),
            dayIndex,
            slot);
    }

    public static WeatherFallback FallbackWeatherFor(JsonObject meta, double? atMinute = null, string? placeIdOverride = null) =>
        FallbackForTime(meta, atMinute, placeIdOverride);

    static GameWeatherFallback ToFallback(WeatherFallback fallback) =>
        new(fallback.PlaceId, fallback.Biome, fallback.Season, fallback.DayIndex, fallback.Slot);

    public static GameWeather? ReadGameWeather(JsonObject meta, double? atMinute = null)
    {
        var fallback = FallbackForTime(meta, atMinute, null);
        return WeatherCore.NormalizeGameWeather(meta["gameWeather"], ToFallback(fallback));
    }

    public static string WeatherPromptText(JsonObject meta, JsonObject? legacySnapshot = null)
    {
        if (ExtensionLifecycle.IsExtensionEnabled(meta, "W1"))
        {
            var weather = ReadGameWeather(meta);
            if (weather is not null) return WeatherCore.FormatWeatherUpdate(weather, 120);
            return "";
        }
        if (legacySnapshot is null || !Truthy(legacySnapshot["weather"])) return "";
        var weatherText = JsText(legacySnapshot["weather"]);
        if (Truthy(legacySnapshot["temperature"]))
            return $"Current weather: {weatherText}, {JsText(legacySnapshot["temperature"])}";
        return $"Current weather: {weatherText}";
    }

    public static double WeatherSeedFor(JsonObject? meta, string? chatId)
    {
        meta ??= new JsonObject();
        var sim = meta["gameSim"] as JsonObject;
        if (sim is not null && TryNumber(sim["seed"], out var simSeed) && double.IsFinite(simSeed)) return simSeed;
        var world = meta["gameWorld"] as JsonObject;
        var input = new JsonObject();
        if (world is not null && world.TryGetPropertyValue("seed", out var worldSeed) && worldSeed is not null)
            input["worldSeed"] = Clone(worldSeed);
        if (meta.TryGetPropertyValue("gameId", out var gameId)) input["gameId"] = Clone(gameId);
        if (meta.TryGetPropertyValue("campaignId", out var campaignId)) input["campaignId"] = Clone(campaignId);
        input["chatId"] = chatId;
        return SimCore.SimSeedFor(input).Seed;
    }

    static bool IsValidSourceRef(JsonNode? raw)
    {
        if (raw is not JsonObject record) return false;
        if (record["messageId"] is not JsonValue mv || !mv.TryGetValue<string>(out var messageId)) return false;
        if (messageId.Trim().Length == 0) return false;
        if (record["swipeIndex"] is not JsonValue sv) return false;
        return sv.TryGetValue<double>(out _) || sv.TryGetValue<long>(out _) || sv.TryGetValue<int>(out _);
    }

    public static WeatherCore.ApplyWeatherProposalResult ProposeWeather(JsonObject meta, string? chatId, WeatherProposalRouteInput input)
    {
        var fallback = FallbackForTime(meta, input.AtMinute, input.PlaceId);
        var current = WeatherCore.NormalizeGameWeather(meta["gameWeather"], ToFallback(fallback));
        var (day, hour, minute) = TimeParts(meta);
        var proposal = new JsonObject();
        if (input.Type is not null) proposal["set"] = input.Type;
        if (input.Reason is not null) proposal["reason"] = input.Reason;
        if (input.SourceRef is not null) proposal["sourceRef"] = Clone(input.SourceRef);
        var sourceRefValid = IsValidSourceRef(input.SourceRef);
        var atMinute = input.AtMinute ?? Math.Max(0, day * 1440 + hour * 60 + minute);
        var ctx = new WeatherCore.WeatherProposalContext(
            Seed: WeatherSeedFor(meta, chatId),
            Biome: WeatherCore.BiomeForPlace(fallback.PlaceId, meta["gameClimate"]),
            Season: input.Season ?? fallback.Season,
            DayIndex: fallback.DayIndex,
            Slot: fallback.Slot,
            PlaceId: fallback.PlaceId,
            Current: current,
            ClimateOffsetC: WeatherCore.ClimateOffsetForPlace(fallback.PlaceId, meta["gameClimate"]),
            HasValidSourceRef: sourceRefValid,
            AtMinute: atMinute,
            SourceRef: sourceRefValid ? Clone(input.SourceRef) : JsonNode.Parse("{\"owner\":\"W1\",\"revision\":1}"));
        return WeatherCore.ApplyWeatherProposal(current, proposal, ctx);
    }

    static JsonObject WeatherToJson(GameWeather weather, string? regionId = null)
    {
        var obj = new JsonObject
        {
            ["version"] = weather.Version,
            ["type"] = weather.Type,
            ["temperature"] = weather.Temperature,
        };
        if (weather.Description is not null) obj["description"] = weather.Description;
        obj["wind"] = weather.Wind;
        obj["visibility"] = weather.Visibility;
        obj["biome"] = weather.Biome;
        obj["season"] = weather.Season;
        obj["dayIndex"] = weather.DayIndex;
        obj["slot"] = weather.Slot;
        obj["placeId"] = weather.PlaceId;
        if (weather.SeedCursor is not null) obj["seedCursor"] = weather.SeedCursor;
        if (weather.MigratedAt is not null) obj["migratedAt"] = weather.MigratedAt;
        if (regionId is not null) obj["regionId"] = regionId;
        return obj;
    }

    static JsonObject RollToJson(WeatherCore.WeatherRollRecord roll)
    {
        var results = new JsonArray();
        foreach (var result in roll.Results) results.Add(result);
        return new JsonObject
        {
            ["channel"] = roll.Channel,
            ["seed"] = roll.Seed,
            ["cursor"] = roll.Cursor,
            ["die"] = roll.Die,
            ["results"] = results,
        };
    }

    static JsonObject EventToJson(WeatherCore.WeatherChangedEvent evt)
    {
        var data = new JsonObject
        {
            ["placeId"] = evt.Data.PlaceId,
            ["from"] = evt.Data.From,
            ["to"] = evt.Data.To,
            ["dayIndex"] = evt.Data.DayIndex,
            ["slot"] = evt.Data.Slot,
            ["temperature"] = evt.Data.Temperature,
            ["wind"] = evt.Data.Wind,
            ["visibility"] = evt.Data.Visibility,
            ["cause"] = evt.Data.Cause,
        };
        return new JsonObject
        {
            ["eventId"] = evt.EventId,
            ["kind"] = evt.Kind,
            ["owner"] = evt.Owner,
            ["atMinute"] = evt.AtMinute,
            ["sourceRef"] = Clone(evt.SourceRef),
            ["data"] = data,
        };
    }

    static JsonObject CloneObject(JsonNode? node)
    {
        if (node is not JsonObject obj) return new JsonObject();
        return (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    }

    public static SimWeatherProposalResult ResolveWeatherProposalInSim(
        JsonNode? proposal, JsonObject state, SimWeatherProposalContext ctx, string? chatId)
    {
        var extensions = state["extensions"] as JsonObject;
        var meta = new JsonObject();
        if (extensions?["gameExtensions"] is JsonObject gameExtensions)
            meta["gameExtensions"] = CloneObject(gameExtensions);
        if (state.TryGetPropertyValue("weather", out var weatherNode)) meta["gameWeather"] = Clone(weatherNode);
        if (state.TryGetPropertyValue("climate", out var climateNode)) meta["gameClimate"] = Clone(climateNode);
        if (state.TryGetPropertyValue("time", out var timeNode)) meta["gameTime"] = Clone(timeNode);
        if (state.TryGetPropertyValue("sim", out var simNode)) meta["gameSim"] = Clone(simNode);
        if (state.TryGetPropertyValue("world", out var worldNode) && worldNode is not null) meta["gameWorld"] = Clone(worldNode);
        if (state.TryGetPropertyValue("inventory", out var inventoryNode) && inventoryNode is not null) meta["gameInventory"] = Clone(inventoryNode);
        if (!ExtensionLifecycle.IsExtensionEnabled(meta, "W1")) return new SimWeatherProposalResult(false, Code: "bad_proposal");

        var payload = proposal?["payload"] as JsonObject ?? new JsonObject();
        var tag = payload["tag"] is JsonObject tagObj ? tagObj : payload;
        if (tag.ContainsKey("temperature")) return new SimWeatherProposalResult(false, Code: "temperature_not_allowed");
        var seasonValue = tag["season"];
        var season = seasonValue is JsonValue sv && sv.TryGetValue<string>(out var seasonText) && WeatherCore.IsSeason(seasonText)
            ? seasonText
            : null;
        string? type = null;
        var typeNode = tag.TryGetPropertyValue("set", out var setNode) && setNode is not null ? setNode : tag["type"];
        if (typeNode is JsonValue tv && tv.TryGetValue<string>(out var typeText)) type = typeText;
        var reason = tag["reason"] is JsonValue rv && rv.TryGetValue<string>(out var reasonText) ? reasonText : null;
        JsonNode? sourceRef = null;
        if (tag.TryGetPropertyValue("sourceRef", out var sourceRefNode) && sourceRefNode is not null) sourceRef = Clone(sourceRefNode);
        var placeId = state["placeId"] is JsonValue pv && pv.TryGetValue<string>(out var placeText) && placeText.Length > 0
            ? placeText
            : null;
        var input = new WeatherProposalRouteInput(
            Type: type,
            Reason: reason,
            SourceRef: sourceRef,
            Season: season,
            AtMinute: ctx.AtMinute,
            PlaceId: placeId);
        var result = ProposeWeather(meta, chatId, input);
        if (!result.Accepted) return new SimWeatherProposalResult(false, Code: result.RefusalCode);

        var weather = result.Weather!;
        string? regionId = null;
        if (extensions?["w1RegionId"] is JsonValue regv && regv.TryGetValue<string>(out var regionText)) regionId = regionText;
        var weatherJson = WeatherToJson(weather, regionId);
        var evt = result.Event!;
        var eventJson = EventToJson(evt);
        if (ctx.AtMinute.HasValue) eventJson["atMinute"] = ctx.AtMinute.Value;
        if (ctx.SourceRef is not null && Truthy(ctx.SourceRef)) eventJson["sourceRef"] = Clone(ctx.SourceRef);

        var proposalSerial = ctx.ProposalSerial ?? 1;
        var roll = result.Roll!;
        var purpose = $"weather-proposal:{weather.PlaceId}:{JsJson.NumberToString(weather.DayIndex)}:{weather.Slot}";
        var f1Roll = new JsonObject
        {
            ["rollId"] = $"roll:{JsJson.NumberToString(ctx.Serial)}:W1:weather-proposal:{JsJson.NumberToString(proposalSerial)}",
            ["channel"] = "weather",
            ["owner"] = "W1",
            ["serial"] = ctx.Serial,
            ["purpose"] = purpose,
            ["index"] = proposalSerial,
            ["seed"] = state["sim"] is JsonObject s && s.TryGetPropertyValue("seed", out var seedNode) && seedNode is not null ? Clone(seedNode) : JsonValue.Create(0),
            ["die"] = "weights",
            ["value"] = roll.Results.Count > 0 ? roll.Results[0] : 0,
            ["raw"] = RollToJson(roll),
        };
        var events = new JsonArray { eventJson };
        var rolls = new JsonArray { f1Roll };
        return new SimWeatherProposalResult(true, new JsonObject { ["weather"] = weatherJson }, events, rolls);
    }
}
