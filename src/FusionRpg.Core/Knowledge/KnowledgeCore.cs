using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Knowledge;

public sealed class KnowledgeSourceRef
{
    public string ChatId { get; set; } = "";
    public string MessageId { get; set; } = "";
    public long SwipeIndex { get; set; }
    public string Owner { get; set; } = "";
    public string? EventId { get; set; }
    public string? EffectId { get; set; }
    public double Revision { get; set; }
    public string? ContentHash { get; set; }

    public KnowledgeSourceRef Clone() => (KnowledgeSourceRef)MemberwiseClone();
}

public sealed class KnowledgeEntry
{
    public string EventId { get; set; } = "";
    public string HolderId { get; set; } = "";
    public string FactId { get; set; } = "";
    public string? FactSource { get; set; }
    public string Stance { get; set; } = "";
    public string Via { get; set; } = "";
    public string? FromHolderId { get; set; }
    public double? AtMinute { get; set; }
    public double? ToldAtMinute { get; set; }
    public KnowledgeSourceRef SourceRef { get; set; } = new();
    public KnowledgeAnchor? Anchor { get; set; }
    public double? Ordinal { get; set; }
    public string? DerivedBy { get; set; }
    public string? Mention { get; set; }
    public KnowledgeRipening? Ripening { get; set; }

    public KnowledgeEntry Clone()
    {
        var copy = (KnowledgeEntry)MemberwiseClone();
        copy.SourceRef = SourceRef.Clone();
        if (Anchor is not null) copy.Anchor = new KnowledgeAnchor(Anchor.MessageId, Anchor.SwipeIndex);
        if (Ripening is not null) copy.Ripening = Ripening with { };
        return copy;
    }
}

public sealed record KnowledgeAnchor(string MessageId, long SwipeIndex);
public sealed record KnowledgeRipening(double UntilMinute, string ReceiptId);

public sealed class KnowledgeFactDefinition
{
    public string Id { get; set; } = "";
    public string Source { get; set; } = "";
    public string Text { get; set; } = "";
    public string? Kind { get; set; }
    public bool? Secret { get; set; }
    public string? Site { get; set; }
    public string? Person { get; set; }
    public double? Revision { get; set; }
    public string? DerivedBy { get; set; }
    public KnowledgeSourceRef? OriginRef { get; set; }
    public double? OccurredAtMinute { get; set; }
    public System.Text.Json.Nodes.JsonObject? Anchor { get; set; }
    public System.Text.Json.Nodes.JsonNode? Binding { get; set; }
}

public sealed record KnowledgeConflict(string HolderId, string FactId, string? FactSource, IReadOnlyList<string> Stances);

public sealed class KnowledgeState
{
    public IReadOnlyList<KnowledgeEntry> Entries { get; set; } = Array.Empty<KnowledgeEntry>();
    public IReadOnlyList<KnowledgeFactDefinition> Definitions { get; set; } = Array.Empty<KnowledgeFactDefinition>();
    public IReadOnlyList<KnowledgeConflict> Conflicts { get; set; } = Array.Empty<KnowledgeConflict>();
}

public sealed class KnowledgeFactView
{
    public string HolderId { get; set; } = "";
    public string FactId { get; set; } = "";
    public string? FactSource { get; set; }
    public string Stance { get; set; } = "";
    public string Via { get; set; } = "";
    public IReadOnlyList<string> Vias { get; set; } = Array.Empty<string>();
    public string? FromHolderId { get; set; }
    public IReadOnlyList<KnowledgeSourceRef> SourceRefs { get; set; } = Array.Empty<KnowledgeSourceRef>();
    public string? Text { get; set; }
    public bool Secret { get; set; }
    public string? DerivedBy { get; set; }
}

public sealed class KnowledgeView
{
    public string HolderId { get; set; } = "";
    public string ViewScope { get; set; } = "actor";
    public IReadOnlyList<KnowledgeFactView> Facts { get; set; } = Array.Empty<KnowledgeFactView>();
    public IReadOnlyList<KnowledgeEntry> Entries { get; set; } = Array.Empty<KnowledgeEntry>();
}

public sealed class ClueRuleRequirement
{
    public string HolderId { get; set; } = "";
    public string FactId { get; set; } = "";
    public string? FactSource { get; set; }
    public IReadOnlyList<string>? Via { get; set; }
    public string? Stance { get; set; }
}

public sealed class ClueRuleYield
{
    public string FactId { get; set; } = "";
    public string? FactSource { get; set; }
    public string? Stance { get; set; }
    public string? HolderId { get; set; }
}

public sealed class ClueRule
{
    public string Id { get; set; } = "";
    public IReadOnlyList<ClueRuleRequirement> Requires { get; set; } = Array.Empty<ClueRuleRequirement>();
    public IReadOnlyList<ClueRuleYield> Yields { get; set; } = Array.Empty<ClueRuleYield>();
}

public sealed record KnowledgeResolveResult(bool Ok, KnowledgeFactDefinition? Definition, string? Code);

public sealed record KnowledgeDeriveOutput(
    KnowledgeState State,
    IReadOnlyList<(string HolderId, string FactId, string? FactSource)> Contradictions,
    IReadOnlyList<KnowledgeEntry> Derived);

/// <summary>
/// Pure S1 knowledge fold/views from snapshot <c>shared/features/ext/knowledge/types.ts</c>
/// + <c>fold.ts</c> (W8 T8.2g-1, U3). Deterministic, no I/O, no RNG. Golden vectors
/// executed from snapshot TS under Node 25; locale tie-breaks use InvariantCulture.
/// </summary>
public static class KnowledgeCore
{
    public const int KnowledgeBlockMax = 300;
    public static readonly IReadOnlyList<string> ViasList = new[] { "seen", "read", "heard", "reported", "inferred" };
    public static readonly IReadOnlyList<string> StancesList = new[] { "knows", "believes", "suspects", "denies" };

    static readonly IReadOnlyDictionary<string, int> ViaStrength = new Dictionary<string, int>
    {
        ["seen"] = 5, ["read"] = 5, ["heard"] = 4, ["reported"] = 3, ["inferred"] = 2,
    };

    static readonly IReadOnlyDictionary<string, int> StanceStrength = new Dictionary<string, int>
    {
        ["knows"] = 4, ["believes"] = 3, ["suspects"] = 2, ["denies"] = 1,
    };

    public static int KnowledgeViaStrength(string via) => ViaStrength.TryGetValue(via, out var s) ? s : 0;

    public static string DefinitionKey(string? source, string factId) => $"{source ?? "?"}:{factId}";

    public static KnowledgeResolveResult ResolveKnowledgeFact(
        IReadOnlyList<KnowledgeFactDefinition> definitions, string factId, string? factSource = null)
    {
        var sourceFilter = string.IsNullOrEmpty(factSource) ? null : factSource;
        var matches = definitions.Where(entry => entry.Id == factId && (sourceFilter is null || entry.Source == sourceFilter)).ToList();
        if (matches.Count == 0) return new KnowledgeResolveResult(false, null, "not_found");
        if (sourceFilter is null && matches.Select(e => e.Source).Distinct(StringComparer.Ordinal).Count() > 1)
            return new KnowledgeResolveResult(false, null, "ambiguous_fact");
        return new KnowledgeResolveResult(true, matches[0], null);
    }

    public static bool IsSecretKnowledgeFact(KnowledgeFactDefinition? definition) => definition?.Secret == true;

    static string EntryTupleKey(KnowledgeEntry entry) =>
        string.Join("\u0000", entry.HolderId, entry.FactSource ?? "", entry.FactId, entry.Stance, entry.Via, entry.FromHolderId ?? "");

    static bool ValidEntry(KnowledgeEntry? entry) =>
        entry is not null
        && entry.EventId.Length > 0
        && entry.HolderId.Length > 0
        && entry.FactId.Length > 0
        && StancesList.Contains(entry.Stance)
        && ViasList.Contains(entry.Via)
        && entry.SourceRef is not null;

    public static IReadOnlyList<KnowledgeConflict> KnowledgeConflicts(IReadOnlyList<KnowledgeEntry> entries)
    {
        var order = new List<string>();
        var groups = new Dictionary<string, List<KnowledgeEntry>>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            var key = $"{entry.HolderId}\u0000{DefinitionKey(entry.FactSource, entry.FactId)}";
            if (!groups.TryGetValue(key, out var list))
            {
                list = new List<KnowledgeEntry>();
                groups[key] = list;
                order.Add(key);
            }
            list.Add(entry);
        }
        var conflicts = new List<KnowledgeConflict>();
        foreach (var key in order)
        {
            var list = groups[key];
            var stances = list.Select(e => e.Stance).Distinct(StringComparer.Ordinal)
                .OrderByDescending(s => StanceStrength.TryGetValue(s, out var w) ? w : 0)
                .ThenBy(s => s, StringComparer.InvariantCulture)
                .ToList();
            if (stances.Count <= 1) continue;
            var first = list[0];
            conflicts.Add(new KnowledgeConflict(first.HolderId, first.FactId, first.FactSource, stances));
        }
        return conflicts
            .OrderBy(c => c.HolderId, StringComparer.InvariantCulture)
            .ThenBy(c => c.FactSource ?? "", StringComparer.InvariantCulture)
            .ThenBy(c => c.FactId, StringComparer.InvariantCulture)
            .ToList();
    }

    public static KnowledgeState FoldKnowledge(
        IReadOnlyList<KnowledgeEntry> entries,
        Func<KnowledgeSourceRef, bool>? liveSource = null,
        IReadOnlyList<KnowledgeFactDefinition>? definitions = null)
    {
        liveSource ??= _ => true;
        definitions ??= Array.Empty<KnowledgeFactDefinition>();
        var ordered = entries
            .Select((entry, index) => (entry, index))
            .Where(x => ValidEntry(x.entry) && liveSource(x.entry.SourceRef))
            .OrderBy(x => x.entry.Ordinal ?? 0)
            .ThenBy(x => x.index)
            .ThenBy(x => x.entry.EventId, StringComparer.InvariantCulture);
        var seenEvent = new HashSet<string>(StringComparer.Ordinal);
        var seenTuple = new HashSet<string>(StringComparer.Ordinal);
        var kept = new List<KnowledgeEntry>();
        foreach (var (entry, _) in ordered)
        {
            if (!seenEvent.Add(entry.EventId)) continue;
            if (!seenTuple.Add(EntryTupleKey(entry))) continue;
            kept.Add(entry);
        }
        var uniqueDefinitions = new List<KnowledgeFactDefinition>();
        var seenDefs = new HashSet<string>(StringComparer.Ordinal);
        foreach (var definition in definitions)
        {
            if (definition is null || string.IsNullOrEmpty(definition.Id)) continue;
            if (!seenDefs.Add(DefinitionKey(definition.Source, definition.Id))) continue;
            uniqueDefinitions.Add(definition);
        }
        return new KnowledgeState
        {
            Entries = kept,
            Definitions = uniqueDefinitions,
            Conflicts = KnowledgeConflicts(kept),
        };
    }

    /// <summary>A quoted phrase identifies what was heard, never a definition added later with the same id.</summary>
    public static bool IsPendingKnowledge(KnowledgeEntry entry) =>
        entry.Ripening is not null || (entry.DerivedBy == "mention" && entry.Via == "heard");

    public static KnowledgeView HolderKnowledge(KnowledgeState state, string holderId, string view = "actor")
    {
        var normalizedHolder = holderId == "player" ? "pc" : holderId;
        var candidates = state.Entries.Where(entry =>
        {
            if (view == "gm") return true;
            if (IsPendingKnowledge(entry)) return false;
            if (entry.HolderId != normalizedHolder) return false;
            if (view == "player")
            {
                var resolved = ResolveKnowledgeFact(state.Definitions, entry.FactId, entry.FactSource);
                if (!resolved.Ok) return false;
                if (IsSecretKnowledgeFact(resolved.Definition)) return false;
            }
            return true;
        }).ToList();

        var groupOrder = new List<string>();
        var grouped = new Dictionary<string, (List<KnowledgeEntry> Entries, KnowledgeFactDefinition? Definition)>(StringComparer.Ordinal);
        foreach (var entry in candidates)
        {
            var resolved = ResolveKnowledgeFact(state.Definitions, entry.FactId, entry.FactSource);
            if (!resolved.Ok && view != "gm") continue;
            var factKey = $"{DefinitionKey(entry.FactSource, entry.FactId)}\u0000{entry.HolderId}";
            if (!grouped.TryGetValue(factKey, out var group))
            {
                group = (new List<KnowledgeEntry>(), resolved.Ok ? resolved.Definition : null);
                grouped[factKey] = group;
                groupOrder.Add(factKey);
            }
            group.Entries.Add(entry);
        }

        var facts = new List<KnowledgeFactView>();
        foreach (var factKey in groupOrder)
        {
            var group = grouped[factKey];
            var sorted = group.Entries
                .OrderBy(e => e.Ordinal ?? 0)
                .ThenBy(e => e.EventId, StringComparer.InvariantCulture)
                .ToList();
            var first = sorted[0];
            var bestVia = sorted
                .OrderByDescending(e => ViaStrength.TryGetValue(e.Via, out var w) ? w : 0)
                .ThenBy(e => e.EventId, StringComparer.InvariantCulture)
                .First();
            var bestStance = sorted
                .OrderByDescending(e => StanceStrength.TryGetValue(e.Stance, out var w) ? w : 0)
                .ThenBy(e => e.EventId, StringComparer.InvariantCulture)
                .First();
            var vias = sorted.Select(e => e.Via).Distinct(StringComparer.Ordinal)
                .OrderByDescending(v => ViaStrength.TryGetValue(v, out var w) ? w : 0)
                .ThenBy(v => v, StringComparer.InvariantCulture)
                .ToList();
            var sourceRefs = new List<KnowledgeSourceRef>();
            var seenRefs = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in sorted)
            {
                var key = $"{entry.SourceRef.ChatId}:{entry.SourceRef.MessageId}:{entry.SourceRef.SwipeIndex}:{entry.SourceRef.Revision}";
                if (!seenRefs.Add(key)) continue;
                sourceRefs.Add(entry.SourceRef);
            }
            var definition = group.Definition;
            var secret = IsSecretKnowledgeFact(definition);
            if (view == "player" && secret) continue;
            var derivedBy = sorted.Any(e => !string.IsNullOrEmpty(e.DerivedBy)) ? sorted.First(e => !string.IsNullOrEmpty(e.DerivedBy)).DerivedBy : null;
            facts.Add(new KnowledgeFactView
            {
                HolderId = first.HolderId,
                FactId = first.FactId,
                FactSource = first.FactSource,
                Stance = bestStance.Stance,
                Via = bestVia.Via,
                Vias = vias,
                FromHolderId = string.IsNullOrEmpty(bestVia.FromHolderId) ? null : bestVia.FromHolderId,
                SourceRefs = sourceRefs,
                Text = string.IsNullOrEmpty(definition?.Text) ? null : definition!.Text,
                Secret = secret,
                DerivedBy = derivedBy,
            });
        }
        facts = facts
            .OrderBy(f => f.HolderId, StringComparer.InvariantCulture)
            .ThenBy(f => f.FactId, StringComparer.InvariantCulture)
            .ThenBy(f => f.FactSource ?? "", StringComparer.InvariantCulture)
            .ToList();
        return new KnowledgeView { HolderId = normalizedHolder, ViewScope = view, Facts = facts, Entries = candidates };
    }

    public static KnowledgeDeriveOutput DeriveKnowledge(KnowledgeState state, IReadOnlyList<ClueRule> rules)
    {
        var entries = new List<KnowledgeEntry>(state.Entries);
        var derived = new List<KnowledgeEntry>();
        var orderedRules = rules.OrderBy(r => r.Id, StringComparer.InvariantCulture).ToList();

        bool MatchesRequirement(string holderId, KnowledgeEntry entry, ClueRuleRequirement require) =>
            !IsPendingKnowledge(entry)
            && entry.HolderId == holderId
            && entry.FactId == require.FactId
            && (string.IsNullOrEmpty(require.FactSource) || entry.FactSource == require.FactSource)
            && entry.Stance != "denies"
            && (string.IsNullOrEmpty(require.Stance) || entry.Stance == require.Stance)
            && ResolveKnowledgeFact(state.Definitions, require.FactId, require.FactSource).Ok
            && (require.Via is null || require.Via.Count == 0 || require.Via.Contains(entry.Via))
            && ResolveKnowledgeFact(state.Definitions, entry.FactId, entry.FactSource).Ok;

        var passes = Math.Min(64, orderedRules.Count + entries.Count + 1);
        for (var pass = 0; pass < passes; pass += 1)
        {
            var added = false;
            foreach (var rule in orderedRules)
            {
                if (rule is null || string.IsNullOrEmpty(rule.Id) || rule.Requires.Count == 0) continue;
                var holders = rule.Requires.Select(r => r.HolderId).Where(h => !string.IsNullOrEmpty(h)).Distinct(StringComparer.Ordinal).ToList();
                var scopedHolder = holders.Count == 1 ? holders[0] : null;
                var satisfiedEntries = new List<KnowledgeEntry>();
                var satisfied = true;
                foreach (var require in rule.Requires)
                {
                    if (string.IsNullOrEmpty(require.HolderId) || string.IsNullOrEmpty(require.FactId))
                    {
                        satisfied = false;
                        break;
                    }
                    var match = entries.FirstOrDefault(entry => MatchesRequirement(require.HolderId, entry, require));
                    if (match is null)
                    {
                        satisfied = false;
                        break;
                    }
                    satisfiedEntries.Add(match);
                }
                if (!satisfied) continue;
                foreach (var yieldItem in rule.Yields)
                {
                    if (string.IsNullOrEmpty(yieldItem.FactId)) continue;
                    var holderId = string.IsNullOrEmpty(yieldItem.HolderId) ? scopedHolder : yieldItem.HolderId;
                    if (string.IsNullOrEmpty(holderId)) continue;
                    var resolvedYield = state.Definitions.Count > 0
                        ? ResolveKnowledgeFact(state.Definitions, yieldItem.FactId, yieldItem.FactSource)
                        : new KnowledgeResolveResult(true, null, null);
                    if (!resolvedYield.Ok) continue;
                    var yieldSource = string.IsNullOrEmpty(yieldItem.FactSource)
                        ? resolvedYield.Definition?.Source
                        : yieldItem.FactSource;
                    var stance = string.IsNullOrEmpty(yieldItem.Stance) ? "knows" : yieldItem.Stance!;
                    var existing = entries.Any(entry =>
                        entry.HolderId == holderId
                        && entry.FactId == yieldItem.FactId
                        && (string.IsNullOrEmpty(yieldSource) || entry.FactSource == yieldSource)
                        && entry.Via == "inferred"
                        && entry.Stance == stance);
                    if (existing) continue;
                    var sourceEntry = satisfiedEntries.FirstOrDefault(entry =>
                        entry.HolderId == holderId
                        && rule.Requires.Any(require =>
                            require.FactId == entry.FactId
                            && (string.IsNullOrEmpty(require.FactSource) || require.FactSource == entry.FactSource)))
                        ?? satisfiedEntries[0];
                    if (sourceEntry is null) continue;
                    var eventId = $"clue:{rule.Id}:{holderId}:{yieldSource ?? ""}:{yieldItem.FactId}";
                    if (entries.Any(entry => entry.EventId == eventId)) continue;
                    var sourceRef = sourceEntry.SourceRef.Clone();
                    sourceRef.Owner = "S1";
                    var derivedEntry = new KnowledgeEntry
                    {
                        EventId = eventId,
                        HolderId = holderId!,
                        FactId = yieldItem.FactId,
                        FactSource = yieldSource,
                        Stance = stance,
                        Via = "inferred",
                        AtMinute = sourceEntry.AtMinute,
                        SourceRef = sourceRef,
                        Anchor = sourceEntry.Anchor is null ? null : new KnowledgeAnchor(sourceEntry.Anchor.MessageId, sourceEntry.Anchor.SwipeIndex),
                        DerivedBy = rule.Id,
                        Ordinal = sourceEntry.Ordinal,
                    };
                    entries.Add(derivedEntry);
                    derived.Add(derivedEntry);
                    added = true;
                }
            }
            if (!added) break;
        }
        var next = FoldKnowledge(entries, _ => true, state.Definitions);
        var contradictions = next.Conflicts.Select(c => (c.HolderId, c.FactId, c.FactSource)).ToList();
        return new KnowledgeDeriveOutput(next, contradictions, derived);
    }

    static string Clip(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        if (maxChars <= 1) return text[..Math.Max(0, maxChars)];
        return text[..(maxChars - 1)].TrimEnd() + "…";
    }

    public static string RenderKnowledgeBlock(KnowledgeView view, int maxChars = KnowledgeBlockMax)
    {
        if (view.Facts.Count == 0) return "";
        var parts = view.Facts.Select(fact =>
        {
            var source = fact.Via is "seen" or "read"
                ? $"{fact.Via}, source {(fact.SourceRefs.Count > 0 ? fact.SourceRefs[0].MessageId : "?")}"
                : fact.Via;
            var from = !string.IsNullOrEmpty(fact.FromHolderId) ? $" from {fact.FromHolderId}" : "";
            return $"{fact.Stance} {fact.FactId} ({source}{from})";
        });
        return Clip($"KNOWLEDGE (view: {view.HolderId}): {string.Join("; ", parts)}.", maxChars);
    }

    public static string RenderClueBoard(KnowledgeState state, int maxChars = KnowledgeBlockMax)
    {
        if (state.Entries.Count == 0) return "";
        var order = new List<string>();
        var groups = new Dictionary<string, (string FactId, string? FactSource, List<string> Holders)>(StringComparer.Ordinal);
        foreach (var entry in state.Entries)
        {
            var key = $"{entry.FactSource ?? ""}:{entry.FactId}";
            if (!groups.TryGetValue(key, out var group))
            {
                group = (entry.FactId, entry.FactSource, new List<string>());
                groups[key] = group;
                order.Add(key);
            }
            var holder = $"{entry.HolderId} ({entry.Via})";
            if (!group.Holders.Contains(holder)) group.Holders.Add(holder);
        }
        var parts = order.Select(key => $"fact {groups[key].FactId} — holders: {string.Join(", ", groups[key].Holders)}").ToList();
        if (state.Conflicts.Count > 0)
        {
            parts.AddRange(state.Conflicts.Select(conflict =>
                $"conflict {conflict.HolderId} {conflict.FactId} ({string.Join("/", conflict.Stances)})"));
        }
        return Clip($"CLUE_BOARD (gm): {string.Join("; ", parts)}.", maxChars);
    }

    public static (KnowledgeView View, string Text) KnowledgeBlockForHolder(
        KnowledgeState state, string holderId, string scope, int maxChars = KnowledgeBlockMax)
    {
        var view = HolderKnowledge(state, holderId, scope);
        return (view, RenderKnowledgeBlock(view, maxChars));
    }
}
