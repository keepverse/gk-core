using System.Globalization;

namespace FusionRpg.Core.Emotion;

/// <summary>
/// Project state to enums and prompt blocks (snapshot <c>project.ts</c>). Blocks
/// carry no model prose: every field is an enum or a reference.
/// </summary>
public static class AffectProject
{
    public const int MaxShow = 3;
    const double S = 0.8;
    const double W0 = 0.8;
    static readonly double Sqrt3 = Math.Sqrt(3);

    static double Round2(double v) => Math.Floor(v * 100 + 0.5) / 100;

    /// <summary>Intensity → tier. <paramref name="previous"/> holds the previous turn's tier so labels do not flicker.</summary>
    public static string TierOf(double i, string? previous = null)
    {
        if (i >= 0.7) return "overwhelming";
        var strongThreshold = previous is "strong" or "overwhelming" ? 0.32 : 0.35;
        if (i >= strongThreshold) return "strong";
        if (i >= AffectDerive.Prune) return "clear";
        return "none";
    }

    public static string OctantOf(double p, double a, double d)
    {
        static bool Pos(double v) => v > 0;
        if (Pos(p) && Pos(a) && Pos(d)) return "exuberant";
        if (Pos(p) && Pos(a) && !Pos(d)) return "dependent";
        if (Pos(p) && !Pos(a) && Pos(d)) return "relaxed";
        if (Pos(p) && !Pos(a) && !Pos(d)) return "docile";
        if (!Pos(p) && !Pos(a) && !Pos(d)) return "bored";
        if (!Pos(p) && !Pos(a) && Pos(d)) return "disdainful";
        if (!Pos(p) && Pos(a) && !Pos(d)) return "anxious";
        return "hostile";
    }

    public static MoodVector MoodOf(AffectState state, string? temperament)
    {
        var bass = AffectDerive.TemperamentOf(temperament);
        double s0 = 0, s1 = 0, s2 = 0;
        foreach (var emotion in state.Emotions)
        {
            var pad = AffectTaxonomy.Spec(emotion.Event.Kind);
            s0 += pad.PadP * emotion.I;
            s1 += pad.PadA * emotion.I;
            s2 += pad.PadD * emotion.I;
        }
        var m0 = Math.Tanh((s0 + bass.PadP * W0) / S);
        var m1 = Math.Tanh((s1 + bass.PadA * W0) / S);
        var m2 = Math.Tanh((s2 + bass.PadD * W0) / S);
        var f0 = Math.Tanh((bass.PadP * W0) / S);
        var f1 = Math.Tanh((bass.PadA * W0) / S);
        var f2 = Math.Tanh((bass.PadD * W0) / S);
        // Strength measures deviation from the temperament base: sitting still is flat.
        var deviation = Math.Sqrt((m0 - f0) * (m0 - f0) + (m1 - f1) * (m1 - f1) + (m2 - f2) * (m2 - f2)) / Sqrt3;
        var strength = deviation < 0.1 ? "flat"
            : deviation < 1.0 / 3 ? "slightly"
            : deviation < 2.0 / 3 ? "moderate"
            : "fully";
        return new MoodVector(
            Round2(m0),
            Round2(m1),
            Round2(m2),
            strength == "flat" ? "flat" : OctantOf(m0, m1, m2),
            strength);
    }

    public static AffectPacket Project(
        AffectState state,
        string who,
        string? temperament = null,
        string guard = "guarded",
        long? max = null,
        IReadOnlyList<string>? candidates = null,
        string block = "terse")
    {
        var limit = max ?? MaxShow;
        var visibleFactor = 1 - 0.7 * (guard switch { "open" => 0, "guarded" => 0.5, "masked" => 1, _ => 0.5 });
        var alive = state.Emotions.Where(e => e.I >= AffectDerive.Prune).ToList();

        var emotions = new List<ShownEmotion>();
        foreach (var emotion in alive.Take((int)Math.Max(0, limit)))
        {
            var e = emotion.Event;
            // Previous turn's tier from the same decay formula — threshold hysteresis needs no stored state.
            var before = e.Birth * Math.Pow(2, -(double)(state.Turn - 1 - e.At) / e.HalfLife);
            var tier = TierOf(emotion.I, TierOf(before));
            emotions.Add(new ShownEmotion(
                e.Kind,
                tier,
                TierOf(emotion.I * visibleFactor),
                Round2(emotion.I),
                e.About,
                e.Cause.Ref));
        }

        var causeRefs = emotions
            .Select(sh => sh.CauseRef)
            .Where(r => r is not null)
            .Select(r => r!)
            .Distinct(StringComparer.Ordinal)
            .ToList();

        return new AffectPacket(
            who,
            MoodOf(state, temperament),
            guard,
            emotions,
            Math.Max(0, alive.Count - limit),
            causeRefs,
            candidates ?? Array.Empty<string>());
    }

    public static string RenderAffect(AffectPacket packet)
    {
        var lines = new List<string> { $"<affect who=\"{packet.Who}\">" };
        lines.Add(packet.Mood.Strength == "flat"
            ? $"mood: flat  guard: {packet.Guard}"
            : $"mood: {packet.Mood.Octant}, {packet.Mood.Strength}  guard: {packet.Guard}");
        if (packet.Emotions.Count > 0)
        {
            lines.Add("feels: " + string.Join("; ", packet.Emotions.Select(emotion =>
            {
                var about = emotion.About.Aspect is not null
                    ? $"{emotion.About.Label} · {emotion.About.Aspect}"
                    : emotion.About.Label;
                return $"{emotion.Kind}/{emotion.Tier} @{about}";
            })));
        }
        if (packet.Dropped > 0) lines.Add($"(+{packet.Dropped} weaker)");
        AppendCandidates(lines, packet);
        lines.Add("</affect>");
        return string.Join("\n", lines);
    }

    public static string RenderLayered(AffectPacket packet)
    {
        var lines = new List<string> { $"<affect who=\"{packet.Who}\">" };
        lines.Add(packet.Mood.Strength == "flat"
            ? $"state: nothing much  guard: {packet.Guard}"
            : $"state: {packet.Mood.Octant} ({packet.Mood.Strength})  guard: {packet.Guard}");
        if (packet.Emotions.Count > 0)
        {
            var top = packet.Emotions[0];
            var about = top.About.Aspect is not null ? $"{top.About.Label} · {top.About.Aspect}" : top.About.Label;
            lines.Add($"on the surface: {top.Kind} toward {about}, {top.ShownTier}");
            var under = packet.Emotions.Skip(1).Where(emotion => emotion.Kind != top.Kind).ToList();
            if (under.Count > 0)
            {
                lines.Add("underneath: " + string.Join("; ", under.Select(emotion =>
                {
                    var at = emotion.About.Aspect is not null
                        ? $"{emotion.About.Label} · {emotion.About.Aspect}"
                        : emotion.About.Label;
                    return $"{emotion.Kind} toward {at}, {(emotion.I >= 0.35 ? "strong" : "clear")} but held back";
                })));
            }
        }
        AppendCandidates(lines, packet);
        lines.Add("</affect>");
        return string.Join("\n", lines);
    }

    public static string RenderAffectOrEmpty(AffectPacket packet, bool enabled) =>
        enabled ? RenderAffect(packet) : "";

    static void AppendCandidates(List<string> lines, AffectPacket packet)
    {
        if (packet.Candidates.Count == 0) return;
        var kinds = packet.Candidates
            .Select(candidate => candidate.Split('@')[0])
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var first = packet.Candidates[0];
        var at = first.Contains('@') ? first[(first.IndexOf('@') + 1)..].Split(" · ")[0] : "the target";
        lines.Add($"tag kinds (exact spelling): {string.Join(", ", kinds)}");
        lines.Add($"example: [feel:{kinds.FirstOrDefault() ?? "worry"} who=\"@{packet.Who}\" about=\"@{at}\"]");
    }
}
