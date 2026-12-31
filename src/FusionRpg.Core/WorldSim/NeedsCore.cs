using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed class NeedTierEffect
{
    public string Op { get; set; } = "";
    public string? Id { get; set; }
    public double? Minutes { get; set; }
    public string? ActionId { get; set; }
    public string? Label { get; set; }
    public string? ReasonKey { get; set; }
    public double? DecayPerHour { get; set; }
}

public sealed class NeedTier
{
    public double At { get; set; }
    public string? Id { get; set; }
    public double? RearmAt { get; set; }
    public IReadOnlyList<NeedTierEffect?> Effects { get; set; } = Array.Empty<NeedTierEffect?>();
}

public sealed class NeedTemperature
{
    public double? MinC { get; set; }
    public double? MaxC { get; set; }
    public double? ColdRatePerHour { get; set; }
    public double? HeatRatePerHour { get; set; }
    public bool? ShelterNeutral { get; set; }
}

public sealed record RestRestore(string Rest, double Add);
public sealed record ItemRestore(string? Item, string? ItemTag, double Add);

public class ExtendedNeed
{
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public double Start { get; set; }
    public double? Max { get; set; }
    public double? DecayPerHour { get; set; }
    public double? Warn { get; set; }
    public string? Reason { get; set; }
    public string? Response { get; set; }
    public IReadOnlyList<string>? Recover { get; set; }
    public bool? Paused { get; set; }
    public IReadOnlyList<NeedTier?>? Tiers { get; set; }
    public NeedTemperature? Temperature { get; set; }
    public IReadOnlyList<RestRestore?>? RestRestores { get; set; }
    public IReadOnlyList<ItemRestore?>? ItemRestores { get; set; }

    public ExtendedNeed Clone() => (ExtendedNeed)MemberwiseClone();
}

public sealed class NeedValue
{
    public string Id { get; set; } = "";
    public double Value { get; set; }
}

public sealed record SurvivalGateRate(string Id, double? DecayPerHour);

public sealed class SurvivalGate
{
    public IReadOnlyDictionary<string, IReadOnlyList<string>> When { get; set; } = new Dictionary<string, IReadOnlyList<string>>();
    public IReadOnlyList<string>? Off { get; set; }
    public IReadOnlyList<SurvivalGateRate?>? Rates { get; set; }
}

public sealed class SurvivalStructure
{
    public string Site { get; set; } = "";
    public string Id { get; set; } = "";
    public string Label { get; set; } = "";
    public string Owner { get; set; } = "";
    public double Stages { get; set; }
    public double Progress { get; set; }
    public double Durability { get; set; }
    public double Max { get; set; }
    public IReadOnlyList<string>? Weather { get; set; }
    public double? WearPerHour { get; set; }
    public bool? Shelter { get; set; }
    public string? Status { get; set; }
    public double? CollapseAtZero { get; set; }
    public double? RuinedAtMinute { get; set; }
    public double? RepairedAtMinute { get; set; }
    public double? LastWearDay { get; set; }
}

public sealed class FiredTierRecord
{
    public double Tier { get; set; }
    public string? TierId { get; set; }
    public double FiredAtMinute { get; set; }
    public double? RearmedAt { get; set; }
}

public sealed class NeedsState
{
    public IReadOnlyList<ExtendedNeed?>? NeedsList { get; set; }
    public bool? Paused { get; set; }
    public List<NeedValue>? Values { get; set; }
    public IReadOnlyList<SurvivalGate?>? Gates { get; set; }
    public Dictionary<string, List<string>>? Tags { get; set; }
    public IReadOnlyList<SurvivalStructure?>? Structures { get; set; }
    public Dictionary<string, FiredTierRecord?>? FiredTiers { get; set; }
    public double? SurvivalVersion { get; set; }

    public NeedsState Clone()
    {
        var copy = new NeedsState
        {
            NeedsList = NeedsList?.Select(n => n?.Clone()).ToList(),
            Paused = Paused,
            Values = Values?.Select(v => v is null ? null! : new NeedValue { Id = v.Id, Value = v.Value }).ToList(),
            Gates = Gates?.ToList(),
            Tags = Tags?.ToDictionary(p => p.Key, p => new List<string>(p.Value)),
            Structures = Structures?.ToList(),
            FiredTiers = FiredTiers?.ToDictionary(p => p.Key, p => p.Value is null ? null : new FiredTierRecord
            {
                Tier = p.Value.Tier, TierId = p.Value.TierId, FiredAtMinute = p.Value.FiredAtMinute, RearmedAt = p.Value.RearmedAt,
            }),
            SurvivalVersion = SurvivalVersion,
        };
        return copy;
    }
}

public sealed record WeatherSnapshot(string? Type, double? Temperature);

public class ActiveNeedsContext
{
    public WeatherSnapshot? Weather { get; set; }
    public double? BiomeOffsetC { get; set; }
    public bool? ShelterFlag { get; set; }
    public IReadOnlyList<string>? ShelterList { get; set; }
    public JsonObject? Meta { get; set; }
    public string? Site { get; set; }
    public IReadOnlyList<string>? InventoryItems { get; set; }
    public Dictionary<string, List<string>>? Tags { get; set; }
    public double? FromMinute { get; set; }
}

public sealed class ActiveNeed : ExtendedNeed
{
    public double MaxValue { get; set; }
    public IReadOnlyList<string> RecoverList { get; set; } = Array.Empty<string>();
    public double DecayRate { get; set; }
    public double WarnValue { get; set; }
    public double Value { get; set; }
    public double TemperatureExtraPerHour { get; set; }
    public double EffectiveRatePerHour { get; set; }
    public bool Sheltered { get; set; }
    public double? TemperatureC { get; set; }
    public double? GateDecayPerHour { get; set; }
}

public sealed record RestUse(string Id, string? RestId = null, double? Minutes = null, string? ActorId = null);

public sealed record ItemUseInput(string? ItemName = null, string? Item = null, string? ItemTag = null, string? ActorId = null, double? Count = null);

public sealed class AdvanceNeedsInput : ActiveNeedsContext
{
    public double FromMinute { get; set; }
    public double ToMinute { get; set; }
    public string? Cause { get; set; }
    public RestUse? Rest { get; set; }
    public ItemUseInput? ItemUse { get; set; }
    public JsonObject? SourceRef { get; set; }
    public int? Serial { get; set; }
}

public sealed class NeedsEvent
{
    public string EventId { get; set; } = "";
    public string Kind { get; set; } = "";
    public string Owner { get; set; } = "W2";
    public JsonObject SourceRef { get; set; } = new();
    public double AtMinute { get; set; }
    public string? ActorId { get; set; }
    public JsonObject Data { get; set; } = new();
}

public sealed record NeedsDepletion(string Id, string Label, double Minutes);

public sealed record AdvanceNeedsResult(
    NeedsDepletion? Depletion,
    NeedsState State,
    IReadOnlyList<NeedsEvent> Events,
    IReadOnlyList<object> Rolls);

public sealed record BlockedAction(
    string NeedId,
    string NeedLabel,
    int Tier,
    string TierId,
    string? ActionId,
    string? Label,
    string ReasonKey,
    double Value,
    IReadOnlyList<NeedTierEffect> Effects);

public sealed record ActiveNeedCondition(string NeedId, string ConditionId, int Tier, string? TierId);

public sealed class RulesetRestLike
{
    public string? Id { get; set; }
    public string? Label { get; set; }
    public double? Minutes { get; set; }
    public double? Every { get; set; }
}

public sealed record TurnRestEntry(string? RestId = null, string? Id = null, double? Minutes = null, string? ActorId = null, string? TurnKey = null);

public sealed record TurnRestSummary(double Minutes, IReadOnlyDictionary<string, double> ByRest, IReadOnlyDictionary<string, double> ByActor);

public sealed record ItemRestoreInput(string? ItemName = null, string? Item = null, string? ItemTag = null, double? Count = null);

public sealed class SurvivalNotesOptions : ActiveNeedsContext
{
    public string? FieldLine { get; set; }
    public double? MaxChars { get; set; }
    public double? FieldMaxChars { get; set; }
}

public sealed class ConfigureSurvivalPatch
{
    public IReadOnlyList<ExtendedNeed?>? Needs { get; set; }
    public bool? Paused { get; set; }
    public Dictionary<string, List<string>>? Tags { get; set; }
    public IReadOnlyList<SurvivalGate?>? Gates { get; set; }
    public Dictionary<string, FiredTierRecord?>? FiredTiers { get; set; }
}

public sealed record ConfigureSurvivalResult(bool Ok, NeedsState? State = null, string? Code = null);
public sealed record SetNeedValueResult(bool Ok, NeedsState? State = null, string? Code = null);

/// <summary>
/// W2 needs pure deterministic core from snapshot <c>shared/features/ext/needs.ts</c>
/// (W8 T8.3-2a, U3): data-driven needs/tiers/temperature/rest/item restore over the
/// gameSurvival shape; no hard-coded need names, no I/O, no RNG. Golden vectors from Node 25.
/// </summary>
public static class NeedsCore
{
    const double Eps = 1e-9;
    public const double MaxRestMinutes = 1440;
    public const int SurvivalNotesMax = 700;
    public const int FieldLineMax = 250;

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static double Round6(double value) => JsRound(value * 1_000_000) / 1_000_000;
    static double Clamp(double value, double lo, double hi) => Math.Max(lo, Math.Min(hi, value));
    static double NumberOr(double? value, double fallback) => value is double v && double.IsFinite(v) ? v : fallback;

    static bool Truthy(string? value) => !string.IsNullOrEmpty(value);

    static double Num(JsonNode? node, double fallback = 0)
    {
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d) && double.IsFinite(d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
        }
        return fallback;
    }

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    public static IReadOnlyList<string> StackItemNames(JsonNode? raw)
    {
        JsonArray? list = raw as JsonArray;
        if (list is null && raw is JsonObject obj && obj["stacks"] is JsonArray stacks) list = stacks;
        var names = new List<string>();
        if (list is null) return names;
        foreach (var item in list)
        {
            if (item is not JsonObject stack) continue;
            var name = stack["name"] is JsonValue nv && nv.TryGetValue<string>(out var s) ? s : "";
            if (name.Length == 0) continue;
            var holder = stack["holder"];
            if (holder is not null && !(holder is JsonValue hv && hv.TryGetValue<string>(out var hs) && hs.Length == 0)) continue;
            var quantity = stack["quantity"] is JsonValue qv && (qv.TryGetValue<double>(out var qd) || qv.TryGetValue<long>(out var ql) && (qd = ql) == ql)
                ? qd
                : Num(stack["count"], 0);
            if (double.IsFinite(quantity) && quantity > 0) names.Add(name);
        }
        return names;
    }

    static Dictionary<string, List<string>> TagsFor(NeedsState state, ActiveNeedsContext ctx)
    {
        var meta = ctx.Meta ?? new JsonObject();
        var metaWeather = meta["gameWeather"] as JsonObject;
        var weatherType = ctx.Weather?.Type is string wtype
            ? wtype
            : metaWeather?["type"] is JsonValue mw && mw.TryGetValue<string>(out var mws) ? mws : "";
        var site = ctx.Site ?? Places.FieldSite(meta) ?? "";
        IReadOnlyList<string>? inventory = ctx.InventoryItems
            ?? (ctx.Meta is not null ? StackItemNames(meta["gameInventory"]) : null);
        List<string> shelterIds;
        if (ctx.ShelterFlag == true) shelterIds = new List<string> { "true" };
        else if (ctx.ShelterList is not null) shelterIds = ctx.ShelterList.Select(x => x).ToList();
        else if (ctx.ShelterFlag == false) shelterIds = new List<string>();
        else
        {
            shelterIds = (state.Structures ?? Array.Empty<SurvivalStructure?>())
                .Where(b => b is not null && b.Site == site && b.Shelter == true && b.Progress == b.Stages
                    && NumberOr(b.Durability, 0) > 0 && b.Status != "ruined")
                .Select(b => b!.Id)
                .ToList();
        }
        var computed = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (state.Tags is not null)
            foreach (var pair in state.Tags) computed[pair.Key] = new List<string>(pair.Value);
        computed["weather"] = new List<string> { weatherType };
        computed["site"] = new List<string> { site };
        if (inventory is not null) computed["item"] = inventory.ToList();
        computed["shelter"] = shelterIds;
        if (ctx.Tags is not null)
            foreach (var pair in ctx.Tags) computed[pair.Key] = new List<string>(pair.Value);
        return computed;
    }

    static (bool Active, double? Rate) ActiveGateRates(NeedsState state, string needId, Dictionary<string, List<string>> tags)
    {
        var gates = (state.Gates ?? Array.Empty<SurvivalGate?>()).Where(gate =>
        {
            if (gate is null || gate.When is null) return false;
            return gate.When.All(pair =>
                tags.ContainsKey(pair.Key) && pair.Value is not null
                && pair.Value.Any(value => tags[pair.Key].Contains(value)));
        }).ToList();
        if (gates.Any(gate => gate!.Off is not null && gate.Off.Contains(needId))) return (false, null);
        double? rate = null;
        foreach (var gate in gates)
        foreach (var entry in gate!.Rates ?? Array.Empty<SurvivalGateRate?>())
            if (entry is not null && entry.Id == needId && entry.DecayPerHour is double d && double.IsFinite(d))
                rate = d;
        return (true, rate);
    }

    static (double Extra, double? TemperatureC) TemperatureEffect(ExtendedNeed need, ActiveNeedsContext ctx, bool sheltered)
    {
        var temperature = need.Temperature;
        var weatherTemp = ctx.Weather?.Temperature;
        if (temperature is null || weatherTemp is not double wt || !double.IsFinite(wt)) return (0, null);
        var minC = NumberOr(temperature.MinC, double.NegativeInfinity);
        var maxC = NumberOr(temperature.MaxC, double.PositiveInfinity);
        if (!(maxC >= minC)) return (0, null);
        var effectiveC = wt + NumberOr(ctx.BiomeOffsetC, 0);
        if (sheltered && temperature.ShelterNeutral != false) effectiveC = Clamp(effectiveC, minC, maxC);
        var extra = 0.0;
        if (effectiveC < minC) extra += Math.Max(0, NumberOr(temperature.ColdRatePerHour, 0));
        else if (effectiveC > maxC) extra += Math.Max(0, NumberOr(temperature.HeatRatePerHour, 0));
        return (extra, effectiveC);
    }

    static WeatherSnapshot? MetaWeather(JsonObject meta)
    {
        if (meta["gameWeather"] is not JsonObject metaWeather) return null;
        string? type = metaWeather["type"] is JsonValue tv && tv.TryGetValue<string>(out var ts) ? ts : null;
        double? temp = metaWeather["temperature"] is JsonValue pv && pv.TryGetValue<double>(out var pd) && double.IsFinite(pd) ? pd : null;
        return new WeatherSnapshot(type, temp);
    }

    public static IReadOnlyList<ActiveNeed> ActiveNeedsFor(NeedsState state, ActiveNeedsContext? rawCtx = null)
    {
        rawCtx ??= new ActiveNeedsContext();
        if (state.Paused == true || state.NeedsList is null || state.NeedsList.Count == 0)
            return Array.Empty<ActiveNeed>();
        var meta = rawCtx.Meta ?? new JsonObject();
        var weather = rawCtx.Weather ?? MetaWeather(meta);
        double biomeOffset;
        if (rawCtx.BiomeOffsetC is double b && double.IsFinite(b)) biomeOffset = b;
        else
        {
            var placeId = rawCtx.Site ?? Places.FieldSite(meta) ?? "";
            double offset = 0;
            if (meta["gameClimate"] is JsonObject climate && climate["places"] is JsonArray places)
            {
                foreach (var item in places)
                {
                    if (item is not JsonObject place) continue;
                    if (place["placeId"] is JsonValue pid && pid.TryGetValue<string>(out var ps) && ps == placeId)
                    {
                        offset = place["climateOffsetC"] is JsonValue cv && cv.TryGetValue<double>(out var cd) && double.IsFinite(cd) ? cd : 0;
                        break;
                    }
                }
            }
            biomeOffset = offset;
        }
        var ctx = new ActiveNeedsContext
        {
            Weather = weather,
            BiomeOffsetC = biomeOffset,
            ShelterFlag = rawCtx.ShelterFlag,
            ShelterList = rawCtx.ShelterList,
            Meta = rawCtx.Meta,
            Site = rawCtx.Site,
            InventoryItems = rawCtx.InventoryItems,
            Tags = rawCtx.Tags,
            FromMinute = rawCtx.FromMinute,
        };
        var tags = TagsFor(state, ctx);
        var values = state.Values ?? new List<NeedValue>();
        var output = new List<ActiveNeed>();
        foreach (var need in state.NeedsList)
        {
            if (need is null || string.IsNullOrEmpty(need.Id)) continue;
            if (need.Paused == true) continue;
            var gate = ActiveGateRates(state, need.Id, tags);
            if (!gate.Active) continue;
            var max = Math.Max(0, NumberOr(need.Max, 100));
            var rawValue = values.FirstOrDefault(entry => entry is not null && entry.Id == need.Id)?.Value;
            var value = Clamp(NumberOr(rawValue, NumberOr(need.Start, 0)), 0, max);
            var shielded = tags.TryGetValue("shelter", out var shelterTags) && shelterTags.Count > 0;
            var (extra, temperatureC) = TemperatureEffect(need, ctx, shielded);
            var baseRate = Math.Max(0, gate.Rate ?? NumberOr(need.DecayPerHour, 0));
            output.Add(new ActiveNeed
            {
                Id = need.Id,
                Label = need.Label,
                Start = need.Start,
                MaxValue = max,
                DecayPerHour = baseRate,
                WarnValue = NumberOr(need.Warn, 0),
                Value = value,
                Reason = need.Reason,
                Response = need.Response,
                RecoverList = need.Recover ?? Array.Empty<string>(),
                Paused = need.Paused,
                Tiers = need.Tiers,
                Temperature = need.Temperature,
                RestRestores = need.RestRestores,
                ItemRestores = need.ItemRestores,
                Max = max,
                DecayRate = baseRate,
                Warn = NumberOr(need.Warn, 0),
                TemperatureExtraPerHour = extra,
                EffectiveRatePerHour = baseRate + extra,
                Sheltered = shielded,
                TemperatureC = temperatureC,
                GateDecayPerHour = gate.Rate,
            });
        }
        return output;
    }

    static double RearmAtFor(NeedTier tier) => NumberOr(tier.RearmAt, NumberOr(tier.At, 0) + 5);

    static (NeedTier Tier, int Index)? TierFromRecord(ExtendedNeed need, FiredTierRecord? record)
    {
        if (record is null) return null;
        var tiers = need.Tiers ?? Array.Empty<NeedTier?>();
        var index = double.IsFinite(record.Tier) && Math.Floor(record.Tier) == record.Tier ? (int)record.Tier : -1;
        if ((index < 0 || index >= tiers.Count) && !string.IsNullOrEmpty(record.TierId))
            index = tiers.ToList().FindIndex(tier => tier is not null && tier.Id == record.TierId);
        if (index < 0 || index >= tiers.Count) return null;
        var tier = tiers[index];
        return tier is null ? null : (tier, index);
    }

    static JsonArray EffectsToJson(IReadOnlyList<NeedTierEffect?>? effects)
    {
        var array = new JsonArray();
        foreach (var effect in effects ?? Array.Empty<NeedTierEffect?>())
        {
            if (effect is null) { array.Add(null); continue; }
            var obj = new JsonObject { ["op"] = effect.Op };
            if (effect.Id is not null) obj["id"] = effect.Id;
            if (effect.Minutes is not null) obj["minutes"] = effect.Minutes.Value;
            if (effect.ActionId is not null) obj["actionId"] = effect.ActionId;
            if (effect.Label is not null) obj["label"] = effect.Label;
            if (effect.ReasonKey is not null) obj["reasonKey"] = effect.ReasonKey;
            if (effect.DecayPerHour is not null) obj["decayPerHour"] = effect.DecayPerHour.Value;
            array.Add(obj);
        }
        return array;
    }

    static string EffectDescription(NeedTierEffect effect)
    {
        if (effect.Op == "block_action")
        {
            var what = Truthy(effect.Label) ? effect.Label : Truthy(effect.ActionId) ? effect.ActionId : "action";
            return $"block {what}{(Truthy(effect.ReasonKey) ? $" ({effect.ReasonKey})" : "")}";
        }
        if (effect.Op == "condition")
        {
            return $"condition {effect.Id}{(effect.Minutes is double m && m != 0 ? $" {JsNum(m)}m" : "")}";
        }
        return $"decay {(effect.DecayPerHour is double d ? JsNum(d) : "NaN")}/h";
    }

    static JsonObject CloneJson(JsonObject obj) => JsonNode.Parse(obj.ToJsonString())!.AsObject();

    static NeedsEvent TierEvent(ExtendedNeed need, NeedTier tier, int index, double value, string source, double atMinute, JsonObject sourceRef)
    {
        var data = new JsonObject
        {
            ["needId"] = need.Id,
            ["tier"] = (double)index,
        };
        if (Truthy(tier.Id)) data["tierId"] = tier.Id;
        data["value"] = Round6(value);
        data["effects"] = EffectsToJson(tier.Effects);
        data["source"] = source;
        return new NeedsEvent
        {
            EventId = "",
            Kind = "need.tier_crossed",
            SourceRef = CloneJson(sourceRef),
            AtMinute = atMinute,
            Data = data,
        };
    }

    static NeedsEvent RestoredEvent(string needId, double add, string source, double atMinute, string? actorId,
        JsonObject sourceRef, params (string Key, string Value)[] extra)
    {
        var data = new JsonObject { ["needId"] = needId, ["add"] = Round6(add), ["source"] = source };
        foreach (var pair in extra) data[pair.Key] = pair.Value;
        var ev = new NeedsEvent
        {
            EventId = "",
            Kind = "need.restored",
            SourceRef = CloneJson(sourceRef),
            AtMinute = atMinute,
            ActorId = Truthy(actorId) ? actorId : null,
            Data = data,
        };
        return ev;
    }

    static string? StrOf(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static double NumOfNode(JsonNode? node) => Num(node, 0);

    static IReadOnlyList<NeedsEvent> SortNeedsEvents(List<NeedsEvent> events)
    {
        static int KindRank(string kind) => kind == "need.tier_crossed" ? 0 : kind == "need.restored" ? 1 : 2;
        var sorted = events
            .OrderBy(e => e.AtMinute)
            .ThenBy(e => KindRank(e.Kind))
            .ThenBy(e => StrOf(e.Data["needId"]) ?? "", StringComparer.InvariantCulture)
            .ThenBy(e => NumOfNode(e.Data["tier"]))
            .ThenBy(e => StrOf(e.Data["source"]) ?? "", StringComparer.InvariantCulture)
            .ToList();
        for (var index = 0; index < sorted.Count; index++)
        {
            var ev = sorted[index];
            if (!string.IsNullOrEmpty(ev.EventId)) continue;
            var tierNode = ev.Data["tier"];
            string tail = tierNode is not null
                ? (tierNode is JsonValue tv && tv.TryGetValue<double>(out var td) ? JsNum(td) : StrOf(tierNode) ?? JsNum(Num(tierNode)))
                : StrOf(ev.Data["source"]) ?? index.ToString(CultureInfo.InvariantCulture);
            ev.EventId = $"ev:W2:{JsNum(JsRound(ev.AtMinute))}:{ev.Kind}:{StrOf(ev.Data["needId"]) ?? ""}:{tail}";
        }
        return sorted;
    }

    public static IReadOnlyList<BlockedAction> BlockedActions(NeedsState state, ActiveNeedsContext? ctx = null)
    {
        var active = ActiveNeedsFor(state, ctx);
        var output = new List<BlockedAction>();
        foreach (var need in active)
        {
            FiredTierRecord? record = null;
            state.FiredTiers?.TryGetValue(need.Id, out record);
            var found = TierFromRecord(need, record);
            if (found is null) continue;
            if (need.Value >= RearmAtFor(found.Value.Tier) - Eps) continue;
            var effects = (found.Value.Tier.Effects ?? Array.Empty<NeedTierEffect?>())
                .Where(effect => effect is not null && effect.Op == "block_action")
                .Select(effect => effect!)
                .ToList();
            if (effects.Count == 0) continue;
            var tierId = Truthy(found.Value.Tier.Id) ? found.Value.Tier.Id! : found.Value.Index.ToString(CultureInfo.InvariantCulture);
            foreach (var effect in effects)
            {
                output.Add(new BlockedAction(
                    need.Id,
                    need.Label,
                    found.Value.Index,
                    tierId,
                    Truthy(effect.ActionId) ? effect.ActionId : null,
                    Truthy(effect.Label) ? effect.Label : null,
                    effect.ReasonKey ?? "",
                    need.Value,
                    effects));
            }
        }
        return output;
    }

    public static BlockedAction? IsActionBlocked(NeedsState state, string? actionId, ActiveNeedsContext? ctx = null)
    {
        var wanted = (actionId ?? "").Trim();
        if (wanted.Length == 0) return null;
        var lower = wanted.ToLowerInvariant();
        return BlockedActions(state, ctx).FirstOrDefault(blocked =>
            (Truthy(blocked.ActionId) && blocked.ActionId == wanted)
            || (Truthy(blocked.Label) && blocked.Label == wanted)
            || (Truthy(blocked.Label) && blocked.Label!.Trim().ToLowerInvariant() == lower));
    }

    public static IReadOnlyList<ActiveNeedCondition> ActiveNeedConditions(NeedsState state)
    {
        if (state.Paused == true || state.NeedsList is null || state.NeedsList.Count == 0)
            return Array.Empty<ActiveNeedCondition>();
        var output = new List<ActiveNeedCondition>();
        foreach (var need in state.NeedsList)
        {
            if (need is null || string.IsNullOrEmpty(need.Id) || need.Paused == true) continue;
            FiredTierRecord? record = null;
            state.FiredTiers?.TryGetValue(need.Id, out record);
            var found = TierFromRecord(need, record);
            if (found is null) continue;
            var max = Math.Max(0, NumberOr(need.Max, 100));
            var rawValue = state.Values?.FirstOrDefault(entry => entry is not null && entry.Id == need.Id)?.Value;
            var value = Clamp(NumberOr(rawValue, NumberOr(need.Start, 0)), 0, max);
            if (value >= RearmAtFor(found.Value.Tier) - Eps) continue;
            var tierId = found.Value.Tier.Id;
            foreach (var effect in found.Value.Tier.Effects ?? Array.Empty<NeedTierEffect?>())
            {
                if (effect is null || effect.Op != "condition") continue;
                var conditionId = (effect.Id ?? "").Trim();
                if (conditionId.Length == 0) continue;
                output.Add(new ActiveNeedCondition(need.Id, conditionId, found.Value.Index, Truthy(tierId) ? tierId : null));
            }
        }
        return output
            .OrderBy(c => c.NeedId, StringComparer.InvariantCulture)
            .ThenBy(c => c.ConditionId, StringComparer.InvariantCulture)
            .ThenBy(c => c.Tier)
            .ToList();
    }

    public static double NormalizeRestMinutes(double? value)
    {
        if (value is not double v || !double.IsFinite(v)) return 0;
        var minutes = Math.Floor(v);
        if (minutes <= 0) return 0;
        return Math.Min(MaxRestMinutes, minutes);
    }

    public static double NormalizeRestMinutes(JsonNode? value) =>
        value is JsonValue v && v.TryGetValue<double>(out var d) ? NormalizeRestMinutes(d) : 0;

    public static double RestMinutesForId(IReadOnlyList<RulesetRestLike?>? rests, string? restId)
    {
        if (rests is null || string.IsNullOrEmpty(restId)) return 0;
        var rest = rests.FirstOrDefault(entry => entry is not null && entry.Id == restId);
        return NormalizeRestMinutes(rest?.Minutes);
    }

    public static TurnRestSummary CombineTurnRestMinutes(IReadOnlyList<TurnRestEntry?>? entries)
    {
        var byRest = new Dictionary<string, double>(StringComparer.Ordinal);
        var byActor = new Dictionary<string, double>(StringComparer.Ordinal);
        double minutes = 0;
        foreach (var entry in entries ?? Array.Empty<TurnRestEntry?>())
        {
            if (entry is null) continue;
            var restId = entry.RestId ?? entry.Id ?? "";
            var minutesValue = NormalizeRestMinutes(entry.Minutes);
            var key = $"{entry.TurnKey ?? ""}:{restId}";
            var restMax = Math.Max(byRest.TryGetValue(key, out var existing) ? existing : 0, minutesValue);
            byRest[key] = restMax;
            minutes = Math.Max(minutes, restMax);
            if (Truthy(entry.ActorId))
                byActor[entry.ActorId!] = Math.Max(byActor.TryGetValue(entry.ActorId!, out var actorExisting) ? actorExisting : 0, minutesValue);
        }
        return new TurnRestSummary(minutes, byRest, byActor);
    }

    public static double ItemRestoreAmount(ExtendedNeed need, ItemRestoreInput? item)
    {
        if (item is null || NumberOr(item.Count, 1) <= 0) return 0;
        var name = item.ItemName ?? item.Item ?? "";
        var tag = item.ItemTag;
        if (name.Length == 0 && string.IsNullOrEmpty(tag)) return 0;
        var add = 0.0;
        foreach (var entry in need.ItemRestores ?? Array.Empty<ItemRestore?>())
        {
            if (entry is null || !(double.IsFinite(entry.Add) && entry.Add > 0)) continue;
            var matchName = Truthy(entry.Item) && (entry.Item == name || (item.Item is not null && entry.Item == item.Item));
            var matchTag = Truthy(entry.ItemTag) && Truthy(tag) && entry.ItemTag == tag;
            if (matchName || matchTag) add += entry.Add;
        }
        return add;
    }

    static string ClipText(string text, double maxChars)
    {
        var cap = double.IsFinite(maxChars) ? Math.Max(0, Math.Truncate(maxChars)) : 0;
        if (text.Length <= cap) return text;
        if (cap <= 1) return text[..(int)cap];
        return text[..(int)(cap - 1)].TrimEnd() + "…";
    }

    static IReadOnlyList<string> CapNoteLines(IReadOnlyList<string> lines, double maxChars)
    {
        var output = new List<string>();
        double used = 0;
        foreach (var line in lines)
        {
            if (string.IsNullOrEmpty(line)) continue;
            var separator = output.Count > 0 ? 1 : 0;
            var remaining = maxChars - used - separator;
            if (remaining <= 0) break;
            var text = line.Length > remaining ? ClipText(line, remaining) : line;
            if (string.IsNullOrEmpty(text)) break;
            output.Add(text);
            used += separator + text.Length;
        }
        return output;
    }

    static List<string> StructureSummary(NeedsState state, string site)
    {
        return (state.Structures ?? Array.Empty<SurvivalStructure?>())
            .Where(b => b is not null && b.Site == site && b.Status != "ruined")
            .Select(b =>
                b!.Label + " · " + b.Owner + " · " + JsNum(b.Progress) + "/" + JsNum(b.Stages)
                + " · durability " + JsNum(Math.Floor(NumberOr(b.Durability, 0))) + "/" + JsNum(NumberOr(b.Max, 0))
                + (Truthy(b.Status) ? $" · {b.Status}" : ""))
            .ToList();
    }

    public static IReadOnlyList<string> FormatSurvivalNotes(NeedsState state, SurvivalNotesOptions? options = null)
    {
        options ??= new SurvivalNotesOptions();
        var maxChars = Math.Max(1, Math.Truncate(NumberOr(options.MaxChars, SurvivalNotesMax)));
        var fieldMax = Math.Max(0, Math.Truncate(NumberOr(options.FieldMaxChars, Math.Min(FieldLineMax, maxChars))));
        var site = options.Site ?? Places.FieldSite(options.Meta ?? new JsonObject()) ?? "";
        var active = ActiveNeedsFor(state, options);
        var warnings = new List<string>();
        foreach (var need in active)
        {
            FiredTierRecord? record = null;
            state.FiredTiers?.TryGetValue(need.Id, out record);
            var found = TierFromRecord(need, record);
            var tierActive = found is not null && need.Value < RearmAtFor(found.Value.Tier) - Eps;
            if (need.Value > need.WarnValue && !tierActive) continue;
            var parts = new List<string?>
            {
                need.Label,
                JsNum(Math.Floor(need.Value)),
                need.Reason,
                need.Response,
            };
            if (need.RecoverList is not null) parts.AddRange(need.RecoverList.Select(value => (string?)value));
            var line = string.Join(" · ", parts.Where(value => value is not null).Select(value => value!));
            if (found is not null && tierActive)
            {
                var effectText = string.Join(", ", (found.Value.Tier.Effects ?? Array.Empty<NeedTierEffect?>())
                    .Where(effect => effect is not null).Select(effect => EffectDescription(effect!)));
                if (effectText.Length > 0) line += $" · effect: {effectText}";
            }
            warnings.Add(line);
        }
        var structures = StructureSummary(state, site);
        var lines = new List<string>();
        if (structures.Count > 0)
            lines.Add("At this location: " + JsJson.Stringify(new JsonArray(structures.Select(item => JsonValue.Create(item)).ToArray())));
        if (warnings.Count > 0)
            lines.Add("Current pressures and known remedies, not decisions: " + JsJson.Stringify(new JsonArray(warnings.Select(item => JsonValue.Create(item)).ToArray())));
        if (options.FieldLine is string fieldLine && fieldLine.Trim().Length > 0)
            lines.Add(ClipText(fieldLine.Trim(), Math.Min(fieldMax, maxChars)));
        return CapNoteLines(lines, maxChars);
    }

    public static ConfigureSurvivalResult ConfigureSurvivalState(NeedsState stateInput, ConfigureSurvivalPatch? patch)
    {
        if (patch is null) return new ConfigureSurvivalResult(false, Code: "invalid_patch");
        var next = stateInput.Clone();
        if (patch.Needs is not null)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var need in patch.Needs)
            {
                if (need is null || string.IsNullOrEmpty(need.Id))
                    return new ConfigureSurvivalResult(false, Code: "invalid_need");
                if (!ids.Add(need.Id)) return new ConfigureSurvivalResult(false, Code: "duplicate_need");
                var max = NumberOr(need.Max, 100);
                if (max <= 0 || NumberOr(need.Start, 0) > max || NumberOr(need.Warn, 0) > max)
                    return new ConfigureSurvivalResult(false, Code: "invalid_need");
                var tiers = need.Tiers;
                if (tiers is not null)
                {
                    foreach (var tier in tiers)
                    {
                        if (tier is null || !double.IsFinite(tier.At) || tier.Effects is null)
                            return new ConfigureSurvivalResult(false, Code: "invalid_need");
                    }
                }
            }
            next.NeedsList = patch.Needs.Select(n => n?.Clone()).ToList();
        }
        if (patch.Paused is not null) next.Paused = patch.Paused == true;
        if (patch.Tags is not null) next.Tags = patch.Tags.ToDictionary(p => p.Key, p => new List<string>(p.Value));
        if (patch.Gates is not null) next.Gates = patch.Gates.ToList();
        if (patch.FiredTiers is not null)
            next.FiredTiers = patch.FiredTiers.ToDictionary(p => p.Key, p => p.Value is null ? null : new FiredTierRecord
            {
                Tier = p.Value.Tier, TierId = p.Value.TierId, FiredAtMinute = p.Value.FiredAtMinute, RearmedAt = p.Value.RearmedAt,
            });
        return new ConfigureSurvivalResult(true, next);
    }

    public static SetNeedValueResult SetNeedValue(NeedsState stateInput, string needId, double valueInput)
    {
        if (!double.IsFinite(valueInput)) return new SetNeedValueResult(false, Code: "invalid_value");
        var next = stateInput.Clone();
        var need = (next.NeedsList ?? Array.Empty<ExtendedNeed?>()).FirstOrDefault(entry => entry is not null && entry.Id == needId);
        if (need is null) return new SetNeedValueResult(false, Code: "unknown_need");
        var max = Math.Max(0, NumberOr(need.Max, 100));
        var value = Round6(Clamp(valueInput, 0, max));
        next.Values ??= new List<NeedValue>();
        var saved = next.Values.FirstOrDefault(entry => entry is not null && entry.Id == needId);
        if (saved is not null) saved.Value = value;
        else next.Values.Add(new NeedValue { Id = needId, Value = value });
        if (next.FiredTiers is not null && next.FiredTiers.TryGetValue(needId, out var record) && record is not null)
        {
            var found = TierFromRecord(need, record);
            if (found is not null && value >= RearmAtFor(found.Value.Tier) - Eps) next.FiredTiers.Remove(needId);
        }
        return new SetNeedValueResult(true, next);
    }

    public static AdvanceNeedsResult AdvanceNeeds(NeedsState stateInput, AdvanceNeedsInput input)
    {
        var original = stateInput;
        var next = original.Clone();
        var from = NumberOr(input.FromMinute, 0) is var f && double.IsFinite(f) ? f : 0; // FromMinute is non-nullable double
        var to = Math.Max(from, NumberOr(input.ToMinute, from));
        var duration = Math.Max(0, to - from);
        var active = ActiveNeedsFor(original, input);
        NeedsDepletion? depletion = null;
        var sourceRef = input.SourceRef is not null ? CloneJson(input.SourceRef)
            : new JsonObject { ["owner"] = "W2", ["revision"] = 1 };
        var events = new List<NeedsEvent>();
        var firedMap = original.FiredTiers is null
            ? new Dictionary<string, FiredTierRecord?>(StringComparer.Ordinal)
            : original.FiredTiers.ToDictionary(p => p.Key, p => p.Value is null ? null : new FiredTierRecord
            {
                Tier = p.Value.Tier, TierId = p.Value.TierId, FiredAtMinute = p.Value.FiredAtMinute, RearmedAt = p.Value.RearmedAt,
            });
        var firedTouched = false;
        var hadFiredMap = original.FiredTiers is not null;
        next.Values ??= new List<NeedValue>();
        var values = next.Values;

        foreach (var need in active)
        {
            var max = need.MaxValue;
            var valueNow = Clamp(NumberOr(need.Value, NumberOr(need.Start, 0)), 0, max);
            var tiers = need.Tiers ?? Array.Empty<NeedTier?>();

            firedMap.TryGetValue(need.Id, out var startRecord);
            if (startRecord is not null)
            {
                var found = TierFromRecord(need, startRecord);
                if (found is not null && valueNow >= RearmAtFor(found.Value.Tier) - Eps)
                {
                    firedMap.Remove(need.Id);
                    firedTouched = true;
                }
            }

            firedMap.TryGetValue(need.Id, out var firedRecord);
            var firedIndex = TierFromRecord(need, firedRecord)?.Index;
            var passed = new HashSet<int>();
            if (firedIndex is int fi)
            {
                var refTier = tiers[fi];
                if (refTier is not null)
                {
                    for (var idx = 0; idx < tiers.Count; idx++)
                    {
                        var tier = tiers[idx];
                        if (tier is null) continue;
                        if (tier.At > refTier.At + Eps
                            || (Math.Abs(tier.At - refTier.At) <= Eps && idx <= fi)
                            || (Truthy(firedRecord?.TierId) && tier.Id == firedRecord!.TierId))
                            passed.Add(idx);
                    }
                }
            }

            double elapsed = 0;
            var baseTempExtra = Math.Max(0, NumberOr(need.TemperatureExtraPerHour, 0));
            var sourceHint = baseTempExtra > 0 ? "weather" : "decay";

            double CurrentRate()
            {
                var rate = Math.Max(0, NumberOr(need.DecayRate, 0));
                if (firedIndex is int currentIndex)
                {
                    var tier = tiers[currentIndex];
                    if (tier is not null)
                    {
                        foreach (var effect in tier.Effects ?? Array.Empty<NeedTierEffect?>())
                            if (effect is not null && effect.Op == "set_rate" && effect.DecayPerHour is double dr && double.IsFinite(dr))
                                rate = Math.Max(0, dr);
                    }
                }
                return rate + baseTempExtra;
            }

            void FireEligible(double atElapsed)
            {
                var guard = 0;
                while (guard < 128)
                {
                    guard += 1;
                    var candidates = tiers
                        .Select((tier, index) => (Tier: tier, Index: index))
                        .Where(x => x.Tier is not null && !passed.Contains(x.Index) && valueNow <= x.Tier.At + Eps)
                        .OrderByDescending(x => x.Tier!.At)
                        .ThenBy(x => x.Index)
                        .ThenBy(x => x.Tier!.Id ?? "", StringComparer.InvariantCulture)
                        .ToList();
                    if (candidates.Count == 0) break;
                    var (tier, index) = candidates[0];
                    passed.Add(index);
                    firedIndex = index;
                    var at = JsRound(from + atElapsed);
                    firedRecord = new FiredTierRecord
                    {
                        Tier = index,
                        TierId = Truthy(tier!.Id) ? tier!.Id : null,
                        FiredAtMinute = at,
                    };
                    firedMap[need.Id] = firedRecord;
                    firedTouched = true;
                    events.Add(TierEvent(need, tier!, index, valueNow, sourceHint, at, sourceRef));
                }
            }

            FireEligible(0);
            while (elapsed < duration - Eps)
            {
                var rate = CurrentRate();
                if (rate <= 0)
                {
                    elapsed = duration;
                    break;
                }
                (NeedTier? Tier, int Index)? nextTier = null;
                for (var index = 0; index < tiers.Count; index++)
                {
                    var tier = tiers[index];
                    if (tier is null || passed.Contains(index)) continue;
                    if (tier.At >= valueNow - Eps) continue;
                    if (nextTier is null
                        || tier.At > nextTier.Value.Tier!.At
                        || (Math.Abs(tier.At - nextTier.Value.Tier!.At) <= Eps && index < nextTier.Value.Index))
                        nextTier = (tier, index);
                }
                var remaining = duration - elapsed;
                if (nextTier is null || nextTier.Value.Tier!.At <= 0)
                {
                    var minutes = elapsed + (valueNow / rate) * 60;
                    if (minutes <= duration && (depletion is null || minutes < depletion.Minutes))
                        depletion = new NeedsDepletion(need.Id, Truthy(need.Label) ? need.Label : need.Id, minutes);
                }
                if (nextTier is null)
                {
                    valueNow = Math.Max(0, valueNow - (rate * remaining) / 60);
                    elapsed = duration;
                    break;
                }
                var minutesToThreshold = ((valueNow - nextTier.Value.Tier!.At) / rate) * 60;
                if (!double.IsFinite(minutesToThreshold) || minutesToThreshold > remaining + Eps)
                {
                    valueNow = Math.Max(0, valueNow - (rate * remaining) / 60);
                    elapsed = duration;
                    break;
                }
                elapsed = Math.Min(duration, elapsed + Math.Max(0, minutesToThreshold));
                valueNow = nextTier.Value.Tier!.At;
                FireEligible(elapsed);
                if (elapsed >= duration - Eps)
                {
                    elapsed = duration;
                    break;
                }
            }
            valueNow = Round6(Clamp(valueNow, 0, max));

            if (input.Rest is not null && NumberOr(input.Rest.Minutes, 0) > 0)
            {
                var restKey = input.Rest.RestId ?? input.Rest.Id;
                var add = (need.RestRestores ?? Array.Empty<RestRestore?>())
                    .Where(entry => entry is not null && entry.Rest == restKey && double.IsFinite(entry.Add) && entry.Add > 0)
                    .Sum(entry => entry!.Add);
                if (add > 0)
                {
                    var before = valueNow;
                    valueNow = Round6(Clamp(valueNow + add, 0, max));
                    var delta = Round6(valueNow - before);
                    if (delta > 0)
                    {
                        events.Add(Truthy(restKey)
                            ? RestoredEvent(need.Id, delta, "rest", to, input.Rest.ActorId, sourceRef, ("restId", restKey!))
                            : RestoredEvent(need.Id, delta, "rest", to, input.Rest.ActorId, sourceRef));
                    }
                }
            }

            if (input.ItemUse is not null && NumberOr(input.ItemUse.Count, 1) > 0)
            {
                var item = input.ItemUse;
                var name = item.ItemName ?? item.Item ?? "";
                var tag = item.ItemTag;
                var add = ItemRestoreAmount(need, new ItemRestoreInput(item.ItemName, item.Item, item.ItemTag, item.Count));
                if (add > 0)
                {
                    var before = valueNow;
                    valueNow = Round6(Clamp(valueNow + add, 0, max));
                    var delta = Round6(valueNow - before);
                    if (delta > 0)
                    {
                        var extras = new List<(string Key, string Value)>();
                        if (Truthy(name)) extras.Add(("item", name));
                        if (Truthy(tag)) extras.Add(("itemTag", tag!));
                        events.Add(RestoredEvent(need.Id, delta, "item", to, item.ActorId, sourceRef, extras.ToArray()));
                    }
                }
            }

            firedMap.TryGetValue(need.Id, out var endRecord);
            if (endRecord is not null)
            {
                var found = TierFromRecord(need, endRecord);
                if (found is not null && valueNow >= RearmAtFor(found.Value.Tier) - Eps)
                {
                    firedMap.Remove(need.Id);
                    firedTouched = true;
                }
            }

            var saved = values.FirstOrDefault(entry => entry is not null && entry.Id == need.Id);
            if (saved is not null) saved.Value = valueNow;
            else values.Add(new NeedValue { Id = need.Id, Value = valueNow });
        }

        if (firedTouched || hadFiredMap) next.FiredTiers = firedMap;
        return new AdvanceNeedsResult(depletion, next, SortNeedsEvents(events), Array.Empty<object>());
    }
}
