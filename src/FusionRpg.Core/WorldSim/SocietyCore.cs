using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Society pure core from snapshot <c>shared/features/ext/society.ts</c> (W8 T8.4-1):
/// deed weights, decayed regard, triad, honour/renown/bands, grudge/grip/offer,
/// betrayal pressure/step, faction state war/truce/claim/relation/limits.
/// Golden vectors from snapshot TS under Node 25. Uses WorldStream (world compile PRNG).
/// </summary>
public static class SocietyCore
{
    static readonly IReadOnlyDictionary<string, double> ActionModifiers = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["helped"] = 15, ["rescued"] = 25, ["gifted"] = 10, ["complimented"] = 5, ["defended"] = 20,
        ["traded_fair"] = 8, ["healed"] = 12, ["freed"] = 20, ["allied"] = 30, ["threatened"] = -20,
        ["attacked"] = -30, ["robbed"] = -25, ["insulted"] = -10, ["lied"] = -15, ["betrayed"] = -40,
        ["ignored"] = -5, ["deceived"] = -15, ["killed_ally"] = -50, ["questioned"] = 0, ["met"] = 3,
        ["traded"] = 5, ["intimidated"] = -10, ["persuaded"] = 2, ["bribed"] = -3, ["promise_kept"] = 12,
        ["promise_broken"] = -20, ["debt_paid"] = 10, ["debt_defaulted"] = -20, ["contract_kept"] = 15,
        ["contract_broken"] = -25, ["favor_returned"] = 12,
    };

    static readonly IReadOnlyDictionary<string, double> SocialOnlyWeight = new Dictionary<string, double>(StringComparer.Ordinal)
    {
        ["spurned"] = -15, ["married"] = 30, ["abandoned"] = -30, ["joined_faction"] = -10,
    };

    const double HalfLifePositive = 120;
    const double HalfLifeNegative = 365;

    static double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(high, value));
    static double JsRound(double value) => Math.Floor(value + 0.5);
    static bool IsPc(string? holder) => holder == "pc" || holder == "party";

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;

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

    static double NumberOr(JsonNode? node, double fallback = double.NaN) =>
        TryNumber(node, out var value) ? value : fallback;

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

    public static double DeedWeight(string? kind)
    {
        if (kind is null) return 0;
        if (SocialOnlyWeight.TryGetValue(kind, out var social)) return social;
        return ActionModifiers.TryGetValue(kind, out var action) ? action : 0;
    }

    public static double DeedWeightFor(string? kind) => DeedWeight(kind);

    public static JsonObject CreateDeedEntry(JsonObject input)
    {
        var output = CloneObj(input);
        var ordinal = input.ContainsKey("ordinal") && input["ordinal"] is not null ? NumberOr(input["ordinal"], 0) : 0;
        output["ordinal"] = JsonValue.Create(ordinal)!;
        output["weight"] = DeedWeight(Str(input["kind"]));
        return output;
    }

    public static double BaseRegard(double seed, string? a, string? b)
    {
        var pair = new[] { a ?? "undefined", b ?? "undefined" };
        Array.Sort(pair, StringComparer.Ordinal);
        return WorldStream.Stream(seed, "regard", pair[0], pair[1])() * 20 - 5;
    }

    static double Decay(double weight, double age) =>
        Math.Pow(0.5, Math.Max(0, age) / (weight < 0 ? HalfLifeNegative : HalfLifePositive));

    static double DeedWeightEffective(JsonObject deed)
    {
        var weightNode = deed.TryGetPropertyValue("weight", out var w) ? w : null;
        if (weightNode is not null && Truthy(weightNode) && TryNumber(weightNode, out var weight)) return weight;
        return DeedWeight(Str(deed["kind"]));
    }

    public static double RegardCore(JsonArray deeds, double seed, double day, string? a, string? b)
    {
        double sum = 0;
        foreach (var item in deeds)
        {
            if (item is not JsonObject deed) continue;
            if (Str(deed["by"]) != a || Str(deed["toward"]) != b) continue;
            if (!TryNumber(deed["day"], out var deedDay) || !(deedDay <= day)) continue;
            var weight = DeedWeightEffective(deed);
            sum += weight * Decay(weight, day - deedDay);
        }
        return Clamp(BaseRegard(seed, a, b) + sum, -100, 100);
    }

    static List<string> NeighbourIds(JsonArray deeds, string a)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in deeds)
        {
            if (item is not JsonObject deed) continue;
            var by = Str(deed["by"]);
            var toward = Str(deed["toward"]);
            if (by == a && toward is not null) ids.Add(toward);
            else if (toward == a && by is not null) ids.Add(by);
        }
        var sorted = ids.ToList();
        sorted.Sort(StringComparer.Ordinal);
        return sorted;
    }

    public static string? TopNeighbour(JsonArray deeds, double seed, double day, string a)
    {
        string? bestId = null;
        double bestRegard = 0;
        foreach (var id in NeighbourIds(deeds, a))
        {
            var value = RegardCore(deeds, seed, day, a, id);
            if (bestId is null || value > bestRegard || (value == bestRegard && string.CompareOrdinal(id, bestId) < 0))
            {
                bestId = id;
                bestRegard = value;
            }
        }
        return bestId;
    }

    public static double Triad(JsonArray deeds, double seed, double day, string a, string b)
    {
        if (a == b) return 0;
        var via = TopNeighbour(deeds, seed, day, a);
        if (via is null || via == b) return 0;
        return Clamp((RegardCore(deeds, seed, day, a, via) * RegardCore(deeds, seed, day, via, b)) / 400, -15, 15);
    }

    static JsonArray Deeds(JsonObject state) => state["deeds"] as JsonArray ?? new JsonArray();

    public static double Regard(JsonObject state, string? a, string? b)
    {
        var seed = NumberOr(state["seed"]);
        var day = NumberOr(state["day"]);
        if (IsPc(a) || IsPc(b))
        {
            var other = IsPc(a) ? b : a;
            if (state["pcRegard"] is JsonObject pcRegard && other is not null
                && pcRegard.TryGetPropertyValue(other, out var value) && value is not null && TryNumber(value, out var regardValue))
                return regardValue;
            return 0;
        }
        var deeds = Deeds(state);
        return Clamp(RegardCore(deeds, seed, day, a, b) + Triad(deeds, seed, day, a ?? "undefined", b ?? "undefined"), -100, 100);
    }

    public static double HonourBase(double seed, string a) => WorldStream.Stream(seed, "honour", a)() * 100;

    public static double Honour(JsonObject state, string a)
    {
        var seed = NumberOr(state["seed"]);
        var day = NumberOr(state["day"]);
        var deeds = Deeds(state);
        int Count(string kind) => deeds.Count(item => item is JsonObject deed
            && Str(deed["by"]) == a && Str(deed["kind"]) == kind
            && TryNumber(deed["day"], out var deedDay) && deedDay <= day);
        double baseValue;
        if (state["authorHonour"] is JsonObject authorHonour
            && authorHonour.TryGetPropertyValue(a, out var authorNode) && authorNode is not null && TryNumber(authorNode, out var authorValue))
            baseValue = authorValue;
        else
            baseValue = HonourBase(seed, a);
        return Clamp(baseValue - 8 * Count("betrayed") - 5 * Count("abandoned") - 4 * Count("promise_broken"), 0, 100);
    }

    public static double RenownFromMilestones(JsonArray milestones)
    {
        double sum = 0;
        foreach (var item in milestones)
        {
            if (item is not JsonObject milestone) continue;
            if (milestone.TryGetPropertyValue("weight", out var weightNode) && weightNode is not null)
                sum += NumberOr(weightNode);
            else
            {
                var kind = Str(milestone["kind"]);
                sum += kind == "realm" || kind == "mastery" ? 2 : 1;
            }
        }
        return sum;
    }

    public static string BandOf(double value)
    {
        if (value >= 80) return "devoted";
        if (value >= 50) return "allied";
        if (value >= 20) return "friendly";
        if (value >= -20) return "neutral";
        if (value >= -50) return "unfriendly";
        if (value >= -80) return "hostile";
        return "enemy";
    }

    public static double Grudge01(double regardValue) => Clamp((-regardValue - 20) / 60, 0, 1);

    public static double Grip01(JsonObject state, string a, string b)
    {
        if (state["obligations"] is not JsonArray obligations) return 0;
        double sum = 0;
        foreach (var item in obligations)
        {
            if (item is not JsonObject obligation) continue;
            if (Str(obligation["status"]) != "open") continue;
            var fromId = Str(obligation["fromId"]);
            var toId = Str(obligation["toId"]);
            if (!((fromId == a || toId == a) && (fromId == b || toId == b))) continue;
            sum += Str(obligation["kind"]) == "debt" ? 0.4 : 0.2;
        }
        return Clamp(sum, 0, 1);
    }

    static string? FactionOf(JsonObject state, string? holder)
    {
        if (holder is null || state["factions"] is not JsonObject factions) return null;
        return factions.TryGetPropertyValue(holder, out var node) ? Str(node) : null;
    }

    public static double Offer01(JsonObject state, string a)
    {
        var seed = NumberOr(state["seed"]);
        var day = NumberOr(state["day"]);
        var faction = FactionOf(state, a);
        var deeds = Deeds(state);
        var others = NeighbourIds(deeds, a);
        if (!string.IsNullOrEmpty(faction))
            others = others.Where(id => FactionOf(state, id) != faction).ToList();
        double best = 0;
        foreach (var id in others)
            best = Math.Max(best, RegardCore(deeds, seed, day, a, id));
        return Clamp(best / 100, 0, 1);
    }

    public static double BetrayalPressure(JsonObject state, string a, string b)
    {
        var regardValue = Regard(state, a, b);
        return JsRound(Clamp(100 * Grudge01(regardValue) * (1 - Honour(state, a) / 100) * (1 + Offer01(state, a)) * (1 - Grip01(state, a, b)), 0, 100));
    }

    public static string BetrayalStep(double pressure, double daysSinceBinding = 0, bool hasWitness = false)
    {
        if (pressure >= 60 && daysSinceBinding >= 21) return "betray";
        if (pressure >= 45 && daysSinceBinding >= 21 && hasWitness) return "expose";
        if (pressure >= 25) return "brew";
        if (pressure < 15 && daysSinceBinding >= 30) return "fade";
        return "none";
    }

    // ── Faction state ───────────────────────────────────────────────────────

    public static JsonObject CreateFactionState() => new()
    {
        ["claims"] = new JsonArray(),
        ["wars"] = new JsonArray(),
        ["truces"] = new JsonArray(),
        ["grudges"] = new JsonArray(),
        ["ranks"] = new JsonObject(),
        ["purses"] = new JsonObject(),
        ["goals"] = new JsonObject(),
    };

    static bool _TryRelationDate(JsonObject record, string key, out double value)
    {
        value = 0;
        if (!record.TryGetPropertyValue(key, out var node) || node is null) return false;
        if (!TryNumber(node, out value)) return false;
        return true;
    }

    public static bool FactionAtWar(JsonObject state, string? a, string? b, double day)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b) return false;
        bool PairHas(JsonObject record) =>
            (Str(record["a"]) == a && Str(record["b"]) == b) || (Str(record["a"]) == b && Str(record["b"]) == a);
        var wars = state["wars"] as JsonArray;
        JsonObject? war = null;
        if (wars is not null)
            foreach (var item in wars)
            {
                if (item is not JsonObject record || !PairHas(record)) continue;
                if (!TryNumber(record["fromDay"], out var fromDay) || !(fromDay <= day)) continue;
                if (!record.TryGetPropertyValue("toDay", out var toNode))
                {
                    war = record;
                    break;
                }
                var toDay = NumberOr(toNode);
                if (toDay >= day) { war = record; break; }
            }
        if (war is null) return false;
        var truces = state["truces"] as JsonArray;
        if (truces is not null)
            foreach (var item in truces)
            {
                if (item is not JsonObject record || !PairHas(record)) continue;
                if (!TryNumber(record["fromDay"], out var fromDay) || !(fromDay <= day)) continue;
                if (!record.TryGetPropertyValue("untilDay", out var untilNode)) return false;
                var untilDay = NumberOr(untilNode);
                if (untilDay >= day) return false;
            }
        return true;
    }

    public static JsonObject ClaimPlace(JsonObject state, string? faction, string? placeId, double day, string? causeRef)
    {
        if (string.IsNullOrWhiteSpace(causeRef) || string.IsNullOrEmpty(faction) || string.IsNullOrEmpty(placeId))
            throw new InvalidOperationException("claim requires causeRef");
        var claims = state["claims"] as JsonArray ?? new JsonArray();
        foreach (var item in claims)
            if (item is JsonObject claim && Str(claim["faction"]) == faction && Str(claim["placeId"]) == placeId)
                return CloneObj(state);
        var placeClaims = claims.Count(item => item is JsonObject claim && Str(claim["placeId"]) == placeId);
        if (placeClaims >= 2) throw new InvalidOperationException("claim limit");
        var next = CloneObj(state);
        var nextClaims = state["claims"] is JsonArray existing ? (JsonArray)Clone(existing)! : new JsonArray();
        nextClaims.Add(new JsonObject
        {
            ["faction"] = faction,
            ["placeId"] = placeId,
            ["sinceDay"] = day,
            ["causeRef"] = causeRef,
        });
        next["claims"] = nextClaims;
        return next;
    }

    public static JsonObject SetFactionRelation(JsonObject state, JsonObject input)
    {
        var causeRef = Str(input["causeRef"]);
        var a = Str(input["a"]);
        var b = Str(input["b"]);
        if (string.IsNullOrWhiteSpace(causeRef) || string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b) || a == b)
            throw new InvalidOperationException("relation change requires causeRef");
        var next = CloneObj(state);
        var relation = Str(input["relation"]);
        if (relation == "war")
        {
            var wars = next["wars"] as JsonArray ?? new JsonArray();
            wars.Add(new JsonObject
            {
                ["a"] = a,
                ["b"] = b,
                ["fromDay"] = NumberOr(input["day"]),
                ["causeRef"] = causeRef,
            });
            next["wars"] = wars;
        }
        else
        {
            var truces = next["truces"] as JsonArray ?? new JsonArray();
            var record = new JsonObject
            {
                ["a"] = a,
                ["b"] = b,
                ["fromDay"] = NumberOr(input["day"]),
            };
            if (input.ContainsKey("untilDay"))
                record["untilDay"] = input["untilDay"] is null ? null : Clone(input["untilDay"]);
            record["causeRef"] = causeRef;
            truces.Add(record);
            next["truces"] = truces;
        }
        return next;
    }

    public static List<string> SocialLimitIssues(JsonObject state, double maxClaims, double maxActiveFactionPairs, double? day = null)
    {
        var issues = new List<string>();
        var claims = state["claims"] as JsonArray ?? new JsonArray();
        if (claims.Count > maxClaims)
            issues.Add($"claims {claims.Count} > {JsJson.NumberToString(maxClaims)}");
        var activePairs = new HashSet<string>(StringComparer.Ordinal);
        void Consider(JsonArray? relations, string toKey)
        {
            if (relations is null) return;
            foreach (var item in relations)
            {
                if (item is not JsonObject record) continue;
                if (!TryNumber(record["fromDay"], out var fromDay)) fromDay = double.NaN;
                bool include;
                if (!day.HasValue)
                {
                    include = !record.ContainsKey(toKey);
                }
                else
                {
                    var toNode = record.TryGetPropertyValue(toKey, out var node) ? node : null;
                    var until = toNode is null ? double.PositiveInfinity : NumberOr(toNode, double.PositiveInfinity);
                    include = fromDay <= day.Value && until >= day.Value;
                }
                if (!include) continue;
                var pair = new[] { Str(record["a"]) ?? "", Str(record["b"]) ?? "" };
                Array.Sort(pair, StringComparer.Ordinal);
                activePairs.Add(pair[0] + "|" + pair[1]);
            }
        }
        Consider(state["wars"] as JsonArray, "toDay");
        Consider(state["truces"] as JsonArray, "untilDay");
        if (activePairs.Count > maxActiveFactionPairs)
            issues.Add($"faction pairs {activePairs.Count} > {JsJson.NumberToString(maxActiveFactionPairs)}");
        return issues;
    }
}
