using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record FieldAddResult(bool Ok, JsonObject? State = null, string? Code = null);
public sealed record FieldHarvestResult(bool Ok, JsonObject? State = null, JsonArray? Inventory = null, JsonObject? Event = null, string? Code = null);
public sealed record FieldRepairResult(bool Ok, JsonObject? State = null, JsonObject? Structure = null, string? Code = null);
public sealed record FieldValidationResult(bool Ok, IReadOnlyList<string> Issues);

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
