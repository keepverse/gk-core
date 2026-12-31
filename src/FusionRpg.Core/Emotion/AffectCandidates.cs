namespace FusionRpg.Core.Emotion;

public sealed record AffectCandidate(string Kind, AffectAbout About, string? CauseRef, double Score);

/// <summary>Candidate proposals for the turn (snapshot <c>candidates.ts</c>); model chooses within these.</summary>
public static class AffectCandidates
{
    public static IReadOnlyList<AffectCandidate> Build(
        IReadOnlyList<AffectEvent> sim,
        long limit = 5,
        long maxPerKind = 2)
    {
        var order = new List<string>();
        var best = new Dictionary<string, AffectCandidate>(StringComparer.Ordinal);
        foreach (var e in sim)
        {
            var key = $"{e.Kind}|{e.About.Id}|{e.About.Aspect ?? "-"}";
            if (best.TryGetValue(key, out var previous) && previous.Score >= e.Birth) continue;
            if (!best.ContainsKey(key)) order.Add(key);
            best[key] = new AffectCandidate(e.Kind, e.About, e.Cause.Ref, e.Birth);
        }

        var sorted = order
            .Select(key => best[key])
            .OrderByDescending(c => c.Score)
            .ThenBy(c => c.Kind, StringComparer.InvariantCulture)
            .ThenBy(c => c.About.Id, StringComparer.InvariantCulture)
            .ToList();

        var perKind = new Dictionary<string, long>(StringComparer.Ordinal);
        var output = new List<AffectCandidate>();
        foreach (var candidate in sorted)
        {
            if (output.Count >= limit) break;
            perKind.TryGetValue(candidate.Kind, out var used);
            if (used >= maxPerKind) continue;
            perKind[candidate.Kind] = used + 1;
            output.Add(candidate);
        }
        return output;
    }

    /// <summary><c>anger@Kuen</c>, <c>worry@the gate · granary</c>.</summary>
    public static string Label(AffectCandidate candidate)
    {
        var about = candidate.About.Aspect is not null
            ? $"{candidate.About.Label} · {candidate.About.Aspect}"
            : candidate.About.Label;
        return $"{candidate.Kind}@{about}";
    }

    public static string Line(IReadOnlyList<AffectCandidate> candidates) =>
        string.Join(", ", candidates.Select(Label));
}
