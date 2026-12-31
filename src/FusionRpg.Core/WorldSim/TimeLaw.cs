using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record AbsenceTask(string Id, string Text, string? AssigneeId = null, double? DueDay = null);

public sealed record AbsenceProvisions(double Coin, IReadOnlyList<string> Items);

public sealed record AbsenceOffer(
    double Days,
    AbsenceProvisions Provisions,
    string? Keeper,
    IReadOnlyList<AbsenceTask> Tasks,
    bool Affordable,
    double MaxAffordableDays,
    string? Reason);

public sealed record ItemPerDayRate(string Name, double Count);

public sealed record AbsenceQuoteInput(
    double Days,
    double? Coin = null,
    JsonNode? Items = null,
    string? Keeper = null,
    IReadOnlyList<AbsenceTask>? Tasks = null,
    double? MaxDays = null,
    double? CoinPerDay = null,
    IReadOnlyList<ItemPerDayRate>? ItemPerDay = null);

public sealed record JumpContext(
    NeedsState? Needs = null,
    JsonObject? Meta = null,
    bool HolderAlive = true,
    bool HolderFresh = false,
    double? WorldGapCap = null);

public sealed class TickCost
{
    public double StepsBudget { get; init; }
    public double MaxAdvanceDays { get; init; }
    public Func<IReadOnlyList<string>, double> TicksPerDay { get; init; } = _ => 0;
    public Func<IReadOnlyList<string>, IReadOnlyList<double>> TickOffsets { get; init; } = _ => Array.Empty<double>();
    public Func<double, IReadOnlyList<string>, double> TicksIn { get; init; } = (_, _) => 0;
}

public sealed record AdvanceWindowResult(
    string Kind,
    double Days,
    string Cap,
    double FromMinute,
    double Ticks);

/// <summary>
/// Time law from snapshot <c>shared/features/ext/time-law.ts</c> (W8 T8.3-2b, U3): one
/// source for the narrative jump cap and the advance window; pure over NeedsCore survival
/// gates and Places. Golden vectors from Node 25.
/// </summary>
public static class TimeLaw
{
    public const double MaxNarrativeJumpDays = 7;
    public const double MaxCatchupMinutes = 365 * 1440;
    public const double MaxCatchupDays = 365;
    public const double DefaultWorldGapCapDays = 3650;
    const double MaxSafeInteger = 9007199254740991;

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static double JsFloor(double value) => Math.Floor(value);

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    public static NeedsDepletion? SurvivalLimit(NeedsState? needs, JsonObject? meta = null)
    {
        if (needs is null) return null;
        if (needs.Paused == true || needs.NeedsList is null || needs.NeedsList.Count == 0) return null;
        var meters = needs.NeedsList
            .Where(need => need is not null && !string.IsNullOrEmpty(need.Id))
            .Select(need =>
            {
                var copy = need!.Clone();
                copy.Max = need.Max ?? MaxSafeInteger;
                return (ExtendedNeed?)copy;
            })
            .ToList();
        var input = new AdvanceNeedsInput
        {
            FromMinute = 0,
            ToMinute = DefaultWorldGapCapDays * 1440,
            Meta = meta ?? new JsonObject(),
            Site = Places.HerePlaceId(meta),
        };
        input.Tags = needs.Tags;
        var state = new NeedsState
        {
            NeedsList = meters,
            Values = needs.Values?.Select(v => new NeedValue { Id = v.Id, Value = v.Value }).ToList(),
            Gates = needs.Gates,
            Structures = needs.Structures,
            FiredTiers = needs.FiredTiers?.ToDictionary(p => p.Key, p => p.Value is null ? null : new FiredTierRecord
            {
                Tier = p.Value.Tier, TierId = p.Value.TierId, FiredAtMinute = p.Value.FiredAtMinute, RearmedAt = p.Value.RearmedAt,
            }),
        };
        return NeedsCore.AdvanceNeeds(state, input).Depletion;
    }

    /// <summary>Whole days a living body can still pay for; a need at zero means 0.</summary>
    public static double SurvivableDays(NeedsState? needs, JsonObject? meta = null)
    {
        var limit = SurvivalLimit(needs, meta);
        return limit is not null ? Math.Floor(limit.Minutes / 1440) : DefaultWorldGapCapDays;
    }

    /// <summary>Single cap source: holderFresh wins over survivableDays; world gap cap floor finite ≥0.</summary>
    public static double MaxJumpDays(JumpContext ctx)
    {
        var gap = ctx.WorldGapCap is double cap && double.IsFinite(cap) && cap >= 0
            ? Math.Floor(cap)
            : DefaultWorldGapCapDays;
        if (!ctx.HolderAlive || ctx.HolderFresh) return gap;
        return Math.Min(SurvivableDays(ctx.Needs, ctx.Meta), MaxNarrativeJumpDays);
    }

    public static double AcceptedDays(JumpContext ctx, double proposed)
    {
        var value = double.IsFinite(proposed) ? Math.Max(0, JsRound(proposed)) : 0;
        return Math.Max(0, Math.Min(value, MaxJumpDays(ctx)));
    }

    public static double JumpMinutes(AdvanceWindowResult window, double accepted)
    {
        var days = double.IsFinite(accepted) ? Math.Max(0, JsRound(accepted)) : 0;
        return Math.Max(0, Math.Min(days, window.Days) * 1440);
    }

    public static AdvanceWindowResult AdvanceWindow(JumpContext ctx, double fromMinute, TickCost cost, IReadOnlyList<string>? ids = null)
    {
        ids ??= Array.Empty<string>();
        var capDays = MaxJumpDays(ctx);
        var folded = !ctx.HolderAlive || ctx.HolderFresh;
        var advanceLimit = Math.Max(1, Math.Min(cost.MaxAdvanceDays != 0 ? cost.MaxAdvanceDays : MaxCatchupDays, MaxCatchupDays));
        var bounded = Math.Min(capDays, advanceLimit);
        var cap = capDays > advanceLimit
            ? "advance-limit"
            : !ctx.HolderAlive || ctx.HolderFresh
                ? "world-gap"
                : capDays >= MaxNarrativeJumpDays
                    ? "narrative"
                    : "survivable";
        var days = Math.Max(0, Math.Floor(bounded));
        return new AdvanceWindowResult(
            folded ? "folded" : "ticked",
            days,
            cap,
            Math.Max(0, JsRound(fromMinute)),
            folded ? 0 : cost.TicksIn(Math.Max(0, Math.Floor(bounded)), ids));
    }

    public static TickCost CreateTickCost(double stepsBudget, IReadOnlyList<KeyValuePair<string, TickPeriod>> periods)
    {
        var entries = periods.OrderBy(p => p.Value.Order).Select(p => (p.Key, p.Value.Order, p.Value.PeriodMinutes)).ToList();
        double TicksPerDay(IReadOnlyList<string> selected) =>
            entries.Where(e => selected.Count == 0 || selected.Contains(e.Key))
                .Sum(e => e.PeriodMinutes > 0 ? Math.Floor(1440 / e.PeriodMinutes) : 0);
        IReadOnlyList<double> TickOffsets(IReadOnlyList<string> selected)
        {
            var offsets = new List<double>();
            foreach (var (key, _, periodMinutes) in entries)
            {
                if (selected.Count > 0 && !selected.Contains(key)) continue;
                if (periodMinutes <= 0) continue;
                for (var m = 0.0; m < 1440; m += periodMinutes) offsets.Add(m);
            }
            return offsets.OrderBy(v => v).ToList();
        }
        return new TickCost
        {
            StepsBudget = Math.Max(0, Math.Floor(stepsBudget)),
            MaxAdvanceDays = MaxCatchupDays,
            TicksPerDay = TicksPerDay,
            TickOffsets = TickOffsets,
            TicksIn = (days, selected) => Math.Max(0, Math.Floor(days)) * TicksPerDay(selected),
        };
    }

    public static string FormatTimeWindow(AdvanceWindowResult window) =>
        $"[time: at most {JsNum(window.Days)} days]";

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

    public static AbsenceOffer QuoteAbsence(AbsenceQuoteInput input)
    {
        var wanted = double.IsFinite(input.Days) ? Math.Max(0, Math.Floor(input.Days)) : 0;
        var coinPerDay = input.CoinPerDay ?? 0;
        var itemRates = input.ItemPerDay ?? Array.Empty<ItemPerDayRate>();
        var coinHave = input.Coin is double coin && double.IsFinite(coin) ? Math.Max(0, Math.Floor(coin)) : 0;
        double ItemHave(string name)
        {
            if (input.Items is not JsonArray items) return 0;
            double total = 0;
            foreach (var raw in items)
            {
                if (raw is JsonValue rv && rv.TryGetValue<string>(out var str))
                {
                    if (str == name) total += 1;
                }
                else if (raw is JsonObject entry)
                {
                    if (JsStringOf(entry["name"]) != name) continue;
                    double? q = null;
                    if (entry["quantity"] is JsonValue qv)
                    {
                        if (qv.TryGetValue<double>(out var qd)) q = qd;
                        else if (qv.TryGetValue<long>(out var ql)) q = ql;
                        else if (qv.TryGetValue<int>(out var qi)) q = qi;
                    }
                    if (q is null && entry["count"] is JsonValue cv)
                    {
                        if (cv.TryGetValue<double>(out var cd)) q = cd;
                        else if (cv.TryGetValue<long>(out var cl)) q = cl;
                        else if (cv.TryGetValue<int>(out var ci)) q = ci;
                    }
                    if (q is double qval && double.IsFinite(qval)) total += Math.Max(0, Math.Floor(qval));
                }
            }
            return total;
        }
        var maxAffordable = Math.Max(0, Math.Floor(input.MaxDays ?? MaxCatchupDays));
        if (coinPerDay > 0) maxAffordable = Math.Min(maxAffordable, Math.Floor(coinHave / coinPerDay));
        foreach (var rate in itemRates)
        {
            if (rate.Count <= 0) continue;
            maxAffordable = Math.Min(maxAffordable, Math.Floor(ItemHave(rate.Name) / rate.Count));
        }
        var affordable = wanted <= maxAffordable;
        var costCoin = Math.Max(0, Math.Min(wanted, maxAffordable) * coinPerDay);
        var costItems = itemRates
            .Where(rate => rate.Count > 0)
            .Select(rate => $"{rate.Name} x{JsNum(Math.Max(0, Math.Min(wanted, maxAffordable) * rate.Count))}")
            .ToList();
        var tasks = (input.Tasks ?? Array.Empty<AbsenceTask>()).Take(2).ToList();
        return new AbsenceOffer(
            wanted,
            new AbsenceProvisions(costCoin, costItems),
            string.IsNullOrEmpty(input.Keeper) ? null : input.Keeper,
            tasks,
            affordable,
            Math.Max(0, maxAffordable),
            !affordable ? $"only {JsNum(Math.Max(0, maxAffordable))} days affordable" : null);
    }

    public static string FormatTimeRefusal(AdvanceWindowResult window, double askedDays)
    {
        var asked = double.IsFinite(askedDays) ? Math.Max(0, JsRound(askedDays)) : 0;
        var accepted = Math.Min(asked, window.Days);
        var text = $"time capped at {JsNum(window.Days)} days (asked {JsNum(asked)}, accepted {JsNum(accepted)})";
        return text.Length <= 120 ? text : text[..119] + "…";
    }

    public static AdvanceWindowResult TimeWindowFromState(
        NeedsState? stateSurvival, double appliedMinute, JumpContext ctx, TickCost cost, IReadOnlyList<string>? ids = null)
    {
        var needs = ctx.Needs ?? stateSurvival;
        return AdvanceWindow(ctx with { Needs = needs }, appliedMinute, cost, ids);
    }
}

public sealed record TickPeriod(int Order, double PeriodMinutes);
