namespace FusionRpg.Core.WorldSim;

public sealed record SituationGoal(string Kind);

public sealed record SituationRoute(
    string Id,
    string Kind,
    string Verb,
    IReadOnlyList<string> Evidence,
    double Difficulty,
    double Threshold);

public sealed class SituationProfile
{
    public string Kind { get; init; } = "";
    public IReadOnlyList<string> Decisions { get; init; } = Array.Empty<string>();
    public IReadOnlyList<SituationRoute> Routes { get; init; } = Array.Empty<SituationRoute>();
    public string SustenanceRule { get; init; } = "byCaptorGoal";
    public IReadOnlyDictionary<string, IReadOnlyList<string>> DeckByGoal { get; init; } = new Dictionary<string, IReadOnlyList<string>>();
    public IReadOnlyList<string> DefaultDeck { get; init; } = Array.Empty<string>();
    public IReadOnlyList<string>? AllowedVerbs { get; init; }
    public double? MaxScenes { get; init; }
}

public sealed record MontageSegment(double Days, string Sustenance);

public sealed record MontageSegmentsResult(bool Ok, string? Code = null, string? Message = null, IReadOnlyList<MontageSegment>? Segments = null);

public sealed record MontageSpend(string Name, double Count);

public sealed record MontageQuoteAction(double Minutes, IReadOnlyList<MontageSpend>? Spends = null);

public sealed record MontageQuote(MontageQuoteAction Action, double? Price = null);

public sealed record PriceMontageResult(bool Ok, double Minutes = 0, IReadOnlyList<MontageSpend>? Spends = null, string? Code = null, string? Message = null);

public sealed record CaptorGoalsDay(double FromDay, IReadOnlyList<SituationGoal> Goals);

/// <summary>
/// Situations core from snapshot <c>shared/features/ext/situation.ts</c> (W8 T8.3-4a, U3):
/// six pack-defined profiles, overlay captive, exits learned via S1 evidence, montage
/// segments/price, profile validation. Pure; golden vectors from Node 25.
/// </summary>
public static class Situation
{
    static SituationRoute Route(string id, string kind, string verb, string[] evidence, double difficulty, double threshold) =>
        new(id, kind, verb, evidence, difficulty, threshold);

    static SituationProfile Profile(
        string kind,
        string[] decisions,
        SituationRoute[] routes,
        string[] defaultDeck,
        IReadOnlyDictionary<string, string[]>? deckByGoal = null)
    {
        var merged = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        if (deckByGoal is not null)
        {
            foreach (var pair in deckByGoal)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var list = new List<string>();
                foreach (var card in pair.Value.Concat(defaultDeck))
                    if (seen.Add(card)) list.Add(card);
                if (list.Count > 8) list = list.Take(8).ToList();
                merged[pair.Key] = list;
            }
        }
        return new SituationProfile
        {
            Kind = kind,
            Decisions = decisions,
            Routes = routes,
            SustenanceRule = "byCaptorGoal",
            DeckByGoal = merged,
            DefaultDeck = defaultDeck,
            AllowedVerbs = new[] { "comply", "resist", "observe", "halt" },
            MaxScenes = 6,
        };
    }

    public static readonly IReadOnlyList<SituationProfile> BuiltinProfiles = new[]
    {
        Profile("imprisoned",
            new[] { "comply", "refuse", "bargain", "bribe", "observe", "plan_escape", "bond" },
            new[]
            {
                Route("escape", "escape", "plan_escape", new[] { "guard:schedule" }, 7, 4),
                Route("release", "release", "bargain", new[] { "warden:authority" }, 6, 3),
                Route("ransom", "ransom", "bargain", new[] { "ransom:payer" }, 6, 3),
                Route("rescue", "rescue", "call_out", new[] { "rescue:witness" }, 6, 3),
                Route("bargain", "bargain", "bargain", new[] { "captor:need" }, 5, 3),
                Route("revolt", "revolt", "resist", new[] { "cell:allies" }, 8, 5),
            },
            new[] { "interrogation", "cell-politics", "guard-bribe", "courtyard-walk", "transfer-order", "sick-cellmate" },
            new Dictionary<string, string[]> { ["seek"] = new[] { "interrogation", "transfer-order", "courtyard-walk" } }),
        Profile("enslaved",
            new[] { "comply", "resist", "sabotage", "bond", "hide", "plan_escape", "bargain" },
            new[]
            {
                Route("escape", "escape", "plan_escape", new[] { "camp:weak_fence" }, 6, 4),
                Route("release", "release", "bargain", new[] { "owner:debt" }, 6, 3),
                Route("rescue", "rescue", "call_out", new[] { "rescue:ally" }, 6, 3),
                Route("revolt", "revolt", "resist", new[] { "camp:allies" }, 8, 5),
                Route("ransom", "ransom", "bargain", new[] { "owner:price" }, 5, 3),
                Route("bargain", "bargain", "bargain", new[] { "owner:profit" }, 5, 3),
            },
            new[] { "labor-quota", "hidden-strength", "camp-bond", "sabotage-tools", "escape-window", "owner-visit" },
            new Dictionary<string, string[]>
            {
                ["earn"] = new[] { "labor-quota", "owner-visit" },
                ["trade"] = new[] { "labor-quota", "owner-visit" },
            }),
        Profile("furnace",
            new[] { "comply", "resist", "endure", "bargain", "hide", "bond", "plan_escape" },
            new[]
            {
                Route("escape", "escape", "plan_escape", new[] { "furnace:seal_weakness" }, 8, 5),
                Route("revolt", "revolt", "resist", new[] { "furnace:allies" }, 8, 5),
                Route("rescue", "rescue", "call_out", new[] { "rescue:sect" }, 7, 4),
                Route("bargain", "bargain", "bargain", new[] { "captor:need" }, 6, 3),
                Route("release", "release", "bargain", new[] { "sect:ransom" }, 7, 4),
                Route("ransom", "ransom", "bargain", new[] { "sect:price" }, 6, 3),
            },
            new[] { "endure-burn", "guard-trade", "inner-ally", "seal-study", "sect-visit", "breakthrough" },
            new Dictionary<string, string[]>
            {
                ["train"] = new[] { "endure-burn", "breakthrough" },
                ["seek"] = new[] { "seal-study", "sect-visit" },
            }),
        Profile("hostage",
            new[] { "comply", "lie", "bargain", "observe", "call_out", "hide" },
            new[]
            {
                Route("release", "release", "bargain", new[] { "captor:demand" }, 5, 3),
                Route("ransom", "ransom", "bargain", new[] { "payer:purse" }, 5, 3),
                Route("rescue", "rescue", "call_out", new[] { "rescue:knows_place" }, 6, 3),
                Route("escape", "escape", "plan_escape", new[] { "guard:shift" }, 7, 4),
                Route("bargain", "bargain", "bargain", new[] { "captor:need" }, 5, 3),
                Route("revolt", "revolt", "resist", new[] { "hostages:allies" }, 8, 5),
            },
            new[] { "message-home", "captor-talks", "guard-watch", "escape-chance", "ransom-negotiation", "ally-contact" },
            new Dictionary<string, string[]>
            {
                ["trade"] = new[] { "ransom-negotiation", "message-home" },
                ["earn"] = new[] { "ransom-negotiation", "message-home" },
            }),
        Profile("indentured",
            new[] { "work", "comply", "sabotage", "bargain", "hide", "plan_escape", "betray" },
            new[]
            {
                Route("release", "release", "work", new[] { "debt:ledger" }, 5, 3),
                Route("escape", "escape", "plan_escape", new[] { "contract:loophole" }, 6, 4),
                Route("bargain", "bargain", "bargain", new[] { "creditor:need" }, 5, 3),
                Route("ransom", "ransom", "bargain", new[] { "payer:purse" }, 6, 3),
                Route("rescue", "rescue", "call_out", new[] { "rescue:friend" }, 7, 4),
                Route("revolt", "revolt", "resist", new[] { "workers:allies" }, 8, 5),
            },
            new[] { "work-shift", "debt-talk", "creditor-visit", "hidden-ledger", "escape-plan", "worker-bond" },
            new Dictionary<string, string[]>
            {
                ["earn"] = new[] { "work-shift", "debt-talk" },
                ["trade"] = new[] { "creditor-visit", "debt-talk" },
            }),
        Profile("restrained",
            new[] { "comply", "resist", "endure", "call_out", "hide", "plan_escape" },
            new[]
            {
                Route("escape", "escape", "plan_escape", new[] { "rope:knot" }, 5, 2),
                Route("rescue", "rescue", "call_out", new[] { "rescue:passerby" }, 5, 2),
                Route("release", "release", "bargain", new[] { "captor:need" }, 5, 2),
                Route("bargain", "bargain", "bargain", new[] { "captor:need" }, 5, 2),
                Route("ransom", "ransom", "bargain", new[] { "payer:purse" }, 6, 3),
                Route("revolt", "revolt", "resist", new[] { "allies:near" }, 7, 4),
            },
            new[] { "strain-rope", "talk-captor", "listen-outside", "wait-chance", "signal-help", "slip-free" },
            new Dictionary<string, string[]> { ["seek"] = new[] { "listen-outside", "signal-help" } }),
    };

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Floor(value) == value && Math.Abs(value) <= 9007199254740991;

    public static IReadOnlyList<string> ProfileIssues(SituationProfile profile)
    {
        var output = new List<string>();
        var distinct = profile.Decisions.Distinct(StringComparer.Ordinal).Count();
        if (distinct < 3) output.Add($"{profile.Kind}: needs >=3 distinct decisions, has {distinct}");
        if (profile.Routes.Count == 0) output.Add($"{profile.Kind}: routes must not be empty");
        if (profile.DefaultDeck.Count < 6 || profile.DefaultDeck.Count > 8)
            output.Add($"{profile.Kind}: defaultDeck must be 6-8 cards");
        if (profile.AllowedVerbs is not null && !profile.AllowedVerbs.Contains("halt"))
            output.Add($"{profile.Kind}: allowedVerbs must keep `halt`");
        if (profile.DeckByGoal.Values.Any(deck => deck is null || deck.Count < 6 || deck.Count > 8))
            output.Add($"{profile.Kind}: goal decks must have 6-8 cards");
        if (profile.Routes.Any(r => string.IsNullOrEmpty(r.Verb) || !IsSafeInteger(r.Threshold) || r.Threshold <= 0))
            output.Add($"{profile.Kind}: every route needs a `verb`");
        return output;
    }

    public static IReadOnlyList<string> ValidateProfiles(IReadOnlyList<SituationProfile>? profiles = null) =>
        (profiles ?? BuiltinProfiles).SelectMany(ProfileIssues).ToList();

    /// <summary>Captor goals influence sustenance only through the first goal kind.</summary>
    public static string SustenanceFor(string sustenanceRule, IReadOnlyList<SituationGoal>? captorGoals)
    {
        if (sustenanceRule != "byCaptorGoal") return sustenanceRule;
        var kind = captorGoals is not null && captorGoals.Count > 0 ? captorGoals[0].Kind : null;
        if (kind is "earn" or "trade") return "half";
        if (kind is "train" or "seek") return "starved";
        return "half";
    }

    public static IReadOnlyList<string> DeckForGoal(SituationProfile profile, IReadOnlyList<SituationGoal>? captorGoals)
    {
        var kind = captorGoals is not null && captorGoals.Count > 0 ? captorGoals[0].Kind : null;
        if (!string.IsNullOrEmpty(kind) && profile.DeckByGoal.TryGetValue(kind!, out var deck) && deck is not null)
            return deck.ToList();
        return profile.DefaultDeck.ToList();
    }

    /// <summary>Routes the holder can be suggested: all require evidence they know; all routes stay try-able.</summary>
    public static IReadOnlyList<SituationRoute> LearnableRoutes(SituationProfile profile, IReadOnlyList<string> knownFactIds, string? holderId = null)
    {
        var known = new HashSet<string>(knownFactIds, StringComparer.Ordinal);
        return profile.Routes.Where(route =>
            route.Evidence.Count == 0
            || route.Evidence.All(evidence =>
                known.Contains(!string.IsNullOrEmpty(holderId) ? $"{evidence}@{holderId}" : evidence)
                || known.Contains(evidence))).ToList();
    }

    public static IReadOnlyList<SituationRoute> HiddenRoutes(SituationProfile profile, IReadOnlyList<string> knownFactIds, string? holderId = null)
    {
        var shown = new HashSet<string>(LearnableRoutes(profile, knownFactIds, holderId).Select(r => r.Id), StringComparer.Ordinal);
        return profile.Routes.Where(r => !shown.Contains(r.Id)).ToList();
    }

    public static SituationProfile? FindProfile(string? kind) =>
        kind is null ? null : BuiltinProfiles.FirstOrDefault(p => p.Kind == kind);

    /// <summary>Refuse a montage that crosses a captor-goal change: split or reject, never average.</summary>
    public static MontageSegmentsResult MontageSegments(
        double daysInput,
        string? sustenanceRule,
        IReadOnlyList<CaptorGoalsDay> captorGoalsByDay,
        string? profileSustenanceRule = null)
    {
        var days = Math.Max(0, Math.Floor(daysInput + 0.5));
        if (days <= 0) return new MontageSegmentsResult(false, "bad_proposal", "days must be positive");
        var rule = sustenanceRule ?? profileSustenanceRule ?? "byCaptorGoal";
        var boundaries = captorGoalsByDay
            .Select(entry => Math.Max(0, Math.Floor(entry.FromDay)))
            .Distinct()
            .OrderBy(v => v)
            .ToList();
        if (boundaries.Count <= 1)
        {
            var goals = captorGoalsByDay.Count > 0 ? captorGoalsByDay[0].Goals : Array.Empty<SituationGoal>();
            return new MontageSegmentsResult(true, Segments: new[] { new MontageSegment(days, SustenanceFor(rule, goals)) });
        }
        var segments = new List<MontageSegment>();
        var remaining = days;
        double day = 0;
        for (var i = 0; i < boundaries.Count && remaining > 0; i += 1)
        {
            var start = boundaries[i];
            var end = i + 1 < boundaries.Count ? boundaries[i + 1] : day + remaining;
            var span = Math.Min(remaining, Math.Max(0, end - start));
            if (span <= 0) continue;
            var goals = captorGoalsByDay.FirstOrDefault(entry => Math.Max(0, Math.Floor(entry.FromDay)) == start)?.Goals
                ?? Array.Empty<SituationGoal>();
            var sustenance = SustenanceFor(rule, goals);
            if (segments.Count > 0 && segments[^1].Sustenance == sustenance)
                segments[^1] = segments[^1] with { Days = segments[^1].Days + span };
            else
                segments.Add(new MontageSegment(span, sustenance));
            remaining -= span;
            day += span;
        }
        if (remaining > 0)
        {
            var lastGoals = captorGoalsByDay.Count > 0 ? captorGoalsByDay[^1].Goals : Array.Empty<SituationGoal>();
            var sustenance = SustenanceFor(rule, lastGoals);
            if (segments.Count > 0 && segments[^1].Sustenance == sustenance)
                segments[^1] = segments[^1] with { Days = segments[^1].Days + remaining };
            else
                segments.Add(new MontageSegment(remaining, sustenance));
        }
        if (segments.Count > 1)
            return new MontageSegmentsResult(false, "sustenance_changed", "montage crosses a captor-goal change; split it");
        return new MontageSegmentsResult(true, Segments: segments);
    }

    public static PriceMontageResult PriceMontage(MontageQuote quote, double days)
    {
        var n = double.IsFinite(days) ? Math.Max(0, Math.Floor(days)) : 0;
        var unitMinutes = quote.Action.Minutes;
        if (!double.IsFinite(unitMinutes) || unitMinutes <= 0)
            return new PriceMontageResult(false, Code: "bad_proposal", Message: "montage action has no minutes");
        var spends = (quote.Action.Spends ?? Array.Empty<MontageSpend>())
            .Select(spend => new MontageSpend(spend.Name, spend.Count * n))
            .ToList();
        return new PriceMontageResult(true, unitMinutes * n, spends);
    }
}
