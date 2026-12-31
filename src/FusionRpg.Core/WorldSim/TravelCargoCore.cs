using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record CargoKnowledgeResult(JsonArray Definitions, JsonArray Entries);

/// <summary>
/// T8.4-5a travel/warehouse site identity + cargo timetable/preparation/progress/proof/
/// knowledge from snapshot <c>travel-locations.ts</c>, <c>warehouse-site.ts</c> and
/// <c>cargo.service.ts</c> (through cargoKnowledge). Prompt echo scrubbers and
/// normalizeInventoryStacks-dependent cargoChoices/change/guard stay W12/T8.4-6.
/// Golden vectors from snapshot TS under Node 25.
/// </summary>
public static class TravelCargoCore
{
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

    static double NumberOr(JsonNode? node, double fallback) => TryNumber(node, out var value) ? value : fallback;

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        JsonValue v when v.TryGetValue<long>(out var l) => l != 0,
        JsonValue v when v.TryGetValue<int>(out var i) => i != 0,
        _ => true,
    };

    static string NumText(double value)
    {
        if (double.IsNaN(value)) return "NaN";
        if (double.IsPositiveInfinity(value)) return "Infinity";
        if (double.IsNegativeInfinity(value)) return "-Infinity";
        return JsJson.NumberToString(value);
    }

    // ── Site helpers ────────────────────────────────────────────────────────

    public static string? TraveledPlaceName(JsonObject meta)
    {
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        if (meta["gameWorldRegions"] is JsonObject atlas && atlas["regions"] is JsonArray regions)
            foreach (var region in regions)
            {
                if (region is not JsonObject r || r["places"] is not JsonArray places) continue;
                foreach (var place in places)
                {
                    if (place is not JsonObject p) continue;
                    var placeId = Str(p["placeId"]);
                    var name = Str(p["name"]);
                    if (placeId is not null && name is not null && name.Trim().Length > 0)
                        names[placeId] = name.Trim();
                }
            }
        if (names.Count == 0) return null;
        var candidates = new List<string?>();
        candidates.Add(Places.HerePlaceId(meta));
        if (meta["gameWorldWalk"] is JsonObject walk && walk["to"] is JsonValue tv && tv.TryGetValue<string>(out var walkTo))
            candidates.Add(walkTo);
        if (meta["gameWorldRegions"] is JsonObject atlasObj && atlasObj["current"] is JsonObject current
            && current["placeId"] is JsonValue pv && pv.TryGetValue<string>(out var currentPlace))
            candidates.Add(currentPlace);
        foreach (var candidate in candidates)
            if (candidate is not null && names.TryGetValue(candidate, out var found)) return found;
        return null;
    }

    static string PlaceRefKey(JsonObject reference) =>
        $"{Str(reference["worldId"])}/{Str(reference["regionId"])}/{Str(reference["placeId"])}";

    static readonly Regex SafeWarehouseBag = new("^[a-z0-9]+/[a-z0-9]+/[a-z0-9]+$", RegexOptions.Compiled);

    public static JsonObject? WarehouseSite(JsonObject meta, string? fallback = null)
    {
        if (meta["gameTransitStop"] is not null && Truthy(meta["gameTransitStop"])) return null;
        if (meta["gameWorldRegions"] is JsonObject atlas && ExtensionLifecycle.IsExtensionEnabled(meta, "OPEN_WORLD"))
        {
            if (atlas["current"] is not JsonObject reference) return null;
            var worldId = Str(reference["worldId"]);
            var regionId = Str(reference["regionId"]);
            var placeId = Str(reference["placeId"]);
            if (worldId is null || regionId is null || placeId is null) return null;
            if (worldId.Length == 0 || regionId.Length == 0 || placeId.Length == 0) return null;
            if (worldId.Contains('/') || regionId.Contains('/') || placeId.Contains('/')) return null;
            if (Str(atlas["worldId"]) != worldId) return null;
            JsonObject? region = null;
            if (atlas["regions"] is JsonArray regions)
                foreach (var item in regions)
                    if (item is JsonObject r && Str(r["regionId"]) == regionId) { region = r; break; }
            if (region is null) return null;
            var placeOk = false;
            if (region["places"] is JsonArray places)
                foreach (var item in places)
                    if (item is JsonObject place && Str(place["placeId"]) == placeId
                        && !(place["ruined"] is not null && Truthy(place["ruined"])))
                    {
                        placeOk = true;
                        break;
                    }
            if (!placeOk) return null;
            var id = PlaceRefKey(reference);
            var bag = id.Length <= 70 && SafeWarehouseBag.IsMatch(id) ? id : "ref-" + Sha256Hex.Of(id);
            return new JsonObject { ["id"] = id, ["bag"] = bag };
        }
        var direct = Places.HerePlaceId(meta) ?? fallback;
        return !string.IsNullOrEmpty(direct) ? new JsonObject { ["id"] = direct, ["bag"] = direct } : null;
    }

    // ── Cargo timetable ─────────────────────────────────────────────────────

    static GameRouteException InvalidTimetable() =>
        new(400, "invalid_cargo_timetable", "Invalid cargo timetable");

    static string? TrimLabel(JsonNode? node)
    {
        var raw = Str(node);
        if (raw is null) return null;
        var trimmed = raw.Trim();
        return trimmed.Length is >= 1 and <= 128 ? trimmed : null;
    }

    static bool IsStamp(JsonNode? node) =>
        TryNumber(node, out var value) && double.IsFinite(value) && Math.Truncate(value) == value
        && value >= 0 && value <= 9007199254739551.0;

    static bool IsPrice(JsonNode? node) =>
        TryNumber(node, out var value) && double.IsFinite(value) && Math.Truncate(value) == value
        && value >= 1 && value <= 999999;

    static readonly Regex CargoRouteId = new("^[A-Za-z0-9_-]{1,48}$", RegexOptions.Compiled);
    static readonly HashSet<string> RouteKeys = new(StringComparer.Ordinal)
    {
        "id", "from", "to", "fromLabel", "toLabel", "item", "departureMinute", "arrivalMinute", "price", "currency",
        "obligationId", "outcome", "causeRef", "releaseMinute", "noticeMinutes", "buyer",
    };
    static readonly HashSet<string> OutcomeValues = new(StringComparer.Ordinal) { "delivered", "lost", "returned", "held" };

    static JsonObject? NormalizeCargoRoute(JsonNode? item)
    {
        if (item is not JsonObject raw) return null;
        if (raw["id"] is not JsonValue idv || !idv.TryGetValue<string>(out var id) || !CargoRouteId.IsMatch(id)) return null;
        var fromLabel = TrimLabel(raw["from"]);
        var toLabel = TrimLabel(raw["to"]);
        var itemLabel = TrimLabel(raw["item"]);
        var currency = TrimLabel(raw["currency"]);
        if (fromLabel is null || toLabel is null || itemLabel is null || currency is null) return null;
        if (!IsStamp(raw["departureMinute"]) || !IsStamp(raw["arrivalMinute"]) || !IsPrice(raw["price"])) return null;
        TryNumber(raw["departureMinute"], out var departure);
        TryNumber(raw["arrivalMinute"], out var arrival);
        TryNumber(raw["price"], out var price);
        string? routeFromLabel = null;
        if (raw.ContainsKey("fromLabel"))
        {
            routeFromLabel = TrimLabel(raw["fromLabel"]);
            if (routeFromLabel is null) return null;
        }
        string? routeToLabel = null;
        if (raw.ContainsKey("toLabel"))
        {
            routeToLabel = TrimLabel(raw["toLabel"]);
            if (routeToLabel is null) return null;
        }
        string? obligationId = null;
        if (raw.ContainsKey("obligationId"))
        {
            obligationId = TrimLabel(raw["obligationId"]);
            if (obligationId is null) return null;
        }
        var outcome = "delivered";
        if (raw.ContainsKey("outcome"))
        {
            var outcomeText = Str(raw["outcome"]);
            if (outcomeText is null || !OutcomeValues.Contains(outcomeText)) return null;
            outcome = outcomeText;
        }
        string? causeRef = null;
        if (raw.ContainsKey("causeRef"))
        {
            causeRef = TrimLabel(raw["causeRef"]);
            if (causeRef is null) return null;
        }
        double? releaseMinute = null;
        if (raw.ContainsKey("releaseMinute"))
        {
            if (!IsStamp(raw["releaseMinute"])) return null;
            TryNumber(raw["releaseMinute"], out var release);
            releaseMinute = release;
        }
        double? noticeMinutes = null;
        if (raw.ContainsKey("noticeMinutes"))
        {
            if (!IsStamp(raw["noticeMinutes"])) return null;
            TryNumber(raw["noticeMinutes"], out var notice);
            noticeMinutes = notice;
        }
        JsonObject? buyerOut = null;
        if (raw.ContainsKey("buyer"))
        {
            if (raw["buyer"] is not JsonObject buyer) return null;
            if (!IsStamp(buyer["atMinute"])) return null;
            TryNumber(buyer["atMinute"], out var buyerAt);
            var buyerName = TrimLabel(buyer["name"]);
            if (buyerName is null) return null;
            var witnesses = new JsonArray();
            if (buyer.ContainsKey("witnesses"))
            {
                if (buyer["witnesses"] is not JsonArray witnessArray || witnessArray.Count > 16) return null;
                foreach (var w in witnessArray)
                {
                    var wt = TrimLabel(w);
                    if (wt is null) return null;
                    witnesses.Add(wt);
                }
            }
            buyerOut = new JsonObject
            {
                ["atMinute"] = buyerAt,
                ["name"] = buyerName,
                ["witnesses"] = witnesses,
            };
        }
        if (!(arrival > departure) || itemLabel == currency || fromLabel == toLabel) return null;
        if (outcome != "delivered" && string.IsNullOrEmpty(causeRef)) return null;
        if (releaseMinute.HasValue && !(outcome == "held" && releaseMinute.Value > arrival)) return null;
        var output = new JsonObject
        {
            ["id"] = id,
            ["from"] = fromLabel,
            ["to"] = toLabel,
        };
        if (routeFromLabel is not null) output["fromLabel"] = routeFromLabel;
        if (routeToLabel is not null) output["toLabel"] = routeToLabel;
        output["item"] = itemLabel;
        output["departureMinute"] = departure;
        output["arrivalMinute"] = arrival;
        output["price"] = price;
        output["currency"] = currency;
        if (obligationId is not null) output["obligationId"] = obligationId;
        output["outcome"] = outcome;
        if (causeRef is not null) output["causeRef"] = causeRef;
        if (releaseMinute.HasValue) output["releaseMinute"] = releaseMinute.Value;
        if (noticeMinutes.HasValue) output["noticeMinutes"] = noticeMinutes.Value;
        if (buyerOut is not null) output["buyer"] = buyerOut;
        return output;
    }

    public static JsonArray CargoRoutes(JsonObject meta)
    {
        if (!ExtensionLifecycle.IsExtensionEnabled(meta, "A3")
            || !ExtensionLifecycle.IsExtensionEnabled(meta, "SIM2")
            || !ExtensionLifecycle.IsExtensionEnabled(meta, "F1"))
            return new JsonArray();
        var flag = ExtensionLifecycle.ExtensionFlag(meta, "A3");
        var config = flag?.Config;
        if (config is null || !config.ContainsKey("cargo")) return new JsonArray();
        if (config["cargo"] is not JsonArray rawRoutes || rawRoutes.Count > 32) throw InvalidTimetable();
        var routes = new JsonArray();
        var seenIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in rawRoutes)
        {
            var normalized = NormalizeCargoRoute(raw);
            if (normalized is null) throw InvalidTimetable();
            var id = Str(normalized["id"])!;
            if (!seenIds.Add(id)) throw InvalidTimetable();
            routes.Add(normalized);
        }
        return routes;
    }

    public static double CargoMinute(JsonObject meta)
    {
        var t = meta["gameTime"] as JsonObject;
        double day = 1, hour = 0, minute = 0;
        if (t is not null)
        {
            if (t["day"] is not null && TryNumber(t["day"], out var dv)) day = dv;
            if (t["hour"] is not null && TryNumber(t["hour"], out var hv)) hour = hv;
            if (t["minute"] is not null && TryNumber(t["minute"], out var mv)) minute = mv;
        }
        return (day - 1) * 1440 + hour * 60 + minute;
    }

    static string? CargoSiteBag(JsonObject meta, string reference)
    {
        var parts = reference.Split('/');
        var worldId = parts.Length > 0 ? parts[0] : null;
        var regionId = parts.Length > 1 ? parts[1] : null;
        var placeId = parts.Length > 2 ? parts[2] : null;
        if (parts.Length == 3 && !string.IsNullOrEmpty(worldId) && !string.IsNullOrEmpty(regionId) && !string.IsNullOrEmpty(placeId)
            && meta["gameWorldRegions"] is JsonObject atlas)
        {
            var overrideMeta = CloneObj(meta);
            overrideMeta.Remove("gameTransitStop");
            var nextAtlas = CloneObj(atlas);
            nextAtlas["current"] = new JsonObject
            {
                ["worldId"] = worldId,
                ["regionId"] = regionId,
                ["placeId"] = placeId,
            };
            overrideMeta["gameWorldRegions"] = nextAtlas;
            return WarehouseSite(overrideMeta)?["bag"] is JsonValue bv && bv.TryGetValue<string>(out var bag) ? bag : null;
        }
        return reference.Length <= 70 ? reference : null;
    }

    static string BuyerRef(JsonObject route)
    {
        var buyer = route["buyer"] is null ? null : Clone(route["buyer"]);
        var material = new JsonArray(
            route["id"] is null ? null : Clone(route["id"]),
            route["to"] is null ? null : Clone(route["to"]),
            route["item"] is null ? null : Clone(route["item"]),
            buyer);
        return Sha256Hex.Of(JsJson.Stringify(material));
    }

    public static JsonArray PrepareCargo(JsonObject meta)
    {
        var output = new JsonArray();
        foreach (var routeItem in CargoRoutes(meta))
        {
            var route = (JsonObject)routeItem!;
            var to = Str(route["to"]) ?? "";
            var bag = CargoSiteBag(meta, to);
            if (bag is null) continue;
            var plan = CloneObj(route);
            plan.Remove("buyer");
            plan["holder"] = WarehouseCore.WarehouseHolder(bag);
            if (route["buyer"] is JsonObject buyer)
            {
                if (buyer["atMinute"] is not null && TryNumber(buyer["atMinute"], out var sale))
                    plan["sale"] = sale;
                plan["witnessRef"] = BuyerRef(route);
            }
            output.Add(plan);
        }
        return output;
    }

    public static double? CargoBoundary(JsonArray plans, double from, double to)
    {
        var best = double.PositiveInfinity;
        foreach (var item in plans)
        {
            if (item is not JsonObject route) continue;
            foreach (var key in new[] { "departureMinute", "arrivalMinute", "releaseMinute", "sale" })
            {
                if (route.ContainsKey(key) && route[key] is not null && TryNumber(route[key], out var at))
                {
                    var candidate = at + 1440;
                    if (candidate > from && candidate <= to) best = Math.Min(best, candidate);
                }
            }
        }
        return double.IsInfinity(best) ? null : best;
    }

    static bool StrictNumberEquals(JsonNode? left, JsonNode? right) =>
        TryNumber(left, out var l) && TryNumber(right, out var r) && l == r;

    static bool SameItem(JsonObject stack, string item)
    {
        if (stack["bound"] is not null && Truthy(stack["bound"])) return false;
        if (stack["equipped"] is not null && Truthy(stack["equipped"])) return false;
        var stackItem = stack["item"] is not null ? Str(stack["item"]) : Str(stack["name"]);
        if (stackItem != item) return false;
        return TryNumber(stack["quantity"], out var qty) && qty > 0;
    }

    static bool InBag(JsonObject stack) =>
        stack["holder"] is null || !Truthy(stack["holder"]) || Str(stack["holder"]) == "bag";

    public static JsonArray ProgressCargo(JsonArray plans, JsonObject economy, JsonArray inventory, double minute)
    {
        var hadRecordsArray = economy["transfers"] is JsonArray;
        var records = economy["transfers"] as JsonArray ?? new JsonArray();
        var stacks = CloneArr(inventory);
        foreach (var item in plans)
        {
            if (item is not JsonObject plan) continue;
            var planId = Str(plan["id"]);
            JsonObject? ship = null;
            foreach (var recItem in records)
                if (recItem is JsonObject rec
                    && Str(rec["routeId"]) == planId
                    && Str(rec["operation"]) == "dispatch"
                    && Str(rec["status"]) == "in_transit")
                { ship = rec; break; }
            if (ship is null) continue;
            if (Str(ship["toHolder"]) != Str(plan["holder"])) continue;
            if (Str(ship["itemId"]) != Str(plan["item"])) continue;
            if (!StrictNumberEquals(ship["departureMinute"], plan["departureMinute"])) continue;
            if (!StrictNumberEquals(ship["arrivalMinute"], plan["arrivalMinute"])) continue;
            var transferId = Str(ship["transferId"]) ?? "undefined";
            var cargoStackId = Str(ship["cargoStackId"]);
            JsonObject? parcel = null;
            var parcelCount = 0;
            foreach (var stackItem in stacks)
                if (stackItem is JsonObject stack && Str(stack["id"]) == cargoStackId
                    && Str(stack["holder"]) == WarehouseCore.TransferHolder(transferId))
                { parcel = stack; parcelCount++; }
            if (parcelCount != 1 || parcel is null
                || !StrictNumberEquals(parcel["quantity"], ship["quantity"])
                || !SameItem(parcel, Str(plan["item"]) ?? ""))
                throw new InvalidOperationException("Cargo ownership mismatch");
            if (StrictNumberEquals(ship["departureMinute"], JsonValue.Create(minute)))
                ship["departedAtMinute"] = minute;
            var departedTruthy = ship["departedAtMinute"] is not null && Truthy(ship["departedAtMinute"]);
            var atArrival = StrictNumberEquals(ship["arrivalMinute"], JsonValue.Create(minute));
            var atRelease = plan["releaseMinute"] is not null && StrictNumberEquals(plan["releaseMinute"], JsonValue.Create(minute));
            if (!departedTruthy || (!atArrival && !atRelease)) continue;
            var outcome = Str(plan["outcome"]) ?? "delivered";
            if (outcome == "held" && !atRelease)
            {
                ship["heldAtMinute"] = minute;
                if (plan["causeRef"] is JsonObject || plan["causeRef"] is JsonValue cv && cv.TryGetValue<string>(out _))
                    ship["causeRef"] = Clone(plan["causeRef"]);
                else if (plan["causeRef"] is null) ship.Remove("causeRef");
                continue;
            }
            ship["status"] = outcome == "held" ? "delivered" : outcome;
            ship["settledAtMinute"] = minute;
            if (outcome == "lost")
            {
                if (plan["causeRef"] is not null) ship["lossRef"] = Clone(plan["causeRef"]);
                var remaining = new JsonArray();
                foreach (var stackItem in stacks)
                {
                    if (ReferenceEquals(stackItem, parcel)) continue;
                    if (stackItem is JsonObject s) remaining.Add(CloneObj(s));
                }
                stacks = remaining;
            }
            else
            {
                var nextStacks = new JsonArray();
                var returned = Str(ship["status"]) == "returned";
                var holderNode = returned ? ship["fromHolder"] : ship["toHolder"];
                foreach (var stackItem in stacks)
                {
                    if (stackItem is JsonObject stack && ReferenceEquals(stack, parcel))
                    {
                        var updated = CloneObj(stack);
                        if (holderNode is not null) updated["holder"] = Clone(holderNode);
                        else updated.Remove("holder");
                        nextStacks.Add(updated);
                    }
                    else if (stackItem is JsonObject other) nextStacks.Add(CloneObj(other));
                }
                stacks = nextStacks;
            }
        }
        foreach (var item in plans)
        {
            if (item is not JsonObject plan) continue;
            if (plan["sale"] is null || !StrictNumberEquals(plan["sale"], JsonValue.Create(minute))) continue;
            var planId = Str(plan["id"]);
            if (records.Any(recItem => recItem is JsonObject rec && Str(rec["routeId"]) == planId && Str(rec["operation"]) == "sale"))
                continue;
            var planHolder = Str(plan["holder"]);
            var arrivals = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var recItem in records)
            {
                if (recItem is not JsonObject rec) continue;
                if (Str(rec["toHolder"]) != planHolder || Str(rec["status"]) != "delivered") continue;
                var key = Str(rec["cargoStackId"]) ?? "";
                var value = rec["settledAtMinute"] is not null && TryNumber(rec["settledAtMinute"], out var settled)
                    ? settled : NumberOr(rec["atMinute"], double.NaN);
                arrivals[key] = value;
            }
            var planItem = Str(plan["item"]) ?? "";
            var stock = stacks
                .OfType<JsonObject>()
                .Where(stack => SameItem(stack, planItem) && (planHolder is not null ? Str(stack["holder"]) == planHolder : InBag(stack)))
                .OrderBy(stack => arrivals.TryGetValue(Str(stack["id"]) ?? "", out var at) ? at : -1)
                .ToList();
            if (stock.Count == 0) continue;
            var stackId = Str(stock[0]["id"]) ?? "";
            var saleId = "cargo-sale-" + (planId ?? "undefined");
            var movementInput = new JsonObject
            {
                ["stackId"] = stackId,
                ["transferId"] = saleId,
                ["toHolder"] = "buyer",
                ["status"] = "delivered",
                ["atMinute"] = minute,
                ["quantity"] = 1,
                ["records"] = CloneArr(records),
                ["causeRef"] = "market:" + (planId ?? "undefined"),
            };
            var sold = WarehouseCore.TransferStack(stacks, movementInput);
            if (!sold.Ok || sold.AlreadyApplied) throw new InvalidOperationException("Cargo sale conflict");
            var record = CloneObj(sold.Record!);
            if (plan["item"] is not null) record["itemId"] = Clone(plan["item"]);
            record["operation"] = "sale";
            if (plan["id"] is not null) record["routeId"] = Clone(plan["id"]);
            if (plan["witnessRef"] is not null) record["witnessRef"] = Clone(plan["witnessRef"]);
            record["settledAtMinute"] = minute;
            if (plan["price"] is not null) record["price"] = Clone(plan["price"]);
            if (plan["currency"] is not null) record["currency"] = Clone(plan["currency"]);
            records.Add(record);
            stacks = sold.Stacks!;
        }
        if (!hadRecordsArray && records.Count > 0) economy["transfers"] = records;
        return stacks;
    }

    public static JsonObject? ProofOfDelivery(JsonArray? records, string id, double day)
    {
        if (records is null) return null;
        foreach (var item in records)
        {
            if (item is not JsonObject record) continue;
            if (Str(record["obligationId"]) != id) continue;
            var operation = Str(record["operation"]);
            if (operation is not ("dispatch" or "deliver")) continue;
            if (Str(record["status"]) != "delivered") continue;
            var routeId = record["routeId"];
            if (routeId is null || !Truthy(routeId)) continue;
            var cargoStackId = record["cargoStackId"];
            if (cargoStackId is null || !Truthy(cargoStackId)) continue;
            if (!StrictNumberEquals(record["quantity"], JsonValue.Create(1.0))) continue;
            var toHolder = Str(record["toHolder"]);
            if (toHolder is null || !toHolder.StartsWith("warehouse:", StringComparison.Ordinal)) continue;
            if (!record.ContainsKey("settledAtMinute")) continue;
            var settledNode = record["settledAtMinute"];
            var settled = settledNode is null ? 0 : NumberOr(settledNode, double.NaN);
            if (!(settled < day * 1440)) continue;
            return CloneObj(record);
        }
        return null;
    }

    public static CargoKnowledgeResult CargoKnowledge(JsonObject meta, string chatId)
    {
        var definitions = new JsonArray();
        var entries = new JsonArray();
        if (!ExtensionLifecycle.IsExtensionEnabled(meta, "S1"))
            return new CargoKnowledgeResult(definitions, entries);
        var economy = ContractCore.NormalizeEconomyState(meta["gameEconomy"]);
        var records = economy["transfers"] as JsonArray ?? new JsonArray();
        var routes = CargoRoutes(meta);
        var minute = CargoMinute(meta);
        foreach (var routeItem in routes)
        {
            if (routeItem is not JsonObject route) continue;
            if (route["buyer"] is not JsonObject buyer) continue;
            var buyerRef = BuyerRef(route);
            JsonObject? proof = null;
            foreach (var recItem in records)
            {
                if (recItem is not JsonObject record) continue;
                if (Str(record["routeId"]) != Str(route["id"])) continue;
                if (Str(record["operation"]) != "sale") continue;
                if (Str(record["status"]) != "delivered") continue;
                if (Str(record["itemId"]) != Str(route["item"])) continue;
                if (Str(record["witnessRef"]) != buyerRef) continue;
                if (!StrictNumberEquals(record["settledAtMinute"], buyer["atMinute"])) continue;
                proof = record;
                break;
            }
            var buyerAt = NumberOr(buyer["atMinute"], double.NaN);
            if (proof is null || buyerAt > minute) continue;
            var factId = "cargo." + Str(route["id"]) + ".buyer";
            var occurred = buyerAt + 1440;
            definitions.Add(new JsonObject
            {
                ["id"] = factId,
                ["source"] = "prose",
                ["text"] = buyer["name"] is null ? null : Clone(buyer["name"]),
                ["secret"] = true,
                ["site"] = route["to"] is null ? null : Clone(route["to"]),
                ["kind"] = "fact",
                ["derivedBy"] = "sim",
                ["occurredAtMinute"] = occurred,
            });
            var witnessSeen = new HashSet<string>(StringComparer.Ordinal);
            if (buyer["witnesses"] is JsonArray witnesses)
                foreach (var witness in witnesses)
                {
                    var holderId = Str(witness);
                    if (holderId is null || !witnessSeen.Add(holderId)) continue;
                    var transferId = Str(proof["transferId"]) ?? "undefined";
                    var eventId = transferId + ":" + holderId;
                    entries.Add(new JsonObject
                    {
                        ["eventId"] = eventId,
                        ["holderId"] = holderId,
                        ["factId"] = factId,
                        ["factSource"] = "prose",
                        ["stance"] = "knows",
                        ["via"] = "seen",
                        ["atMinute"] = occurred,
                        ["sourceRef"] = new JsonObject
                        {
                            ["chatId"] = chatId,
                            ["messageId"] = "",
                            ["swipeIndex"] = 0,
                            ["owner"] = "S1",
                            ["eventId"] = eventId,
                            ["effectId"] = transferId,
                            ["revision"] = 0,
                        },
                    });
                }
        }
        return new CargoKnowledgeResult(definitions, entries);
    }
}
