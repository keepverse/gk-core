namespace FusionRpg.Core.Emotion;

/// <summary>
/// Pure ledger → live emotions derivation (snapshot <c>derive.ts</c>). Two
/// thresholds: <see cref="SumFloor"/> drops dead emotions, <see cref="Prune"/> hides
/// weak ones from projection while they still weigh on mood.
/// </summary>
public static class AffectDerive
{
    public const double SumFloor = 0.02;
    public const double Prune = 0.1;
    public const long MaxTagsPerTurn = 6;
    public const long TurnsPerDay = 12;

    static readonly IReadOnlyDictionary<string, double> RelWeight = new Dictionary<string, double>
    {
        ["lo"] = 0.25, ["mid"] = 0.55, ["hi"] = 0.9,
    };
    static readonly IReadOnlyDictionary<string, double> UnexpWeight = new Dictionary<string, double>
    {
        ["no"] = 0, ["maybe"] = 0.5, ["yes"] = 1,
    };
    static readonly IReadOnlyDictionary<string, double> AgencyWeight = new Dictionary<string, double>
    {
        ["other"] = 1.0, ["world"] = 0.85, ["self"] = 0.7,
    };

    public static double BirthIntensity(
        string kind,
        string? rel = null,
        string? unexp = null,
        string? agency = null,
        double? k = null,
        double? norm = null)
    {
        var spec = AffectTaxonomy.Spec(kind);
        var wRel = RelWeight[rel ?? "mid"];
        var wUnexp = UnexpWeight[unexp ?? "maybe"];
        var wAgency = AgencyWeight[agency ?? "other"];
        var normClamped = Math.Clamp(norm ?? 1, 0, 1.3);
        return Math.Clamp((k ?? 1) * spec.Baseline * wRel * (0.45 + 0.55 * wUnexp) * wAgency * normClamped, 0, 1);
    }

    public static TemperamentSpec TemperamentOf(string? name) =>
        name is not null && AffectTaxonomy.TemperamentMap.TryGetValue(name, out var spec)
            ? spec
            : AffectTaxonomy.TemperamentMap[AffectTaxonomy.DefaultTemperament];

    public static AffectEvent CreateEvent(
        string holder,
        string kind,
        AffectAbout about,
        long at,
        AffectCause? cause = null,
        bool standing = false,
        string source = "rule",
        string? rel = null,
        string? unexp = null,
        string? agency = null,
        double? k = null,
        double? birth = null,
        string? id = null)
    {
        var spec = AffectTaxonomy.Spec(kind);
        var aspect = about.Aspect ?? "-";
        var eventId = id ?? (standing
            ? $"sim:{holder}:{kind}:{about.Id}:{aspect}"
            : $"tag:{holder}:{at}:{kind}:{about.Id}:{aspect}");
        return new AffectEvent(
            eventId,
            holder,
            kind,
            about,
            cause ?? new AffectCause(AffectCause.State, null),
            birth ?? BirthIntensity(kind, rel, unexp, agency, k),
            spec.HalfLife,
            at,
            standing,
            source,
            rel ?? "mid",
            unexp ?? "maybe",
            agency ?? "other");
    }

    /// <summary>
    /// Ledger + turn → live emotions. Pure: standing sim rows are rebuilt by the
    /// caller each read and never stored. Duplicate ids keep the newest/strongest row,
    /// so resending a delta never doubles. Order of first occurrence is preserved
    /// (JS Map semantics).
    /// </summary>
    public static AffectState Derive(
        string holder,
        long turn,
        IReadOnlyList<AffectEvent>? sim = null,
        IReadOnlyList<AffectEvent>? ledger = null,
        double? sumFloor = null,
        double? decayScale = null)
    {
        var floor = sumFloor ?? SumFloor;
        var scale = decayScale ?? 1;
        var keys = new List<string>();
        var kept = new Dictionary<string, AffectEvent>(StringComparer.Ordinal);
        long malformed = 0;

        void Consider(AffectEvent e)
        {
            if (e.Holder != holder) return;
            if (!double.IsFinite(e.At)) { malformed++; return; }
            if (e.At > turn) return;
            if (!kept.TryGetValue(e.Id, out var previous))
            {
                keys.Add(e.Id);
                kept[e.Id] = e;
                return;
            }
            if (e.At > previous.At
                || (e.At == previous.At
                    && (e.Birth > previous.Birth
                        || (e.Birth == previous.Birth
                            && string.CompareOrdinal(e.Cause.Ref ?? "", previous.Cause.Ref ?? "") < 0))))
            {
                kept[e.Id] = e;
            }
        }

        if (sim is not null) foreach (var e in sim) Consider(e);
        if (ledger is not null) foreach (var e in ledger) Consider(e);

        // Tags have no aspect; a bare echo of a standing signal must not take another
        // HUD slot while staying in history to outlast the signal.
        var standingPairs = new HashSet<string>(StringComparer.Ordinal);
        string Pair(AffectEvent e) => $"{e.Kind}|{e.About.Kind}|{e.About.Id}";
        foreach (var key in keys)
        {
            var e = kept[key];
            if (e.Standing && e.Source == "rule" && e.Birth >= floor && e.At == turn)
                standingPairs.Add(Pair(e));
        }

        var emotions = new List<LiveEmotion>();
        foreach (var key in keys)
        {
            var e = kept[key];
            if (e.Source == "tag" && e.About.Aspect is null && standingPairs.Contains(Pair(e))) continue;
            var i = e.Birth * Math.Pow(2, -(double)(turn - e.At) / (e.HalfLife * scale));
            if (i < floor) continue;
            emotions.Add(new LiveEmotion(e, i));
        }

        var sorted = emotions
            .OrderByDescending(e => e.I)
            .ThenBy(e => e.Event.Kind, StringComparer.InvariantCulture)
            .ThenBy(e => e.Event.About.Id, StringComparer.InvariantCulture)
            .ToList();
        return new AffectState(holder, turn, sorted, malformed);
    }

    /// <summary>Append delta rows, skipping ids already in the ledger. Re-applying is a no-op.</summary>
    public static IReadOnlyList<AffectEvent> AppendDelta(IReadOnlyList<AffectEvent> ledger, IReadOnlyList<AffectEvent> delta)
    {
        var seen = new HashSet<string>(ledger.Select(e => e.Id), StringComparer.Ordinal);
        var output = new List<AffectEvent>(ledger);
        output.AddRange(delta.Where(e => !seen.Contains(e.Id)));
        return output;
    }

    /// <summary>Cut the ledger at a turn (rewind path: later events must not affect earlier turns).</summary>
    public static IReadOnlyList<AffectEvent> LedgerThrough(IReadOnlyList<AffectEvent> ledger, long turn) =>
        ledger.Where(e => e.At <= turn).ToList();

    /// <summary>Story day → turn for deed and obligation ages; JS Math.round semantics.</summary>
    public static long DayToTurn(double day) => (long)Math.Floor(day * TurnsPerDay + 0.5);
}
