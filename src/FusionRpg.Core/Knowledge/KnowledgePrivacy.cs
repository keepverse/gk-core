using System.Globalization;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Knowledge;

/// <summary>
/// Knowledge privacy boundary helpers from snapshot <c>ext/knowledge-privacy.ts</c>
/// (W8 T8.2g-1, U3): literal private values are guarded at each boundary as a final
/// safety check, not permission to read another holder's history. Stream prefix carry
/// keeps a partial private term from leaking across transport chunks.
/// </summary>
public static class KnowledgePrivacyTools
{
    public static IReadOnlyList<string> PrivateTerms(KnowledgeState state, string? viewer = null)
    {
        var allowed = !string.IsNullOrEmpty(viewer)
            ? KnowledgeCore.HolderKnowledge(state, viewer!, "actor").Facts
            : KnowledgeCore.HolderKnowledge(state, "pc", "player").Facts;
        var visible = new HashSet<string?>(allowed.Select(f => f.Text));
        var denied = state.Definitions.Where(d => d.Secret == true && !string.IsNullOrEmpty(d.Text) && !visible.Contains(d.Text));
        var terms = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var d in denied)
        {
            var candidates = new[]
            {
                d.Text.Trim(),
                (d.Id.Contains('.') || d.Id.Length >= 8) ? d.Id : "",
            };
            foreach (var term in candidates.Where(t => t.Length > 0))
                if (seen.Add(term)) terms.Add(term);
        }
        return terms.OrderByDescending(t => t.Length).ToList();
    }

    public static string VisibleKnowledgeText(IReadOnlyList<KnowledgeFactView> facts) =>
        string.Join(" · ", facts
            .Where(f => !string.IsNullOrEmpty(f.Text))
            .Select(f => $"{f.Stance} ({f.Via}) {Regex.Replace(f.Text!.Normalize(System.Text.NormalizationForm.FormC), @"\s+", " ").Trim()}"));

    public static KnowledgePrivacyEngine? KnowledgePrivacy(KnowledgeState state, string? viewer = null)
    {
        var denied = PrivateTerms(state, viewer);
        return denied.Count > 0 ? new KnowledgePrivacyEngine(denied) : null;
    }
}

public sealed class KnowledgePrivacyEngine
{
    readonly Regex _pattern;
    readonly List<string> _lower;
    string _pending = "";

    public KnowledgePrivacyEngine(IReadOnlyList<string> terms)
    {
        if (terms.Count == 0 || terms.Any(string.IsNullOrEmpty))
            throw new ArgumentException("Empty private term", nameof(terms));
        var normalized = terms.Select(t => t.Normalize(System.Text.NormalizationForm.FormC)).ToList();
        _pattern = new Regex(string.Join("|", normalized.Select(EscapeRegex)), RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        _lower = normalized.Select(t => t.ToLowerInvariant()).ToList();
    }

    static string EscapeRegex(string value) => Regex.Escape(value);

    public string Redact(string text) =>
        _pattern.Replace(text.Normalize(System.Text.NormalizationForm.FormC), "[…]");

    /// <summary>Project strings through redaction across JSON-like values (objects/arrays/scalars).</summary>
    public System.Text.Json.Nodes.JsonNode? Project(System.Text.Json.Nodes.JsonNode? value)
    {
        switch (value)
        {
            case null:
                return null;
            case System.Text.Json.Nodes.JsonValue v when v.TryGetValue<string>(out var s):
                return System.Text.Json.Nodes.JsonValue.Create(Redact(s));
            case System.Text.Json.Nodes.JsonArray array:
                {
                    var output = new System.Text.Json.Nodes.JsonArray();
                    foreach (var item in array) output.Add(Project(item));
                    return output;
                }
            case System.Text.Json.Nodes.JsonObject obj:
                {
                    var output = new System.Text.Json.Nodes.JsonObject();
                    foreach (var pair in obj)
                    {
                        var key = Redact(pair.Key);
                        output[key] = Project(pair.Value);
                    }
                    return output;
                }
            default:
                return System.Text.Json.Nodes.JsonNode.Parse(value.ToJsonString());
        }
    }

    /// <summary>Streaming push: redact combined pending+chunk and keep a suffix matching any term prefix.</summary>
    public string Push(string chunk)
    {
        var value = Redact(_pending + chunk);
        var lower = value.ToLowerInvariant();
        var keep = 0;
        foreach (var word in _lower)
        {
            for (var size = Math.Min(word.Length - 1, lower.Length); size > keep; size--)
            {
                if (lower.EndsWith(word[..size], StringComparison.Ordinal))
                {
                    keep = size;
                    break;
                }
            }
        }
        _pending = value[(value.Length - keep)..];
        return value[..(value.Length - keep)];
    }

    public string Flush()
    {
        var text = _pending;
        _pending = "";
        return text;
    }
}
