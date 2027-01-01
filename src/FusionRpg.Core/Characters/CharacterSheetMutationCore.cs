using System.Text.Json.Nodes;

namespace FusionRpg.Core.Characters;


public sealed record CharacterSheetBatchMutationResult(
    bool Accepted, string Code, string Message,
    IReadOnlyList<string> CharacterIds, IReadOnlyList<CharacterAttributeState> States)
{
    public static CharacterSheetBatchMutationResult Accept(
        IReadOnlyList<string> ids, IReadOnlyList<CharacterAttributeState> states) =>
        new(true, "", "", ids, states);
    public static CharacterSheetBatchMutationResult Refuse(string code, string message) =>
        new(false, code, message, Array.Empty<string>(), Array.Empty<CharacterAttributeState>());
}

public sealed record CharacterSheetMutationResult(
    bool Accepted, string Code, string Message, CharacterAttributeState? State)
{
    public static CharacterSheetMutationResult Accept(CharacterAttributeState state) =>
        new(true, "", "", state);
    public static CharacterSheetMutationResult Refuse(string code, string message, CharacterAttributeState? state = null) =>
        new(false, code, message, state);
}

/// <summary>
/// W11 T11.5c canonical absolute-sheet mutation over structured JSON changes:
/// /hp/current, /scores/&lt;attributeId&gt;, /unspentPoints; /conditions accepts
/// only an empty array as a canonical no-op (the absolute sheet has no relative
/// conditions track; ADR-0063/D11). /hp/max is derived and refused mutable.
/// expectedRevision enforces CAS; one accepted change batch bumps revision once.
/// </summary>
public static class CharacterSheetMutationCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static bool TryInt(JsonNode? node, out int value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        double? n = null;
        if (v.TryGetValue<double>(out var d)) n = d;
        else if (v.TryGetValue<int>(out var i)) n = i;
        else if (v.TryGetValue<long>(out var l)) n = l;
        if (!n.HasValue || !double.IsFinite(n.Value) || Math.Floor(n.Value) != n.Value
            || n.Value < int.MinValue || n.Value > int.MaxValue) return false;
        value = (int)n.Value;
        return true;
    }

    public static CharacterSheetMutationResult ApplyChanges(
        CharacterAttributeState? state, JsonArray? changes, int? expectedRevision, CharacterAttributeRules? rules)
    {
        if (state is null) return CharacterSheetMutationResult.Refuse("state_missing", "attribute state is missing");
        if (rules is null) return CharacterSheetMutationResult.Refuse("rules_missing", "attribute rules are required");
        if (changes is null) return CharacterSheetMutationResult.Refuse("invalid_request", "changes must be an array");
        if (expectedRevision is int expected && expected != state.Revision)
            return CharacterSheetMutationResult.Refuse("stale_revision", "expectedRevision does not match the sheet", state);
        var scores = new Dictionary<string, int>(state.Scores, StringComparer.Ordinal);
        var unspent = state.UnspentPoints;
        var hpCurrent = state.HpCurrent;
        var hpMax = state.HpMax;
        var applied = 0;
        foreach (var changeNode in changes)
        {
            if (changeNode is not JsonObject change)
                return CharacterSheetMutationResult.Refuse("unsupported_sheet_change", "change must be an object", state);
            if (change.ContainsKey("op") && change["op"] is not null)
            {
                var op = change["op"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : null;
                if (op is not ("replace" or "set" or "add"))
                    return CharacterSheetMutationResult.Refuse("unsupported_sheet_change", $"unsupported change op '{op ?? "(invalid)"}'", state);
            }
            var path = change["path"] is JsonValue pv && pv.TryGetValue<string>(out var ps) ? ps : null;
            if (string.IsNullOrWhiteSpace(path))
                return CharacterSheetMutationResult.Refuse("unsupported_sheet_change", "change path is required", state);
            if (!change.ContainsKey("value"))
                return CharacterSheetMutationResult.Refuse("unsupported_sheet_change", $"change '{path}' requires value", state);
            var value = change["value"];
            if (path == "/hp/current")
            {
                if (!TryInt(value, out var nextHp) || nextHp < 0 || nextHp > hpMax)
                    return CharacterSheetMutationResult.Refuse("invalid_hp", $"hp/current must be an integer in 0..{hpMax}", state);
                hpCurrent = nextHp;
                applied++;
            }
            else if (path == "/unspentPoints")
            {
                if (!TryInt(value, out var nextUnspent) || nextUnspent < 0)
                    return CharacterSheetMutationResult.Refuse("invalid_points", "unspentPoints must be a non-negative integer", state);
                unspent = nextUnspent;
                applied++;
            }
            else if (path == "/hp/max")
            {
                return CharacterSheetMutationResult.Refuse("derived_field_immutable", "hp/max is derived from Vigor and cannot be set directly", state);
            }
            else if (path == "/conditions")
            {
                if (value is not JsonArray conditions || conditions.Count != 0)
                    return CharacterSheetMutationResult.Refuse("unsupported_sheet_change",
                        "canonical absolute sheet has no relative conditions track", state);
                // Empty conditions change is a canonical no-op.
            }
            else if (path.StartsWith("/scores/", StringComparison.Ordinal))
            {
                var id = path["/scores/".Length..];
                if (!CharacterAttributeIds.IsKnown(id))
                    return CharacterSheetMutationResult.Refuse("unknown_attribute", $"unknown attribute '{id}'", state);
                if (!TryInt(value, out var nextScore))
                    return CharacterSheetMutationResult.Refuse("invalid_score", $"score for '{id}' must be an integer", state);
                scores[id] = nextScore;
                var oldMax = hpMax;
                hpMax = rules.MaxHp(scores.TryGetValue("Vigor", out var vigor) ? vigor : rules.BaseScore);
                hpCurrent += Math.Max(0, hpMax - oldMax);
                applied++;
            }
            else
            {
                return CharacterSheetMutationResult.Refuse("unsupported_sheet_change", $"unsupported sheet change path '{path}'", state);
            }
        }
        if (applied == 0) return CharacterSheetMutationResult.Accept(state);
        return CharacterSheetMutationResult.Accept(new CharacterAttributeState
        {
            InstanceId = state.InstanceId,
            Scores = scores,
            UnspentPoints = unspent,
            HpCurrent = hpCurrent,
            HpMax = hpMax,
            Revision = state.Revision + 1,
        });
    }
}
