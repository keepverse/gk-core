namespace FusionRpg.Core.Knowledge;

public sealed record RipeningStart(bool Ok, KnowledgeEntry? Entry = null, double? UntilMinute = null, string? Code = null);

public sealed record RipeningSettlementEntry(string EventId, string HolderId, string FactId, string Outcome, string Stance);

public sealed record RipeningGrudge(string HolderId, string FactId, double DueDay);

public sealed record RipeningSettlement(
    IReadOnlyList<KnowledgeEntry> Entries,
    IReadOnlyList<RipeningSettlementEntry> Settled,
    RipeningGrudge? Grudge,
    double RewardPoints);

/// <summary>
/// Thought cabinet J1 from snapshot <c>shared/features/ext/ripening.ts</c>
/// (W8 T8.2g-2, U3): one ripening per holder, no mechanical reward. Pure, no I/O.
/// Golden vectors executed from snapshot TS under Node 25.
/// </summary>
public static class Ripening
{
    public static readonly IReadOnlyList<string> ObligationKinds = new[]
    {
        "promise", "debt", "favor", "contract", "rival", "spouse", "duty", "master", "grudge",
    };

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Floor(value) == value && Math.Abs(value) <= 9007199254740991;

    static double JsRound(double value) => Math.Floor(value + 0.5);

    public static RipeningStart CanStart(
        IReadOnlyList<KnowledgeEntry> entries,
        IReadOnlyList<KnowledgeFactDefinition> definitions,
        string holderId,
        string factId,
        string? factSource,
        double days,
        double atMinute,
        string receiptId)
    {
        if (!IsSafeInteger(days) || days <= 0 || !IsSafeInteger(atMinute + days * 1440))
            return new RipeningStart(false, Code: "bad_days");
        if (entries.Any(e => e.HolderId == holderId && e.Ripening is not null))
            return new RipeningStart(false, Code: "already_ripening");
        if (KnowledgeCore.ResolveKnowledgeFact(definitions, factId, factSource).Ok)
            return new RipeningStart(false, Code: "defined");
        var entry = entries.FirstOrDefault(e =>
            e.HolderId == holderId
            && e.FactId == factId
            && (string.IsNullOrEmpty(factSource) || e.FactSource == factSource)
            && (e.Stance == "suspects" || e.Stance == "believes"));
        if (entry is null) return new RipeningStart(false, Code: "not_a_suspicion");
        var untilMinute = Math.Max(0, JsRound(atMinute)) + JsRound(days) * 1440;
        var startEntry = entry.Clone();
        startEntry.Ripening = new KnowledgeRipening(untilMinute, receiptId);
        return new RipeningStart(true, startEntry, untilMinute, null);
    }

    public static RipeningSettlement Settle(
        IReadOnlyList<KnowledgeEntry> entries,
        IReadOnlyList<KnowledgeFactDefinition> definitions,
        double nowMinute,
        double day,
        bool s2Deep,
        IReadOnlySet<string>? contradicts = null,
        string? receiptId = null)
    {
        var cloned = entries.Select(e => e.Clone()).ToList();
        var settled = new List<RipeningSettlementEntry>();
        RipeningGrudge? grudge = null;
        for (var i = 0; i < cloned.Count; i++)
        {
            var entry = cloned[i];
            if (entry.Ripening is null || entry.Ripening.UntilMinute > nowMinute) continue;
            var def = KnowledgeCore.ResolveKnowledgeFact(definitions, entry.FactId, entry.FactSource);
            if (!def.Ok)
            {
                entry.Ripening = null;
                continue;
            }
            var wrong = (contradicts is not null && contradicts.Contains($"{entry.FactSource ?? def.Definition!.Source}:{entry.FactId}"))
                || entry.Stance == "denies";
            if (wrong)
            {
                var next = entry.Clone();
                next.Stance = "denies";
                next.DerivedBy = "prose";
                next.Ripening = null;
                cloned[i] = next;
                settled.Add(new RipeningSettlementEntry($"{entry.EventId}:ripening", entry.HolderId, entry.FactId, "false", "denies"));
                if (s2Deep && grudge is null)
                    grudge = new RipeningGrudge(entry.HolderId, entry.FactId, day + 30);
            }
            else
            {
                var next = entry.Clone();
                next.Stance = "knows";
                next.Via = "inferred";
                next.DerivedBy = "prose";
                next.SourceRef.EventId = entry.Ripening.ReceiptId;
                next.Ripening = null;
                cloned[i] = next;
                settled.Add(new RipeningSettlementEntry($"{entry.EventId}:ripening", entry.HolderId, entry.FactId, "true", "knows"));
            }
        }
        return new RipeningSettlement(cloned, settled, grudge, 0);
    }

    /// <summary>Parser: unknown obligation kinds are never coerced to "promise".</summary>
    public static string? ParseObligationKind(string? raw)
    {
        var value = raw is null ? "" : raw.Trim().ToLowerInvariant();
        return ObligationKinds.Contains(value) ? value : null;
    }

    /// <summary>J1 view suffix: e.g. <c>ngờ · ngày 3/7</c>; no progress bar and no extra stance.</summary>
    public static string? Label(KnowledgeEntry entry, double atMinute, double totalDays = 7)
    {
        if (entry.Ripening is null) return null;
        var remaining = Math.Max(0, Math.Ceiling((entry.Ripening.UntilMinute - atMinute) / 1440));
        var elapsed = Math.Max(0, totalDays - remaining);
        var baseText = entry.Stance == "believes" ? "tin" : "ngờ";
        return $"{baseText} · ngày {JsNumber(elapsed)}/{JsNumber(totalDays)}";
    }

    static string JsNumber(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    public static string EntryKeyForRipening(KnowledgeEntry entry) =>
        $"{entry.HolderId}:{entry.FactSource ?? ""}:{entry.FactId}";
}
