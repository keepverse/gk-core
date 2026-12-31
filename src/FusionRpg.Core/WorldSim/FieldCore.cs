using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record FieldAddResult(bool Ok, JsonObject? State = null, string? Code = null);
public sealed record FieldHarvestResult(bool Ok, JsonObject? State = null, JsonArray? Inventory = null, JsonObject? Event = null, string? Code = null);
public sealed record FieldRepairResult(bool Ok, JsonObject? State = null, JsonObject? Structure = null, string? Code = null);
public sealed record FieldValidationResult(bool Ok, IReadOnlyList<string> Issues);
public sealed record FieldTickResult(JsonObject State, JsonArray Inventory, JsonArray Events, JsonArray Rolls);

/// <summary>Snapshot <c>TickFieldContext</c> callbacks: siteWeather returns the weather type string (object <c>.type</c> flattened) and seasonAt returns the season.</summary>
public sealed class FieldTickContext
{
    public double FromMinute { get; set; }
    public double ToMinute { get; set; }
    public double Seed { get; set; }
    public Func<double, string, string> SeasonAt { get; set; } = (_, _) => "spring";
    public Func<string, double, string> SiteWeather { get; set; } = (_, _) => "clear";
    public JsonNode? Inventory { get; set; }
    public JsonObject? InventoryCounts { get; set; }
    public JsonObject? SourceRef { get; set; }
}

/// <summary>
/// W3 field lifecycle shared helpers/actions/validation/display from snapshot
/// <c>shared/features/ext/field.ts</c> (W8 T8.4-4a). Adday/tick closed-form day
/// boundary model; tickField lands in T8.4-4b. Golden vectors from snapshot TS.
/// </summary>
public static class FieldCore
{
    public const double MinutesPerDay = 1440;
    public const double MaxFieldCatchupDays = 365;
    public const double W3DroughtLimitDays = 2;
    public const double W3HerdStarveHealthLoss = 1;
    public const double W3WearHoursPerDay = 24;
    public const double W3FieldLineMax = 250;
    public const double SourcesLimit = 64;
    public const double PlotsLimit = 32;
    public const double HerdsLimit = 16;
    public const double StructuresLimit = 64;
    public const double Eps = 1e-9;

    public static readonly IReadOnlyList<string> W3RainTypes = new[] { "rain", "heavy_rain", "storm" };

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static JsonArray CloneArr(JsonArray arr) => (JsonArray)JsonNode.Parse(arr.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static double NumberOr(JsonNode? node, double fallback) =>
        TryNumber(node, out var value) && double.IsFinite(value) ? value : fallback;

    static double NumberOrFallback(JsonNode? node, JsonNode? fallbackNode)
    {
        if (TryNumber(node, out var value) && double.IsFinite(value)) return value;
        if (TryNumber(fallbackNode, out var fb) && double.IsFinite(fb)) return fb;
        return double.NaN;
    }

    static bool IsFiniteNumber(JsonNode? node) => TryNumber(node, out var value) && double.IsFinite(value);

    static double JsRound(double value) => Math.Floor(value + 0.5);

    public static double Round6(double value) => JsRound(value * 1000000) / 1000000;

    static string NumText(double value)
    {
        if (double.IsNaN(value)) return "NaN";
        if (double.IsPositiveInfinity(value)) return "Infinity";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        return JsJson.NumberToString(value);
    }

    static string JsText(JsonNode? node)
    {
        if (node is null) return "undefined";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return NumText(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    public static double DayIndexAtMinute(double minute)
    {
        var value = double.IsFinite(minute) ? minute : 0;
        return Math.Max(0, Math.Floor(value / MinutesPerDay));
    }

    public static double DayBoundaryMinute(double day)
    {
        var value = double.IsFinite(day) ? day : 0;
        return Math.Max(0, Math.Truncate(value)) * MinutesPerDay;
    }

    static JsonObject FieldEvent(string kind, string? site, string id, double day, JsonObject data, JsonNode sourceRef, string owner = "W3")
    {
        var dot = kind.IndexOf('.');
        var verb = dot >= 0 ? kind[(dot + 1)..] : kind;
        return new JsonObject
        {
            ["eventId"] = $"ev:{owner}:{NumText(day)}:{site ?? ""}:{verb}:{id}",
            ["kind"] = kind,
            ["owner"] = owner,
            ["sourceRef"] = Clone(sourceRef),
            ["atMinute"] = day * MinutesPerDay,
            ["data"] = data,
        };
    }

    static string? ValidateSiteAndId(JsonObject? entry, string? currentSite)
    {
        if (entry is null || Str(entry["id"]) is not string id || id.Trim().Length == 0) return "invalid_entry";
        if (Str(entry["site"]) is not string site || site.Trim().Length == 0) return "invalid_entry";
        if (currentSite is not null && site != currentSite) return "site_mismatch";
        return null;
    }

    static JsonArray ArrayOrEmpty(JsonNode? node) => node as JsonArray ?? new JsonArray();

    public static FieldAddResult AddPlot(JsonObject state, JsonObject plot, string? currentSite = null)
    {
        var error = ValidateSiteAndId(plot, currentSite);
        if (error is not null) return new FieldAddResult(false, Code: error);
        var plots = ArrayOrEmpty(state["plots"]);
        if (plots.Count >= PlotsLimit) return new FieldAddResult(false, Code: "limit_exceeded");
        var plotId = Str(plot["id"])!;
        if (plots.Any(entry => entry is JsonObject obj && Str(obj["id"]) == plotId))
            return new FieldAddResult(false, Code: "duplicate_id");
        var next = CloneObj(state);
        var entryOut = new JsonObject
        {
            ["id"] = plot["id"] is null ? null : Clone(plot["id"]),
            ["site"] = plot["site"] is null ? null : Clone(plot["site"]),
            ["crop"] = plot["crop"] is null ? null : Clone(plot["crop"]),
            ["plantedDay"] = Math.Max(0, Math.Truncate(NumberOr(plot["plantedDay"], 1))),
            ["growDays"] = Math.Max(1, NumberOr(plot["growDays"], 1)),
            ["stages"] = Math.Max(1, Math.Truncate(NumberOr(plot["stages"], 1))),
            ["waterPerDay"] = Math.Max(0, NumberOr(plot["waterPerDay"], 1)),
            ["seasons"] = plot["seasons"] is JsonArray seasons ? CloneArr(seasons) : new JsonArray(),
            ["products"] = plot["products"] is JsonArray products ? CloneArr(products) : new JsonArray(),
            ["status"] = plot.ContainsKey("status") && plot["status"] is not null ? Clone(plot["status"]) : "growing",
        };
        if (IsFiniteNumber(plot["waterDebt"])) entryOut["waterDebt"] = Math.Max(0, NumberOr(plot["waterDebt"], 0));
        if (IsFiniteNumber(plot["lastTickDay"])) entryOut["lastTickDay"] = Math.Truncate(NumberOr(plot["lastTickDay"], 0));
        var nextPlots = next["plots"] is JsonArray existing ? CloneArr(existing) : new JsonArray();
        nextPlots.Add(entryOut);
        next["plots"] = nextPlots;
        return new FieldAddResult(true, next);
    }

    public static FieldAddResult AddHerd(JsonObject state, JsonObject herd, string? currentSite = null)
    {
        var error = ValidateSiteAndId(herd, currentSite);
        if (error is not null) return new FieldAddResult(false, Code: error);
        var herds = ArrayOrEmpty(state["herds"]);
        if (herds.Count >= HerdsLimit) return new FieldAddResult(false, Code: "limit_exceeded");
        var herdId = Str(herd["id"])!;
        if (herds.Any(entry => entry is JsonObject obj && Str(obj["id"]) == herdId))
            return new FieldAddResult(false, Code: "duplicate_id");
        var next = CloneObj(state);
        var entryOut = new JsonObject
        {
            ["id"] = herd["id"] is null ? null : Clone(herd["id"]),
            ["site"] = herd["site"] is null ? null : Clone(herd["site"]),
            ["kind"] = herd["kind"] is null ? null : Clone(herd["kind"]),
            ["count"] = Math.Max(0, Math.Truncate(NumberOr(herd["count"], 1))),
            ["feedItem"] = herd["feedItem"] is null ? null : Clone(herd["feedItem"]),
            ["feedPerDay"] = Math.Max(0, NumberOr(herd["feedPerDay"], 1)),
            ["products"] = herd["products"] is JsonArray products ? CloneArr(products) : new JsonArray(),
            ["produceEveryDays"] = Math.Max(1, Math.Truncate(NumberOr(herd["produceEveryDays"], 1))),
            ["health"] = Math.Max(0, NumberOr(herd["health"], 100)),
        };
        if (IsFiniteNumber(herd["lastTickDay"])) entryOut["lastTickDay"] = Math.Truncate(NumberOr(herd["lastTickDay"], 0));
        var nextHerds = next["herds"] is JsonArray existing ? CloneArr(existing) : new JsonArray();
        nextHerds.Add(entryOut);
        next["herds"] = nextHerds;
        return new FieldAddResult(true, next);
    }

    public static FieldAddResult AddRenewableSource(JsonObject state, JsonObject source, string? currentSite = null)
    {
        var error = ValidateSiteAndId(source, currentSite);
        if (error is not null) return new FieldAddResult(false, Code: error);
        var sources = ArrayOrEmpty(state["sources"]);
        if (sources.Count >= SourcesLimit) return new FieldAddResult(false, Code: "limit_exceeded");
        var sourceId = Str(source["id"])!;
        if (sources.Any(entry => entry is JsonObject obj && Str(obj["id"]) == sourceId))
            return new FieldAddResult(false, Code: "duplicate_id");
        var regrowRaw = source["regrow"];
        var regrowTruthy = regrowRaw is not null && regrowRaw switch
        {
            JsonValue sv => !(sv.TryGetValue<bool>(out var b) && !b) && !(sv.TryGetValue<string>(out var s) && s.Length == 0),
            _ => true,
        };
        if (regrowRaw is not null && regrowTruthy)
        {
            var regrowObj = regrowRaw as JsonObject ?? new JsonObject();
            if (!(NumberOr(regrowObj["perDay"], -1) >= 0) || !(NumberOr(regrowObj["cap"], -1) >= 0))
                return new FieldAddResult(false, Code: "invalid_entry");
        }
        var next = CloneObj(state);
        var entryOut = new JsonObject
        {
            ["id"] = source["id"] is null ? null : Clone(source["id"]),
            ["site"] = source["site"] is null ? null : Clone(source["site"]),
            ["remaining"] = Math.Max(0, NumberOr(source["remaining"], 0)),
        };
        var fight = Str(source["fight"]);
        if (!string.IsNullOrEmpty(fight)) entryOut["fight"] = fight;
        if (IsFiniteNumber(source["cap"])) entryOut["cap"] = Math.Max(0, NumberOr(source["cap"], 0));
        if (regrowRaw is not null && regrowTruthy) entryOut["regrow"] = Clone(regrowRaw);
        var nextSources = next["sources"] is JsonArray existing ? CloneArr(existing) : new JsonArray();
        nextSources.Add(entryOut);
        next["sources"] = nextSources;
        return new FieldAddResult(true, next);
    }

    public static FieldHarvestResult HarvestPlot(JsonObject state, string plotId, JsonObject? options = null)
    {
        var plots = state["plots"] as JsonArray;
        JsonObject? plot = null;
        if (plots is not null)
            foreach (var item in plots)
                if (item is JsonObject obj && Str(obj["id"]) == plotId) { plot = obj; break; }
        if (plot is null) return new FieldHarvestResult(false, Code: "unknown_plot");
        if (options is not null && options.ContainsKey("site"))
        {
            var optSite = options["site"];
            if (optSite is null || Str(optSite) != Str(plot["site"])) return new FieldHarvestResult(false, Code: "site_mismatch");
        }
        if (Str(plot["status"]) != "ripe") return new FieldHarvestResult(false, Code: "not_ripe");
        var next = CloneObj(state);
        var remainingPlots = new JsonArray();
        foreach (var item in plots!)
            if (item is JsonObject obj && Str(obj["id"]) != plotId) remainingPlots.Add(CloneObj(obj));
        next["plots"] = remainingPlots;
        var inventory = new JsonArray();
        var productsOut = new JsonArray();
        if (plot["products"] is JsonArray products)
            foreach (var productNode in products)
            {
                if (productNode is not JsonObject product) continue;
                if (product["name"] is null || !(product["name"] is JsonValue nv && nv.TryGetValue<string>(out var productName) && productName.Length > 0)) continue;
                var qty = NumberOr(product["count"], 0);
                if (!(qty > 0)) continue;
                var itemText = Str(product["item"]);
                var item = itemText is not null && itemText.Length > 0 ? itemText : null;
                var productOut = new JsonObject
                {
                    ["name"] = Clone(product["name"]),
                    ["count"] = qty,
                };
                if (item is not null) productOut["item"] = item;
                productsOut.Add(productOut);
                var delta = new JsonObject
                {
                    ["op"] = "add",
                    ["name"] = Clone(product["name"]),
                    ["count"] = qty,
                };
                if (item is not null) delta["item"] = item;
                delta["site"] = plot["site"] is null ? null : Clone(plot["site"]);
                inventory.Add(delta);
            }
        double atMinute;
        if (options is not null && options.ContainsKey("atMinute") && IsFiniteNumber(options["atMinute"]))
            atMinute = Math.Truncate(NumberOr(options["atMinute"], 0));
        else
        {
            var tick = plot["lastTickDay"] is not null && IsFiniteNumber(plot["lastTickDay"]) ? NumberOr(plot["lastTickDay"], 0) : NumberOr(plot["plantedDay"], 0);
            atMinute = Math.Max(0, Math.Truncate(tick) * MinutesPerDay);
        }
        var day = DayIndexAtMinute(atMinute);
        JsonNode sourceRef = JsonNode.Parse("{\"owner\":\"W3\",\"revision\":1}")!;
        if (options is not null && options["sourceRef"] is not null) sourceRef = Clone(options["sourceRef"])!;
        var site = Str(plot["site"]);
        var eventObj = FieldEvent("field.plot_harvested", site, plotId, day, new JsonObject
        {
            ["plotId"] = plot["id"] is null ? null : Clone(plot["id"]),
            ["site"] = plot["site"] is null ? null : Clone(plot["site"]),
            ["crop"] = plot["crop"] is null ? null : Clone(plot["crop"]),
            ["products"] = CloneArr(productsOut),
        }, sourceRef);
        eventObj["atMinute"] = atMinute;
        return new FieldHarvestResult(true, next, inventory, eventObj);
    }

    static string StructureStatus(double durability, double max, bool collapseAtZero)
    {
        if (durability <= 0 && collapseAtZero) return "ruined";
        if (durability <= max / 2) return "damaged";
        return "ok";
    }

    static bool TruthyBool(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static FieldRepairResult RepairStructure(JsonObject state, string structureId, double by, JsonObject? options = null)
    {
        if (!(double.IsFinite(by) && by > 0)) return new FieldRepairResult(false, Code: "invalid_amount");
        var structures = state["structures"] as JsonArray;
        JsonObject? structure = null;
        if (structures is not null)
            foreach (var item in structures)
                if (item is JsonObject obj && Str(obj["id"]) == structureId) { structure = obj; break; }
        if (structure is null) return new FieldRepairResult(false, Code: "unknown_structure");
        if (options is not null && options.ContainsKey("site"))
        {
            var optSite = options["site"];
            if (optSite is null || Str(optSite) != Str(structure["site"])) return new FieldRepairResult(false, Code: "site_mismatch");
        }
        var next = CloneObj(state);
        JsonObject? target = null;
        if (next["structures"] is JsonArray nextStructures)
            foreach (var item in nextStructures)
                if (item is JsonObject obj && Str(obj["id"]) == structureId) { target = obj; break; }
        if (target is null) return new FieldRepairResult(false, Code: "unknown_structure");
        var max = Math.Max(Eps, NumberOr(target["max"], 1));
        var durability = Round6(Math.Min(max, Math.Max(0, NumberOr(target["durability"], 0)) + by));
        target["durability"] = durability;
        target["status"] = StructureStatus(durability, max, TruthyBool(target["collapseAtZero"]));
        if (options is not null && options.ContainsKey("atMinute") && IsFiniteNumber(options["atMinute"]))
        {
            var minute = Math.Truncate(NumberOr(options["atMinute"], 0));
            target["repairedAtMinute"] = minute;
            target["lastWearDay"] = DayIndexAtMinute(minute);
        }
        return new FieldRepairResult(true, next, CloneObj(target));
    }

    public static FieldValidationResult ValidateFieldState(JsonObject state)
    {
        var issues = new List<string>();
        var sources = ArrayOrEmpty(state["sources"]);
        var plots = ArrayOrEmpty(state["plots"]);
        var herds = ArrayOrEmpty(state["herds"]);
        var structures = ArrayOrEmpty(state["structures"]);
        if (sources.Count > SourcesLimit) issues.Add("sources_limit");
        if (plots.Count > PlotsLimit) issues.Add("plots_limit");
        if (herds.Count > HerdsLimit) issues.Add("herds_limit");
        if (structures.Count > StructuresLimit) issues.Add("structures_limit");
        void Unique(IEnumerable<string> keys, string label)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var duplicate = false;
            foreach (var key in keys)
                if (!seen.Add(key)) duplicate = true;
            if (duplicate) issues.Add(label);
        }
        Unique(sources.Select(item => item is JsonObject obj ? Str(obj["id"]) ?? "" : ""), "duplicate_source_id");
        Unique(plots.Select(item => item is JsonObject obj ? Str(obj["id"]) ?? "" : ""), "duplicate_plot_id");
        Unique(herds.Select(item => item is JsonObject obj ? Str(obj["id"]) ?? "" : ""), "duplicate_herd_id");
        Unique(structures.Select(item => item is JsonObject obj ? $"{Str(obj["site"]) ?? ""}:{Str(obj["id"]) ?? ""}" : ":"), "duplicate_structure_id");
        return new FieldValidationResult(issues.Count == 0, issues);
    }

    static bool HasDefined(JsonObject obj, string key) => obj.ContainsKey(key);

    static bool TruthyNode(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        JsonValue v when v.TryGetValue<long>(out var l) => l != 0,
        JsonValue v when v.TryGetValue<int>(out var i) => i != 0,
        _ => true,
    };

    static string FieldKey(string value) => value.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant();

    static Dictionary<string, double> InventoryCountsFrom(FieldTickContext ctx, JsonObject state)
    {
        var counts = new Dictionary<string, double>(StringComparer.Ordinal);
        void Add(string? name, JsonNode? count)
        {
            if (string.IsNullOrEmpty(name)) return;
            var value = NumberOr(count, 0);
            if (value <= 0) return;
            var key = FieldKey(name);
            counts[key] = Round6((counts.TryGetValue(key, out var existing) ? existing : 0) + value);
        }
        var input = ctx.Inventory ?? state["inventory"];
        if (input is JsonArray stacks)
        {
            foreach (var item in stacks)
            {
                if (item is not JsonObject stack) continue;
                var holderNode = stack["holder"] is not null && TruthyNode(stack["holder"]) ? Str(stack["holder"]) : null;
                if (stack["holder"] is not null && TruthyNode(stack["holder"])
                    && holderNode != "party" && holderNode != "pc") continue;
                string? name = stack["name"] is not null ? Str(stack["name"]) : Str(stack["item"]);
                JsonNode? qtyNode = stack["quantity"] is not null ? stack["quantity"] : stack["count"];
                Add(name, qtyNode);
                if (stack["item"] is not null && TruthyNode(stack["item"]) && stack["name"] is not null && TruthyNode(stack["name"]))
                    Add(Str(stack["item"]), qtyNode);
            }
        }
        else if (input is JsonObject record)
        {
            foreach (var pair in record) Add(pair.Key, pair.Value);
        }
        if (ctx.InventoryCounts is not null)
            foreach (var pair in ctx.InventoryCounts) Add(pair.Key, pair.Value);
        return counts;
    }

    static double ConsumeInventory(Dictionary<string, double> counts, string? name, double wanted)
    {
        if (string.IsNullOrEmpty(name) || !(wanted > 0)) return 0;
        var key = FieldKey(name!);
        var available = counts.TryGetValue(key, out var a) ? a : 0;
        var consumed = Math.Max(0, Math.Min(available, wanted));
        if (consumed > 0) counts[key] = Round6(Math.Max(0, available - consumed));
        return Round6(consumed);
    }

    public static FieldTickResult TickField(JsonObject stateInput, FieldTickContext ctx)
    {
        var original = stateInput;
        var state = CloneObj(original);
        var fromMinute = NumberOr(JsonValue.Create(ctx.FromMinute), 0);
        var toMinute = Math.Max(fromMinute, NumberOr(JsonValue.Create(ctx.ToMinute), fromMinute));
        var fromDay = DayIndexAtMinute(fromMinute);
        var requestedToDay = DayIndexAtMinute(toMinute);
        var toDay = requestedToDay;
        var capped = false;
        if (toDay - fromDay > MaxFieldCatchupDays)
        {
            toDay = fromDay + MaxFieldCatchupDays;
            capped = true;
        }
        var events = new JsonArray();
        var inventory = new JsonArray();
        JsonNode sourceRef = ctx.SourceRef is not null
            ? Clone(ctx.SourceRef)!
            : JsonNode.Parse("{\"owner\":\"W3\",\"revision\":1}")!;
        if (capped)
        {
            events.Add(new JsonObject
            {
                ["eventId"] = $"ev:F1:{NumText(toDay)}:sim.catchup_capped:{NumText(fromDay)}:{NumText(requestedToDay)}",
                ["kind"] = "sim.catchup_capped",
                ["owner"] = "F1",
                ["sourceRef"] = Clone(sourceRef),
                ["atMinute"] = toDay * MinutesPerDay,
                ["data"] = new JsonObject
                {
                    ["fromDay"] = fromDay,
                    ["requestedToDay"] = requestedToDay,
                    ["cappedDay"] = toDay,
                },
            });
        }
        var weatherCache = new Dictionary<string, string>(StringComparer.Ordinal);
        var seasonCache = new Dictionary<string, string>(StringComparer.Ordinal);
        string WeatherTypeAt(string site, double day)
        {
            var key = $"{site}|{NumText(day)}";
            if (weatherCache.TryGetValue(key, out var cached)) return cached;
            var result = ctx.SiteWeather(site, day * MinutesPerDay) ?? "";
            weatherCache[key] = result;
            return result;
        }
        string SeasonAtSite(string site, double day)
        {
            var key = $"{site}|{NumText(day)}";
            if (seasonCache.TryGetValue(key, out var cached)) return cached;
            var season = ctx.SeasonAt(day, site) ?? "";
            seasonCache[key] = season;
            return season;
        }
        bool SourceEligible(JsonObject source, double day)
        {
            if (source["regrow"] is not JsonObject regrow) return false;
            if (regrow["seasons"] is JsonArray seasons && seasons.Count > 0)
            {
                var season = SeasonAtSite(Str(source["site"]) ?? "undefined", day);
                if (!seasons.Any(entry => Str(entry) == season)) return false;
            }
            if (regrow["needsWeather"] is JsonArray needs && needs.Count > 0)
            {
                var weather = WeatherTypeAt(Str(source["site"]) ?? "undefined", day);
                if (!needs.Any(entry => Str(entry) == weather)) return false;
            }
            return true;
        }
        double EligibleDaysSince(JsonObject source, double anchor, double day)
        {
            if (day <= anchor) return 0;
            var count = 0.0;
            for (var check = anchor + 1; check <= day; check += 1)
                if (SourceEligible(source, check)) count += 1;
            return count;
        }
        var counts = InventoryCountsFrom(ctx, state);
        var hasPlots = original["plots"] is JsonArray;
        var hasHerds = original["herds"] is JsonArray;
        var hasSources = original["sources"] is JsonArray;
        var hasStructures = original["structures"] is JsonArray;

        for (var day = fromDay + 1; day <= toDay; day += 1)
        {
            var boundaryMinute = day * MinutesPerDay;
            if (hasSources && state["sources"] is JsonArray sources)
            {
                foreach (var item in sources)
                {
                    if (item is not JsonObject source) continue;
                    if (source["regrow"] is not JsonObject regrow) continue;
                    if (source["id"] is null || !TruthyNode(source["id"])) continue;
                    var perDay = Math.Max(0, NumberOr(regrow["perDay"], 0));
                    if (perDay <= 0) continue;
                    var anchorNode = regrow["lastRegrowDay"];
                    var anchor = IsFiniteNumber(anchorNode) ? Math.Truncate(NumberOr(anchorNode, 0)) : fromDay;
                    if (day <= anchor) continue;
                    var eligibleDays = EligibleDaysSince(source, anchor, day);
                    if (eligibleDays <= 0) continue;
                    var minDays = Math.Max(1, Math.Truncate(NumberOr(regrow["minDays"], 1)));
                    if (eligibleDays < minDays) continue;
                    var totalAdd = Math.Floor(eligibleDays * perDay);
                    if (totalAdd <= 0) continue;
                    var cap = Math.Max(0, NumberOr(regrow["cap"], NumberOr(source["cap"], NumberOr(source["remaining"], 0))));
                    var before = NumberOr(source["remaining"], 0);
                    var nextRemaining = Math.Min(cap, before + totalAdd);
                    var amount = Round6(nextRemaining - before);
                    source["remaining"] = nextRemaining;
                    regrow["lastRegrowDay"] = day;
                    if (amount > 0)
                    {
                        var sourceSite = Str(source["site"]);
                        var sourceId = Str(source["id"])!;
                        events.Add(FieldEvent("field.source_regrown", sourceSite, sourceId, day, new JsonObject
                        {
                            ["site"] = source["site"] is null ? null : Clone(source["site"]),
                            ["sourceId"] = source["id"] is null ? null : Clone(source["id"]),
                            ["amount"] = amount,
                            ["remaining"] = nextRemaining,
                        }, sourceRef));
                    }
                }
            }
            if (hasPlots && state["plots"] is JsonArray plots)
            {
                foreach (var item in plots)
                {
                    if (item is not JsonObject plot) continue;
                    if (plot["id"] is null || !TruthyNode(plot["id"])) continue;
                    if (Str(plot["status"]) != "growing") continue;
                    var plantedDay = Math.Max(0, Math.Truncate(NumberOr(plot["plantedDay"], fromDay)));
                    var previousPointer = IsFiniteNumber(plot["lastTickDay"])
                        ? Math.Truncate(NumberOr(plot["lastTickDay"], 0))
                        : Math.Max(fromDay, plantedDay);
                    if (day <= previousPointer) continue;
                    var site = Str(plot["site"]) ?? "";
                    var crop = Str(plot["crop"]) ?? "";
                    var seasons = plot["seasons"] as JsonArray ?? new JsonArray();
                    var season = SeasonAtSite(site, day);
                    var plotId = Str(plot["id"])!;
                    if (seasons.Count > 0 && !seasons.Any(entry => Str(entry) == season))
                    {
                        plot["status"] = "withered";
                        plot["lastTickDay"] = day;
                        events.Add(FieldEvent("field.plot_withered", site, plotId, day, new JsonObject
                        {
                            ["plotId"] = plot["id"] is null ? null : Clone(plot["id"]),
                            ["site"] = site,
                            ["crop"] = crop,
                            ["day"] = day,
                            ["reason"] = "season",
                        }, sourceRef));
                        continue;
                    }
                    var rain = W3RainTypes.Contains(WeatherTypeAt(site, day));
                    var waterPerDay = Math.Max(0, NumberOr(plot["waterPerDay"], 0));
                    var debt = Math.Max(0, NumberOr(plot["waterDebt"], 0));
                    if (waterPerDay <= 0) debt = 0;
                    else if (rain) debt = Math.Max(0, Round6(debt - waterPerDay));
                    else debt = Round6(debt + waterPerDay);
                    plot["waterDebt"] = debt;
                    var oldPointer = previousPointer;
                    plot["lastTickDay"] = day;
                    if (waterPerDay > 0 && debt > waterPerDay * W3DroughtLimitDays + Eps)
                    {
                        plot["status"] = "withered";
                        events.Add(FieldEvent("field.plot_withered", site, plotId, day, new JsonObject
                        {
                            ["plotId"] = plot["id"] is null ? null : Clone(plot["id"]),
                            ["site"] = site,
                            ["crop"] = crop,
                            ["day"] = day,
                            ["reason"] = "drought",
                            ["waterDebt"] = debt,
                        }, sourceRef));
                        continue;
                    }
                    var growDays = Math.Max(1, NumberOr(plot["growDays"], 1));
                    var stages = Math.Max(1, Math.Truncate(NumberOr(plot["stages"], 1)));
                    var daysGrown = Math.Max(0, day - plantedDay);
                    var previousDaysGrown = Math.Max(0, oldPointer - plantedDay);
                    var stage = Math.Min(stages, Math.Floor((daysGrown / growDays) * stages));
                    var previousStage = Math.Min(stages, Math.Floor((previousDaysGrown / growDays) * stages));
                    if (daysGrown >= growDays && debt <= Eps)
                    {
                        plot["status"] = "ripe";
                        events.Add(FieldEvent("field.plot_ripe", site, plotId, day, new JsonObject
                        {
                            ["plotId"] = plot["id"] is null ? null : Clone(plot["id"]),
                            ["site"] = site,
                            ["crop"] = crop,
                            ["day"] = day,
                            ["stage"] = stages,
                            ["stages"] = stages,
                        }, sourceRef));
                        continue;
                    }
                    if (stage > previousStage && stage < stages)
                    {
                        events.Add(FieldEvent("field.plot_stage", site, plotId, day, new JsonObject
                        {
                            ["plotId"] = plot["id"] is null ? null : Clone(plot["id"]),
                            ["site"] = site,
                            ["crop"] = crop,
                            ["day"] = day,
                            ["stage"] = stage,
                            ["stages"] = stages,
                        }, sourceRef));
                    }
                }
            }
            if (hasHerds && state["herds"] is JsonArray herds)
            {
                foreach (var item in herds)
                {
                    if (item is not JsonObject herd) continue;
                    if (herd["id"] is null || !TruthyNode(herd["id"])) continue;
                    var pointer = IsFiniteNumber(herd["lastTickDay"])
                        ? Math.Truncate(NumberOr(herd["lastTickDay"], 0))
                        : fromDay;
                    if (day <= pointer) continue;
                    herd["lastTickDay"] = day;
                    var health = NumberOr(herd["health"], 0);
                    if (health <= 0)
                    {
                        herd["health"] = 0;
                        continue;
                    }
                    var herdCount = Math.Max(0, NumberOr(herd["count"], 0));
                    var need = Round6(Math.Max(0, NumberOr(herd["feedPerDay"], 0)) * herdCount);
                    var feedItem = Str(herd["feedItem"]) ?? "";
                    var consumed = ConsumeInventory(counts, feedItem, need);
                    if (consumed > 0)
                    {
                        var delta = new JsonObject
                        {
                            ["op"] = "take",
                            ["name"] = feedItem,
                            ["count"] = consumed,
                        };
                        delta["site"] = herd["site"] is null ? null : Clone(herd["site"]);
                        inventory.Add(delta);
                    }
                    if (consumed + Eps < need)
                    {
                        var missing = Round6(need - consumed);
                        health = Round6(Math.Max(0, health - W3HerdStarveHealthLoss));
                        herd["health"] = health;
                        var site = Str(herd["site"]);
                        events.Add(FieldEvent("field.herd_starved", site, Str(herd["id"])!, day, new JsonObject
                        {
                            ["herdId"] = herd["id"] is null ? null : Clone(herd["id"]),
                            ["site"] = herd["site"] is null ? null : Clone(herd["site"]),
                            ["kind"] = herd["kind"] is null ? null : Clone(herd["kind"]),
                            ["missing"] = missing,
                            ["health"] = health,
                            ["day"] = day,
                        }, sourceRef));
                        continue;
                    }
                    var every = Math.Max(1, Math.Truncate(NumberOr(herd["produceEveryDays"], 1)));
                    if (day % every != 0) continue;
                    var products = new JsonArray();
                    if (herd["products"] is JsonArray herdProducts)
                        foreach (var productNode in herdProducts)
                        {
                            if (productNode is not JsonObject product) continue;
                            if (product["name"] is null || !TruthyNode(product["name"])) continue;
                            var qty = NumberOr(product["count"], 0);
                            if (!(qty > 0)) continue;
                            var itemText = Str(product["item"]);
                            var productItem = itemText is not null && itemText.Length > 0 ? itemText : null;
                            var productOut = new JsonObject
                            {
                                ["name"] = Clone(product["name"]),
                                ["count"] = qty,
                            };
                            if (productItem is not null) productOut["item"] = productItem;
                            products.Add(productOut);
                            var delta = new JsonObject
                            {
                                ["op"] = "add",
                                ["name"] = Clone(product["name"]),
                                ["count"] = qty,
                            };
                            if (productItem is not null) delta["item"] = productItem;
                            delta["site"] = herd["site"] is null ? null : Clone(herd["site"]);
                            inventory.Add(delta);
                            var key = Str(product["name"])!;
                            counts[key] = Round6((counts.TryGetValue(key, out var existing) ? existing : 0) + qty);
                        }
                    if (products.Count > 0)
                    {
                        var site = Str(herd["site"]);
                        events.Add(FieldEvent("field.herd_produced", site, Str(herd["id"])!, day, new JsonObject
                        {
                            ["herdId"] = herd["id"] is null ? null : Clone(herd["id"]),
                            ["site"] = herd["site"] is null ? null : Clone(herd["site"]),
                            ["kind"] = herd["kind"] is null ? null : Clone(herd["kind"]),
                            ["products"] = products,
                            ["health"] = health,
                            ["day"] = day,
                        }, sourceRef));
                    }
                }
            }
            if (hasStructures && state["structures"] is JsonArray structures)
            {
                foreach (var item in structures)
                {
                    if (item is not JsonObject structure) continue;
                    if (structure["id"] is null || !TruthyNode(structure["id"])) continue;
                    var wearPerHour = NumberOr(structure["wearPerHour"], 0);
                    var collapse = TruthyBool(structure["collapseAtZero"]);
                    var statusDefined = structure.ContainsKey("status");
                    var lastWearDefined = structure.ContainsKey("lastWearDay");
                    if (wearPerHour <= 0 && !collapse && !statusDefined && !lastWearDefined) continue;
                    if (Str(structure["status"]) == "ruined") continue;
                    var pointer = IsFiniteNumber(structure["lastWearDay"])
                        ? Math.Truncate(NumberOr(structure["lastWearDay"], 0))
                        : fromDay;
                    if (day <= pointer) continue;
                    structure["lastWearDay"] = day;
                    var site = Str(structure["site"]) ?? "";
                    var weather = WeatherTypeAt(site, day);
                    var weatherFilter = structure["weather"] as JsonArray ?? new JsonArray();
                    var matches = weatherFilter.Count == 0 || weatherFilter.Any(entry => Str(entry) == weather);
                    if (!matches || wearPerHour <= 0)
                    {
                        if (!statusDefined || structure["status"] is null)
                            structure["status"] = StructureStatus(NumberOr(structure["durability"], 0), NumberOr(structure["max"], 1), collapse);
                        continue;
                    }
                    var max = Math.Max(Eps, NumberOr(structure["max"], 1));
                    var before = Math.Max(0, NumberOr(structure["durability"], 0));
                    var oldStatus = statusDefined && structure["status"] is not null
                        ? Str(structure["status"]) ?? StructureStatus(before, max, collapse)
                        : StructureStatus(before, max, collapse);
                    var after = Round6(Math.Max(0, before - wearPerHour * W3WearHoursPerDay));
                    structure["durability"] = after;
                    var nextStatus = StructureStatus(after, max, collapse);
                    structure["status"] = nextStatus;
                    if (nextStatus == oldStatus) continue;
                    if (nextStatus == "ruined") structure["ruinedAtMinute"] = boundaryMinute;
                    var structureId = Str(structure["id"])!;
                    var kind = nextStatus == "ruined" ? "field.structure_ruined" : "field.structure_damaged";
                    events.Add(FieldEvent(kind, site, structureId, day, new JsonObject
                    {
                        ["structureId"] = structure["id"] is null ? null : Clone(structure["id"]),
                        ["id"] = structure["id"] is null ? null : Clone(structure["id"]),
                        ["site"] = structure["site"] is null ? null : Clone(structure["site"]),
                        ["durability"] = after,
                        ["max"] = max,
                        ["from"] = oldStatus,
                        ["to"] = nextStatus,
                        ["day"] = day,
                    }, sourceRef));
                }
            }
        }
        return new FieldTickResult(state, inventory, events, new JsonArray());
    }

    public static string FormatFieldLine(JsonObject state, string? site, JsonObject? options = null)
    {
        var currentSite = site ?? "";
        if (currentSite.Length == 0) return "";
        var sources = ArrayOrEmpty(state["sources"]);
        var plots = ArrayOrEmpty(state["plots"]);
        var herds = ArrayOrEmpty(state["herds"]);
        var structures = ArrayOrEmpty(state["structures"]);
        var hasW3Field = sources.Any(item => item is JsonObject source && source["regrow"] is not null)
            || plots.Count > 0 || herds.Count > 0
            || structures.Any(item => item is JsonObject structure
                && (HasDefined(structure, "status") || TruthyBool(structure["collapseAtZero"]) || HasDefined(structure, "lastWearDay")));
        if (!hasW3Field) return "";
        var parts = new List<string>();
        double? day = options is not null && options.ContainsKey("day") && IsFiniteNumber(options["day"])
            ? Math.Max(0, Math.Truncate(NumberOr(options["day"], 0))) : null;
        foreach (var item in sources)
        {
            if (item is not JsonObject source || Str(source["site"]) != currentSite) continue;
            if (source["regrow"] is not null)
            {
                var regrow = source["regrow"] as JsonObject ?? new JsonObject();
                var sourceCap = NumberOrFallback(regrow["cap"], source["cap"] is not null && IsFiniteNumber(source["cap"]) ? source["cap"] : source["remaining"]);
                var remaining = Math.Floor(NumberOr(source["remaining"], 0));
                var capFloor = Math.Floor(sourceCap);
                parts.Add($"{JsText(source["id"])} {NumText(remaining)}/{NumText(capFloor)} (regrow {NumText(NumberOr(regrow["perDay"], 0))}/day)");
            }
            else
            {
                parts.Add($"{JsText(source["id"])} {NumText(Math.Floor(NumberOr(source["remaining"], 0)))}");
            }
        }
        foreach (var item in plots)
        {
            if (item is not JsonObject plot || Str(plot["site"]) != currentSite) continue;
            if (Str(plot["status"]) == "growing")
            {
                var growDays = Math.Max(1, NumberOr(plot["growDays"], 1));
                var plantedDay = Math.Max(0, NumberOr(plot["plantedDay"], 0));
                var referenceDay = day ?? Math.Max(plantedDay, NumberOr(plot["lastTickDay"], plantedDay));
                var left = Math.Max(0, Math.Ceiling(growDays - (referenceDay - plantedDay)));
                parts.Add($"{JsText(plot["crop"])} growing ({NumText(left)}d)");
            }
            else
            {
                parts.Add($"{JsText(plot["crop"])} {JsText(plot["status"])}");
            }
        }
        foreach (var item in herds)
        {
            if (item is not JsonObject herd || Str(herd["site"]) != currentSite) continue;
            parts.Add($"{JsText(herd["kind"])} {NumText(NumberOr(herd["count"], 0))} (health {NumText(Math.Floor(NumberOr(herd["health"], 0)))}, feed {NumText(NumberOr(herd["feedPerDay"], 0))}/day)");
        }
        foreach (var item in structures)
        {
            if (item is not JsonObject structure || Str(structure["site"]) != currentSite || Str(structure["status"]) == "ruined") continue;
            var status = Str(structure["status"]);
            var statusText = !string.IsNullOrEmpty(status) && status != "ok" ? $" ({status})" : "";
            parts.Add($"{JsText(structure["label"])} {NumText(Math.Floor(NumberOr(structure["durability"], 0)))}/{NumText(Math.Floor(NumberOr(structure["max"], 0)))}{statusText}");
        }
        if (parts.Count == 0) return "";
        var body = $"{currentSite}: {string.Join("; ", parts)}";
        var cap = Math.Max(0, Math.Truncate(NumberOr(options?["maxChars"], W3FieldLineMax)));
        var prefix = options is not null && options["prefix"] is JsonValue pv && pv.TryGetValue<string>(out var prefixText) ? prefixText : "";
        var text = prefix + body;
        if (text.Length <= cap) return text;
        if (cap <= 1) return text.Substring(0, (int)Math.Min(cap, text.Length));
        return text.Substring(0, (int)cap - 1).TrimEnd() + "\u2026";
    }
}
