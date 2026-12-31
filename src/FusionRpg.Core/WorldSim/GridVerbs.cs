namespace FusionRpg.Core.WorldSim;

/// <summary>Verb grid core from snapshot <c>shared/features/ext/grid.ts</c> (W8 T8.3-1, U3).</summary>
public static class GridSlotIds
{
    public static readonly IReadOnlyList<string> All = new[] { "tool", "target", "cost", "company" };
}

public sealed record GridSlotSpec(
    string Id,
    string Label,
    IReadOnlyDictionary<string, int>? Accepts = null,
    int Max = 1);

public sealed record GridOutcome(
    IReadOnlyDictionary<string, int> When,
    System.Collections.Generic.IReadOnlyList<System.Text.Json.Nodes.JsonObject> Effect);

public sealed record GridVerb(
    string Verb,
    IReadOnlyList<GridSlotSpec> Slots,
    IReadOnlyList<GridOutcome> Outcomes);

public sealed record GridPlaceObject(IReadOnlyDictionary<string, int>? Aspects = null);

public sealed record SlotVerdict(string State, string? By = null, string? Reason = null);

public sealed record GridClientSlot(string Id, string Label, bool Hidden);

public sealed record GridClientView(string Verb, IReadOnlyList<GridClientSlot> Slots);

/// <summary>
/// Typed slots, outcomes keyed by Aspect (never by itemId) from snapshot
/// <c>shared/features/ext/grid.ts</c> (W8 T8.3-1). Golden vectors from Node 25.
/// </summary>
public static class GridVerbs
{
    public static SlotVerdict SlotVerdict(GridSlotSpec spec, IReadOnlyList<IReadOnlyDictionary<string, int>> cards)
    {
        if (cards.Count > spec.Max)
        {
            var by = spec.Accepts is not null && spec.Accepts.Count > 0
                ? spec.Accepts.Keys.First()
                : "capacity";
            return new SlotVerdict("closed", by, "too many cards");
        }
        if (spec.Accepts is null || spec.Accepts.Count == 0) return new SlotVerdict("open");
        var total = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var card in cards)
            foreach (var pair in card)
                total[pair.Key] = (total.TryGetValue(pair.Key, out var current) ? current : 0) + pair.Value;
        foreach (var pair in spec.Accepts)
        {
            var have = total.TryGetValue(pair.Key, out var value) ? value : 0;
            if (have < pair.Value) return new SlotVerdict("closed", pair.Key, $"needs {spec.Label}");
        }
        return new SlotVerdict("open");
    }

    public static IReadOnlyDictionary<string, int> CombineAspects(IReadOnlyList<IReadOnlyDictionary<string, int>> cards)
    {
        var output = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var card in cards)
            foreach (var pair in card)
                output[pair.Key] = (output.TryGetValue(pair.Key, out var current) ? current : 0) + pair.Value;
        return output;
    }

    public static GridOutcome? OutcomeForAspect(GridVerb grid, IReadOnlyDictionary<string, int> aspects)
    {
        foreach (var outcome in grid.Outcomes)
        {
            var ok = true;
            foreach (var pair in outcome.When)
            {
                var have = aspects.TryGetValue(pair.Key, out var value) ? value : 0;
                if (have < pair.Value) { ok = false; break; }
            }
            if (ok) return outcome;
        }
        return null;
    }

    public static int MaxSlotCost(IReadOnlyList<GridSlotSpec> specs) =>
        specs.Sum(s => s.Max);

    public static IReadOnlyList<string> GridIssues(IReadOnlyList<GridVerb> grids, IReadOnlyList<GridPlaceObject>? placeObjects = null)
    {
        placeObjects ??= Array.Empty<GridPlaceObject>();
        var issues = new List<string>();
        foreach (var grid in grids)
        {
            if (string.IsNullOrEmpty(grid.Verb)) issues.Add("grid verb requires verb");
            if (grid.Slots.Count > 3) issues.Add($"{grid.Verb}: slots > 3");
            if (MaxSlotCost(grid.Slots) > 3) issues.Add($"{grid.Verb}: max slot cost > 3");
            foreach (var slot in grid.Slots)
            {
                if (!GridSlotIds.All.Contains(slot.Id)) issues.Add($"{grid.Verb}: unknown slot {slot.Id}");
                if (slot.Accepts is not null && slot.Accepts.Count > 0 && placeObjects.Count > 0)
                {
                    var any = placeObjects.Any(obj =>
                        slot.Accepts.All(pair =>
                            (obj.Aspects is not null && obj.Aspects.TryGetValue(pair.Key, out var have) ? have : 0) >= pair.Value));
                    if (!any) issues.Add($"{grid.Verb}: slot {slot.Id} accepts no object in this place");
                }
            }
            foreach (var outcome in grid.Outcomes)
                if (outcome.Effect.Count == 0) issues.Add($"{grid.Verb}: empty outcome");
        }
        return issues;
    }

    public static GridClientView ViewForClient(GridVerb grid, IReadOnlySet<string> observedAspects)
    {
        var slots = new List<GridClientSlot>();
        foreach (var slot in grid.Slots)
        {
            var required = slot.Accepts?.Keys ?? Enumerable.Empty<string>();
            var hidden = required.Any(aspect => !observedAspects.Contains(aspect));
            var label = hidden ? "something you cannot quite name" : slot.Label;
            slots.Add(new GridClientSlot(slot.Id, label, hidden));
        }
        return new GridClientView(grid.Verb, slots);
    }

    /// <summary>ADR-04: configured verb with outcomes matching no reachable aspect set is a dead verb.</summary>
    public static IReadOnlyList<string> OutcomeCoverageIssues(IReadOnlyList<GridVerb> grids, IReadOnlyList<IReadOnlyDictionary<string, int>> reachable)
    {
        var issues = new List<string>();
        foreach (var grid in grids)
        {
            if (grid.Outcomes.Count == 0)
            {
                issues.Add(grid.Verb + ": no outcomes");
                continue;
            }
            if (grid.Outcomes.Any(outcome => outcome.When.Count == 0)) continue;
            var covered = reachable.Any(aspects =>
            {
                foreach (var outcome in grid.Outcomes)
                {
                    var ok = true;
                    foreach (var pair in outcome.When)
                    {
                        var have = aspects.TryGetValue(pair.Key, out var value) ? value : 0;
                        if (have < pair.Value) { ok = false; break; }
                    }
                    if (ok) return true;
                }
                return false;
            });
            if (!covered)
                issues.Add(grid.Verb + ": no outcome matches any reachable aspect combination (strict no_aspect_outcome)");
        }
        return issues;
    }
}
