namespace FusionRpg.Core.Knowledge;

/// <summary>One journal-facing entry: an observed knowledge entry or a synthesized suspicion row.</summary>
public sealed class PlayerJournalEntry
{
    public KnowledgeEntry? Observed { get; init; }
    public string HolderId { get; init; } = "pc";
    public string FactId { get; init; } = "";
    public string? FactSource { get; init; }
    public string Stance { get; init; } = "";
    public string? Text { get; init; }
    public bool? CanRipen { get; init; }
    public RipeningProgress? Ripening { get; init; }
}

public sealed record RipeningProgress(double Days, double Elapsed, bool Due);

/// <summary>Pure journal projection from snapshot <c>ext/ripening.service.ts playerJournalEntries</c> (W8 T8.2g-2c).</summary>
public static class JournalKnowledge
{
    public static IReadOnlyList<PlayerJournalEntry> PlayerJournalEntries(
        KnowledgeState state,
        IReadOnlyList<KnowledgeEntry> visible,
        System.Text.Json.Nodes.JsonObject meta)
    {
        var observed = new HashSet<KnowledgeEntry>(visible, ReferenceEqualityComparer.Instance);
        var now = FusionRpg.Core.Time.GameClock.WorldMinute(meta);
        var running = state.Entries.Any(e => e.HolderId == "pc" && e.Ripening is not null);
        var daysNode = meta["gameRipening"] is System.Text.Json.Nodes.JsonObject rj ? rj["days"] : null;
        double days = 7;
        if (daysNode is System.Text.Json.Nodes.JsonValue dv)
        {
            if (dv.TryGetValue<double>(out var dd)) days = dd;
            else if (dv.TryGetValue<long>(out var dl)) days = dl;
            else if (dv.TryGetValue<int>(out var di)) days = di;
        }

        var output = new List<PlayerJournalEntry>();
        foreach (var entry in state.Entries)
        {
            if (entry.HolderId != "pc") continue;
            if (observed.Contains(entry))
            {
                output.Add(new PlayerJournalEntry
                {
                    Observed = entry,
                    HolderId = entry.HolderId,
                    FactId = entry.FactId,
                    FactSource = entry.FactSource,
                    Stance = entry.Stance,
                });
                continue;
            }
            if (entry.Stance is not ("suspects" or "believes")) continue;
            var resolved = KnowledgeCore.ResolveKnowledgeFact(state.Definitions, entry.FactId, entry.FactSource);
            var quoted = entry.DerivedBy == "mention" && entry.Via == "heard";
            var undefinedFact = !resolved.Ok && resolved.Code == "not_found";
            if (entry.Ripening is null && !quoted && !undefinedFact) continue;
            RipeningProgress? progress = null;
            if (entry.Ripening is not null)
            {
                var elapsed = Math.Min(days, Math.Max(0, days - Math.Ceiling((entry.Ripening.UntilMinute - now) / 1440)));
                progress = new RipeningProgress(days, elapsed, entry.Ripening.UntilMinute <= now);
            }
            output.Add(new PlayerJournalEntry
            {
                Observed = null,
                HolderId = "pc",
                FactId = entry.FactId,
                FactSource = entry.FactSource,
                Stance = entry.Stance,
                Text = quoted ? entry.Mention : null,
                CanRipen = !running && undefinedFact,
                Ripening = progress,
            });
        }
        return output;
    }
}
