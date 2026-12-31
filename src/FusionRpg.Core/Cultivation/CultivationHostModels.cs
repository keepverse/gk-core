using FusionRpg.Core.Content;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Cultivation;

/// <summary>Host-facing result union (blueprint `HostResult&lt;T&gt;`): value or named refusal with optional available rounds.</summary>
public sealed record HostResult<T>(
    bool Ok,
    T? Value,
    string? RefusalCode = null,
    string? Detail = null,
    long? AvailableRounds = null)
{
    public static HostResult<T> Success(T value) => new(true, value);
    public static HostResult<T> Refuse(string code, string? detail = null, long? availableRounds = null) =>
        new(false, default, code, detail, availableRounds);
}

/// <summary>Player-facing lifespan snapshot (blueprint `LifespanView`): years + realm cache.</summary>
public sealed record LifespanView(
    double AgeYears,
    double BudgetYears,
    double RemainingYears,
    int HighestRealmOrder,
    bool Deceased);

/// <summary>Host-facing tile input (blueprint `TileInput`).</summary>
public sealed record TileInput(
    string? ZoneId = null,
    string? PresetId = null,
    string? Description = null,
    IReadOnlyList<string>? TerrainTags = null,
    string? FieldBand = null,
    double? MinutesPerDay = null);

/// <summary>Resolved tile availability (blueprint `TileInfo`).</summary>
public sealed record TileInfo(
    string ZoneId,
    string PresetId,
    string LabelKey,
    string Level,
    double YieldMultiplier,
    double Stock,
    double Capacity,
    long RoundsAvailable,
    int MinutesPerDay,
    double MinutesPerRound);

/// <summary>Absorb outcome (blueprint `AbsorbOutcome`).</summary>
public sealed record AbsorbOutcome(
    TileInfo Tile,
    int Rounds,
    double TimeCostMinutes,
    IReadOnlyList<ActivityOutcome> Outcomes,
    double StockAfter,
    CultivationProgress Progress);

/// <summary>Host fixture input (blueprint `CultivationHostOptions`).</summary>
public sealed record CultivationHostOptions(
    DicePort? Dice = null,
    double? PowerK = null,
    EnvironmentPort? Environment = null,
    ResourcePort? Resources = null,
    ICultivationProfilePersistence? Persistence = null);

/// <summary>Durable cultivation profile snapshots keyed by actor (host-owned store, ADR-0040).</summary>
public interface ICultivationProfilePersistence
{
    ProfileState? Load(string actorId);
    void Save(string actorId, ProfileState profile);
}

/// <summary>Story/authored qi site request (blueprint `QiSiteInstance`: minute-based expiry at the host door).</summary>
public sealed record CultivationQiSite(
    string Id,
    string KindId,
    string? ZoneId = null,
    double? X = null,
    double? Y = null,
    double? Z = null,
    double? Level = null,
    double? Radius = null,
    double? ExpiresAtMinute = null);

/// <summary>Technique display metadata for inventory/trade ids (blueprint `techniqueInfo`).</summary>
public sealed record CultivationTechniqueInfo(
    string Id,
    string LabelKey,
    string? NameVi,
    string? NameEn,
    int MinRealmOrder,
    double LearnCostLabour);

/// <summary>Host clock advance result (blueprint `advanceClock`).</summary>
public sealed record AdvanceClockResult(
    double FromMinute,
    double ToMinute,
    IReadOnlyList<string> RefilledZones);

/// <summary>
/// Lifespan / time budget math (blueprint `host/lifespan.ts`, ADR-0038): one
/// shared budget per actor across all tracks; the budget extends by the
/// HIGHEST realm ever reached (counted once); major-breakthrough seclusion is
/// paid per crossing, per track.
/// </summary>
public static class CultivationLifespan
{
    public const double LifespanYearMinutes = 525600;
    public const double BaseLifespanYears = 60;

    public static double LifespanBudgetMinutes(int highestOrder)
    {
        var years = BaseLifespanYears;
        for (var k = 1; k <= highestOrder; k++) years += k + 4;
        return years * LifespanYearMinutes;
    }

    public static double SeclusionMinutes(int enteredOrder) =>
        Math.Max(0, enteredOrder) * LifespanYearMinutes;
}

/// <summary>
/// Effective qi availability = static World-Forge field band tempered by live
/// World-Sim zone stock (blueprint `host/qi-availability.ts`): full-ish stock
/// (&gt;2/3) keeps the field band, middling drops one band, low drops two;
/// an emptied zone reads as `absent` until the weekly refill.
/// </summary>
public static class QiAvailability
{
    public static readonly IReadOnlyList<string> QiBandOrder = new[]
    {
        "absent", "barren", "thin", "ordinary", "rich", "blessed",
    };

    public static int BandIndex(string band)
    {
        for (var i = 0; i < QiBandOrder.Count; i++)
            if (QiBandOrder[i] == band) return i;
        return 0;
    }

    public static double BandYield(string band) => QiField.BandYield.GetValueOrDefault(band, 0);

    public static string EffectiveQiBand(string fieldBand, double stock, double capacity)
    {
        if (fieldBand == "absent") return "absent";
        if (!(capacity > 0) || !(stock > 0)) return "absent";
        var fraction = Math.Min(1, stock / capacity);
        var drop = fraction >= 2.0 / 3.0 ? 0 : fraction >= 1.0 / 3.0 ? 1 : 2;
        var idx = Math.Max(0, BandIndex(fieldBand) - drop);
        return QiBandOrder[idx];
    }
}
