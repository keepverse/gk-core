using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Emotion;

public sealed record PressProfile(
    double? Food = null,
    double? Violence = null,
    double? Disease = null,
    double? Unrest = null,
    double? Trade = null,
    double? Weather = null,
    double? Extraction = null,
    double? Passage = null,
    double? Ruin = null);

public sealed record DeedLike(
    string EventId,
    string Kind,
    string By,
    string Toward,
    double Weight,
    double? Day = null,
    double? AtMinute = null,
    IReadOnlyList<string>? WitnessIds = null,
    DeedReport? Report = null,
    string? Visibility = null);

public sealed record DeedReport(string FactSource, string FactId);

public sealed record ObligationLike(
    string Id,
    string Kind,
    string FromId,
    string ToId,
    string Status,
    double? DueDay = null);

public sealed record StatBarLike(string? Name, double? Value, double? Max = null);

public sealed record BondLike(string A, string B, double Bond, double Trust, double Grudge);

public sealed record KnowledgeEntryLike(
    string HolderId,
    string FactId,
    string? FactSource,
    string Stance,
    object? Ripening = null,
    double? ToldAtMinute = null,
    string? Via = null,
    string? FromHolderId = null,
    double? AtMinute = null);

public sealed record KnowledgeFactLike(string Id, string? Source, bool? Secret, string? Person);

/// <summary>
/// Sim-source appraisals (snapshot <c>sources.ts</c>): every function is pure and rebuilt
/// on each read. Press/body/weather/bond/knowledge are "standing" levels (fixed id,
/// regenerated each turn without accumulating); deeds and overdue obligations are events.
/// </summary>
public static class AffectSources
{
    static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));

    static double JsRound(double v) => Math.Floor(v + 0.5);

    /// <summary>Only the NPC namespace is optional; accent/punctuation stripping would merge names.</summary>
    public static string FoldHolder(string value)
    {
        var s = value.Normalize(NormalizationForm.FormC).Trim().ToLowerInvariant();
        return s.StartsWith("npc:", StringComparison.Ordinal) ? s[4..] : s;
    }

    static bool IsTruthy(object? value) => value switch
    {
        null => false,
        bool b => b,
        string s => s.Length > 0,
        double d => double.IsFinite(d) && d != 0,
        int i => i != 0,
        long l => l != 0,
        _ => true,
    };

    public static bool SameHolder(string a, string b, IReadOnlyList<string>? aliases = null)
    {
        var key = FoldHolder(a);
        if (key.Length == 0) return false;
        if (key == FoldHolder(b)) return true;
        if (aliases is null) return false;
        foreach (var alias in aliases)
            if (FoldHolder(alias) == key) return true;
        return false;
    }

    static string RelOf(double weight) => weight >= 0.66 ? "hi" : weight >= 0.33 ? "mid" : "lo";

    static string PepKey(string? source, string id) => $"{source}\u0001{id}";

    static string? LabelOf(IReadOnlyDictionary<string, string>? labels, string id) =>
        labels is not null && labels.TryGetValue(id, out var label) ? label : null;

    // ── Press ────────────────────────────────────────────────────────────────

    static readonly (Func<PressProfile, double?> Channel, string Name, string Kind, string Goal, string Aspect, double? Scale)[] PressRules =
    {
        (p => p.Food, "food", "worry", "food", "granary", null),
        (p => p.Violence, "violence", "fear", "safety", "blades", null),
        (p => p.Disease, "disease", "worry", "health", "fever", null),
        (p => p.Unrest, "unrest", "worry", "order", "crowd", null),
        (p => p.Passage, "passage", "worry", "travel", "road", null),
        (p => p.Weather, "weather", "worry", "food", "sky", 0.7),
        (p => p.Ruin, "ruin", "distress", "home", "rubble", null),
    };

    public static IReadOnlyList<AffectEvent> PressAppraisals(
        string holder,
        long turn,
        string placeId,
        string placeLabel,
        PressProfile? press,
        IReadOnlyDictionary<string, double>? goals = null,
        (string Id, string Label)? extractor = null,
        bool present = false,
        string? temperament = null)
    {
        if (!present) return Array.Empty<AffectEvent>();
        var k = AffectDerive.TemperamentOf(temperament).K;
        var output = new List<AffectEvent>();

        double Goal(string key)
        {
            if (goals is null || !goals.TryGetValue(key, out var raw)) return 0;
            return Clamp(raw, 0, 1);
        }

        AffectAbout About(string aspect) => new(AffectAbout.Place, placeId, placeLabel, aspect);

        foreach (var rule in PressRules)
        {
            var value = press is null ? 0 : rule.Channel(press) ?? 0;
            if (value < 300) continue;
            var weight = Goal(rule.Goal) * (rule.Scale ?? 1);
            if (weight < 0.2) continue;
            output.Add(AffectDerive.CreateEvent(
                holder, rule.Kind, About(rule.Aspect), turn,
                cause: new AffectCause(AffectCause.State, $"press:{placeId}:{rule.Name}"),
                standing: true,
                rel: RelOf(weight),
                unexp: "maybe",
                agency: "world",
                k: k));
        }

        var trade = press?.Trade ?? 0;
        if (trade >= 300 && Goal("wealth") >= 0.33)
        {
            output.Add(AffectDerive.CreateEvent(
                holder, trade >= 600 ? "hope" : "worry", About("prices"), turn,
                cause: new AffectCause(AffectCause.State, $"press:{placeId}:trade"),
                standing: true,
                rel: RelOf(Goal("wealth")),
                unexp: "maybe",
                agency: "world",
                k: k));
        }

        if ((press?.Extraction ?? 0) >= 300 && extractor is not null)
        {
            output.Add(AffectDerive.CreateEvent(
                holder, "resentment",
                new AffectAbout(AffectAbout.Group, extractor.Value.Id, extractor.Value.Label, "tithe"), turn,
                cause: new AffectCause(AffectCause.State, $"press:{placeId}:extraction"),
                standing: true,
                rel: RelOf(Goal("wealth")),
                unexp: "no",
                agency: "other",
                k: k));
        }
        return output;
    }

    // ── Deeds ───────────────────────────────────────────────────────────────

    public static IReadOnlyList<AffectEvent> DeedAppraisals(
        string holder,
        long turn,
        IReadOnlyList<DeedLike>? deeds = null,
        IReadOnlyList<string>? aliases = null,
        IReadOnlyList<KnowledgeEntryLike>? knowledgeEntries = null,
        IReadOnlyList<KnowledgeFactLike>? knowledgeDefinitions = null,
        double? nowMinute = null,
        IReadOnlyDictionary<string, string>? labels = null,
        bool includeWitness = false,
        bool publicOnly = true,
        string? temperament = null)
    {
        var k = AffectDerive.TemperamentOf(temperament).K;
        var output = new List<AffectEvent>();
        var aliasList = aliases ?? Array.Empty<string>();

        var reports = new Dictionary<string, double>(StringComparer.Ordinal);
        if (knowledgeEntries is not null && knowledgeDefinitions is not null && deeds is not null && deeds.Any(d => d.Report is not null))
        {
            var publishable = new HashSet<string>(
                knowledgeDefinitions.Where(d => d.Secret != true && !string.IsNullOrEmpty(d.Source))
                    .Select(d => PepKey(d.Source, d.Id)), StringComparer.Ordinal);
            var settled = new HashSet<string>(StringComparer.Ordinal);
            foreach (var entry in knowledgeEntries)
            {
                if (IsTruthy(entry.Ripening)) continue;
                if (!SameHolder(entry.HolderId, holder, aliasList)) continue;
                var reference = PepKey(entry.FactSource, entry.FactId);
                if (!publishable.Contains(reference)) continue;
                var received = entry.ToldAtMinute ?? entry.AtMinute;
                if (received is not null && (!double.IsFinite(received.Value) || received.Value > (nowMinute ?? turn * 1440.0 / AffectDerive.TurnsPerDay))) continue;
                if (entry.Stance is "denies" or "knows") settled.Add(reference);
                if (string.IsNullOrEmpty(entry.FromHolderId) || entry.Stance != "believes" || received is null
                    || (entry.Via != "reported" && entry.Via != "heard")) continue;
                reports[reference] = reports.TryGetValue(reference, out var prev) ? Math.Min(received.Value, prev) : received.Value;
            }
            foreach (var reference in settled) reports.Remove(reference);
        }

        foreach (var deed in deeds ?? Array.Empty<DeedLike>())
        {
            if (!double.IsFinite(deed.Weight) || deed.Weight == 0) continue;
            var at = deed.AtMinute is double am && double.IsFinite(am)
                ? (long)Math.Floor(am * AffectDerive.TurnsPerDay / 1440)
                : deed.Day is double day && double.IsFinite(day) ? AffectDerive.DayToTurn(day) : turn;
            if (at > turn || (nowMinute is not null && deed.AtMinute is not null && deed.AtMinute > nowMinute)) continue;
            var by = new AffectAbout(AffectAbout.Person, deed.By, LabelOf(labels, deed.By) ?? deed.By);

            if (SameHolder(deed.Toward, holder, aliasList))
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, deed.Weight > 0 ? "gratitude" : "anger", by, at,
                    cause: new AffectCause(AffectCause.Act, $"deed:{deed.EventId}"),
                    rel: RelOf(Math.Abs(deed.Weight) / 25),
                    unexp: "no",
                    agency: "other",
                    k: k));
                continue;
            }

            if (SameHolder(deed.By, holder, aliasList)) continue;
            if (publicOnly && deed.Visibility != "public") continue;
            var isWitness = (deed.WitnessIds ?? Array.Empty<string>()).Any(w => SameHolder(w, holder, aliasList));
            if (!isWitness)
            {
                if (deed.Report is null || deed.Visibility != "public") continue;
                if (!reports.TryGetValue(PepKey(deed.Report.FactSource, deed.Report.FactId), out var heard)) continue;
                if (heard < (deed.AtMinute ?? at * 1440.0 / AffectDerive.TurnsPerDay)) continue;
                output.Add(AffectDerive.CreateEvent(
                    holder, deed.Weight > 0 ? "hope" : "worry",
                    by with { Aspect = "rumor" },
                    (long)Math.Floor(heard * AffectDerive.TurnsPerDay / 1440),
                    rel: "lo",
                    unexp: "no",
                    agency: "other",
                    k: k,
                    cause: new AffectCause(AffectCause.Thought, $"deed:report:{deed.EventId}")));
                continue;
            }
            if (!includeWitness) continue;
            output.Add(AffectDerive.CreateEvent(
                holder, deed.Weight > 0 ? "admiration" : "disliking",
                by with { Aspect = "conduct" }, at,
                rel: "lo",
                unexp: "no",
                agency: "other",
                k: k,
                cause: new AffectCause(AffectCause.Act, $"deed:{deed.EventId}")));
        }
        return output;
    }

    // ── Obligations ─────────────────────────────────────────────────────────

    public static IReadOnlyList<AffectEvent> ObligationAppraisals(
        string holder,
        long turn,
        double day,
        IReadOnlyList<ObligationLike>? obligations = null,
        IReadOnlyList<string>? aliases = null,
        IReadOnlyDictionary<string, string>? labels = null,
        string? temperament = null)
    {
        var k = AffectDerive.TemperamentOf(temperament).K;
        var output = new List<AffectEvent>();
        var aliasList = aliases ?? Array.Empty<string>();

        foreach (var obligation in obligations ?? Array.Empty<ObligationLike>())
        {
            // obligationStatus() returns "expired" for open overdue obligations; accepting
            // only "open" would miss every late obligation (blueprint audit EM01.1).
            if (obligation.DueDay is null) continue;
            if (obligation.Status is not ("open" or "expired")) continue;
            if (day - obligation.DueDay.Value <= 0) continue;
            var at = AffectDerive.DayToTurn(obligation.DueDay.Value + 1);
            var isDebtor = SameHolder(obligation.FromId, holder, aliasList);
            var isPromisee = SameHolder(obligation.ToId, holder, aliasList);
            if (!isDebtor && !isPromisee) continue;
            var other = isDebtor ? obligation.ToId : obligation.FromId;
            var about = new AffectAbout(AffectAbout.Person, other, LabelOf(labels, other) ?? other, "promise");
            if (isDebtor)
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, "worry", about, at,
                    cause: new AffectCause(AffectCause.State, $"obligation:{obligation.Id}"),
                    rel: "mid", unexp: "no", agency: "self", k: k));
            }
            else
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, "disappointment", about, at,
                    cause: new AffectCause(AffectCause.EventKind, $"obligation:{obligation.Id}"),
                    rel: "mid", unexp: "no", agency: "other", k: k));
            }
        }
        return output;
    }

    // ── Body / weather / bonds / knowledge (standing) ────────────────────────

    public static string AffectStatKey(string? name) =>
        name is null ? "" : name.Trim().Normalize(NormalizationForm.FormC).ToLowerInvariant();

    public static IReadOnlyList<string> AffectStatNames(System.Text.Json.Nodes.JsonNode? raw)
    {
        if (raw is not System.Text.Json.Nodes.JsonArray array) return Array.Empty<string>();
        var seen = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in array)
        {
            if (item is not System.Text.Json.Nodes.JsonValue v || !v.TryGetValue<string>(out var name)) continue;
            var key = AffectStatKey(name);
            if (key.Length > 0 && !seen.ContainsKey(key))
                seen[key] = name.Trim().Normalize(NormalizationForm.FormC);
        }
        return seen.Values.ToList();
    }

    public static IReadOnlyList<AffectEvent> BodyAppraisals(
        string holder,
        long turn,
        IReadOnlyList<StatBarLike>? stats = null,
        IReadOnlyList<string>? highIsBad = null,
        double threshold = 0.3,
        string? temperament = null)
    {
        var k = AffectDerive.TemperamentOf(temperament).K;
        var output = new List<AffectEvent>();
        var inverted = new HashSet<string>((highIsBad ?? Array.Empty<string>()).Select(AffectStatKey), StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var stat in stats ?? Array.Empty<StatBarLike>())
        {
            if (stat is null || stat.Value is null || !double.IsFinite(stat.Value.Value)) continue;
            var max = stat.Max ?? 100;
            if (!double.IsFinite(max) || max <= 0) continue;
            var key = AffectStatKey(stat.Name);
            if (!seen.Add(key)) continue;
            var label = key.Length > 0 ? stat.Name!.Trim() : "body";
            var ratio = Clamp((inverted.Contains(key) ? max - stat.Value.Value : stat.Value.Value) / max, 0, 1);
            if (ratio >= threshold) continue;
            var severe = ratio < threshold / 2;
            output.Add(AffectDerive.CreateEvent(
                holder,
                severe ? "distress" : "worry",
                new AffectAbout(AffectAbout.Self, holder, label, "body"),
                turn,
                cause: new AffectCause(AffectCause.State, $"stat:{label}"),
                standing: true,
                rel: severe ? "hi" : "mid",
                unexp: "no",
                agency: "world",
                k: k,
                id: $"sim:{holder}:stat:{key}"));
        }
        return output;
    }

    static readonly HashSet<string> HarshWeather = new(StringComparer.Ordinal) { "storm", "blizzard", "hail", "sandstorm", "heat_wave" };
    static readonly HashSet<string> BadWeather = new(StringComparer.Ordinal) { "heavy_rain", "rain", "snow", "fog", "wind", "overcast" };

    public static IReadOnlyList<AffectEvent> WeatherAppraisals(
        string holder,
        long turn,
        string? weatherType,
        string? temperament = null)
    {
        if (string.IsNullOrEmpty(weatherType)) return Array.Empty<AffectEvent>();
        var type = weatherType.ToLowerInvariant();
        var harsh = HarshWeather.Contains(type);
        if (!harsh && !BadWeather.Contains(type)) return Array.Empty<AffectEvent>();
        return new[]
        {
            AffectDerive.CreateEvent(
                holder,
                harsh ? "distress" : "worry",
                new AffectAbout(AffectAbout.Place, "weather", "the weather", type),
                turn,
                cause: new AffectCause(AffectCause.State, $"weather:{type}"),
                standing: true,
                rel: harsh ? "hi" : "lo",
                unexp: "no",
                agency: "world",
                k: AffectDerive.TemperamentOf(temperament).K),
        };
    }

    public static IReadOnlyList<AffectEvent> BondAppraisals(
        string holder,
        long turn,
        IReadOnlyList<BondLike>? bonds = null,
        IReadOnlyList<string>? aliases = null,
        IReadOnlyDictionary<string, string>? labels = null,
        string? temperament = null)
    {
        var aliasesList = aliases ?? Array.Empty<string>();
        var k = AffectDerive.TemperamentOf(temperament).K;
        var output = new List<AffectEvent>();
        foreach (var bond in bonds ?? Array.Empty<BondLike>())
        {
            var isA = SameHolder(bond.A, holder, aliasesList);
            var isB = SameHolder(bond.B, holder, aliasesList);
            if (!isA && !isB) continue;
            var otherId = isA ? bond.B : bond.A;
            var other = new AffectAbout(AffectAbout.Person, otherId, LabelOf(labels, otherId) ?? otherId);
            if (bond.Bond >= 50)
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, "love", other, turn,
                    cause: new AffectCause(AffectCause.State, $"bond:{otherId}"),
                    standing: true, rel: "hi", unexp: "no", agency: "self", k: k));
            }
            else if (bond.Bond >= 20)
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, "liking", other, turn,
                    cause: new AffectCause(AffectCause.State, $"bond:{otherId}"),
                    standing: true, rel: "mid", unexp: "no", agency: "self", k: k));
            }
            else if (bond.Bond <= -50 || bond.Grudge >= 40)
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, bond.Bond <= -80 ? "hate" : "resentment", other, turn,
                    cause: new AffectCause(AffectCause.State, $"bond:{otherId}"),
                    standing: true, rel: "hi", unexp: "no", agency: "other", k: k));
            }
            if (bond.Trust <= -20)
            {
                output.Add(AffectDerive.CreateEvent(
                    holder, "disliking", other, turn,
                    cause: new AffectCause(AffectCause.State, $"trust:{otherId}"),
                    standing: true, rel: "mid", unexp: "no", agency: "other", k: k));
            }
        }
        return output;
    }

    public static IReadOnlyList<AffectEvent> KnowledgeAppraisals(
        string holder,
        long turn,
        IReadOnlyList<KnowledgeEntryLike>? entries = null,
        IReadOnlyList<KnowledgeFactLike>? definitions = null,
        IReadOnlyList<string>? aliases = null,
        IReadOnlyDictionary<string, string>? labels = null,
        string? temperament = null,
        double? nowMinute = null,
        long limit = 2)
    {
        var aliasList = aliases ?? Array.Empty<string>();
        var k = AffectDerive.TemperamentOf(temperament).K;
        var facts = new Dictionary<string, List<KnowledgeFactLike>>(StringComparer.Ordinal);
        foreach (var definition in definitions ?? Array.Empty<KnowledgeFactLike>())
        {
            if (!facts.TryGetValue(definition.Id, out var group))
            {
                group = new List<KnowledgeFactLike>();
                facts[definition.Id] = group;
            }
            group.Add(definition);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var output = new List<AffectEvent>();
        foreach (var entry in entries ?? Array.Empty<KnowledgeEntryLike>())
        {
            if (!SameHolder(entry.HolderId, holder, aliasList)) continue;
            if (entry.Stance is not ("knows" or "believes" or "suspects")) continue;
            var when = entry.ToldAtMinute ?? entry.AtMinute;
            var ripeningOn = IsTruthy(entry.Ripening);
            if (ripeningOn || (when is not null && (!double.IsFinite(when.Value)
                || (nowMinute is not null ? when.Value > nowMinute : Math.Floor(when.Value * AffectDerive.TurnsPerDay / 1440) > turn)))) continue;
            var candidates = facts.TryGetValue(entry.FactId, out var group2) ? group2 : new List<KnowledgeFactLike>();
            var matches = !string.IsNullOrEmpty(entry.FactSource)
                ? candidates.Where(d => d.Source == entry.FactSource).ToList()
                : candidates;
            if (matches.Count != 1) continue;
            var fact = matches[0];
            if (fact.Secret != true) continue;
            var reference = string.IsNullOrEmpty(fact.Source) ? fact.Id : $"{fact.Source}:{fact.Id}";
            var key = !string.IsNullOrEmpty(fact.Person) ? $"secret:{fact.Person}" : $"secret:{reference}";
            if (!seen.Add(key)) continue;
            var about = !string.IsNullOrEmpty(fact.Person)
                ? new AffectAbout(AffectAbout.Person, fact.Person!, LabelOf(labels, fact.Person!) ?? fact.Person!, "secret")
                : new AffectAbout(AffectAbout.Self, holder, "a secret", "secret");
            output.Add(AffectDerive.CreateEvent(
                holder, "worry", about, turn,
                cause: new AffectCause(AffectCause.Thought, $"fact:{reference}"),
                standing: true, rel: "lo", unexp: "no", agency: "self", k: k));
            if (output.Count >= limit) break;
        }
        return output;
    }
}
