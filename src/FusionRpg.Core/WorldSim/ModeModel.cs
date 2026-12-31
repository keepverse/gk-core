namespace FusionRpg.Core.WorldSim;

public sealed record SituationRouteLike(string Id, string Verb);
public sealed record SituationProfileLike(IReadOnlyList<SituationRouteLike> Routes);

public sealed class ModeOverlay
{
    public string Id { get; set; } = "";
    public IReadOnlyList<string> Allows { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> Forbids { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string> Exits { get; set; } = Array.Empty<string>();
    public IReadOnlyList<string>? Conflicts { get; set; }
    public SituationProfileLike? Profile { get; set; }
}

public sealed class ObjectPresence
{
    public IReadOnlyList<string>? Verbs { get; set; }
    public Dictionary<string, bool>? Objects { get; set; }
    public bool? HasDoor { get; set; }
    public bool? HasUsable { get; set; }
    public bool? HasPerson { get; set; }
    public bool? HasMovable { get; set; }
}

public sealed record BlockedVerb(string Verb, string By);

public sealed record ModeViewData(
    IReadOnlyList<string> Allowed,
    IReadOnlyList<BlockedVerb> Blocked,
    IReadOnlyList<string> Exits,
    string Base,
    IReadOnlyList<string> Overlays,
    string Cadence);

public sealed record ModeOpResult(bool Ok, string? Code = null, string? Message = null);

public sealed record ActionLibraryRef(string? Id = null, string? Action = null);

public sealed class ModePortInput
{
    public string Base { get; init; } = "exploration";
    public IReadOnlyList<ModeOverlay> Overlays { get; init; } = Array.Empty<ModeOverlay>();
    public string Cadence { get; init; } = "on-trigger";
    public string Place { get; init; } = "";
    public ObjectPresence? Presence { get; init; }
}

/// <summary>
/// Mode model from snapshot <c>shared/features/ext/mode.ts</c> + server
/// <c>state-machine.service.ts</c> (W8 T8.3-3a, U3): base state × overlays × cadence;
/// pure; one source for legal verbs and transitions. Golden vectors from Node 25.
/// </summary>
public static class ModeModel
{
    public static readonly IReadOnlyList<string> GameActiveStates = new[]
    {
        "exploration", "dialogue", "combat", "travel_rest", "intimacy",
    };

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> BaseVerbs =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["exploration"] = new[] { "move", "look", "take", "use", "open", "talk", "rest", "wait" },
            ["dialogue"] = new[] { "say", "ask", "answer", "show", "halt", "leave" },
            ["combat"] = new[] { "attack", "defend", "move", "flee", "yield", "halt" },
            ["travel_rest"] = new[] { "travel", "make_camp", "eat", "sleep", "wait", "halt" },
            ["intimacy"] = new[] { "act", "away", "pose", "say", "ask", "halt", "answer", "continue" },
        };

    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> GameTransitions =
        new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
        {
            ["exploration"] = new[] { "dialogue", "combat", "travel_rest", "intimacy" },
            ["dialogue"] = new[] { "exploration", "combat", "travel_rest", "intimacy" },
            ["combat"] = new[] { "exploration", "dialogue", "travel_rest", "intimacy" },
            ["travel_rest"] = new[] { "exploration", "dialogue", "combat" },
            ["intimacy"] = new[] { "exploration", "dialogue", "combat", "travel_rest" },
        };

    public static readonly IReadOnlyList<ModeOverlay> BuiltinOverlays = new[]
    {
        new ModeOverlay
        {
            Id = "captive", Allows = new[] { "comply", "resist", "bargain", "plan_escape" },
            Forbids = new[] { "move", "travel", "leave", "flee", "halt" }, Exits = new[] { "halt", "demand_release" },
        },
        new ModeOverlay
        {
            Id = "restrained", Allows = new[] { "struggle", "comply" },
            Forbids = new[] { "move", "travel", "open", "use", "attack" }, Exits = new[] { "halt" },
        },
        new ModeOverlay
        {
            Id = "wounded", Allows = new[] { "bind_wound", "endure" },
            Forbids = new[] { "flee", "move", "travel", "attack" }, Exits = new[] { "halt" },
        },
        new ModeOverlay { Id = "disguised", Allows = new[] { "bluff" }, Forbids = new[] { "show_identity" }, Exits = new[] { "halt" } },
        new ModeOverlay
        {
            Id = "secluded", Allows = new[] { "cultivate", "breakthrough", "endSeclusion", "observe" },
            Forbids = new[] { "travel", "move", "trade", "fight", "talk" }, Exits = new[] { "endSeclusion", "halt" },
        },
    };

    public static bool ValidModeTransition(string from, string to)
    {
        if (from == to) return GameActiveStates.Contains(from);
        if (!GameActiveStates.Contains(from) || !GameActiveStates.Contains(to)) return false;
        return GameTransitions[from].Contains(to);
    }

    /// <summary>Legacy behavior (MODE off): all pairs within the five states are allowed.</summary>
    public static bool IsValidTransition(string from, string to, bool mode = false)
    {
        if (!GameActiveStates.Contains(from) || !GameActiveStates.Contains(to)) return false;
        if (mode) return ValidModeTransition(from, to);
        return true;
    }

    /// <summary>Validate and return the next state, or throw. Self-transitions are treated as no-ops by callers.</summary>
    public static string ValidateTransition(string from, string to, bool mode = false)
    {
        if (!IsValidTransition(from, to, mode))
            throw new InvalidOperationException($"Invalid game state transition: {from} → {to}");
        return to;
    }

    static bool ObjectExistsFor(string verb, string place, ObjectPresence? presence)
    {
        if (presence?.Objects is not null && presence.Objects.TryGetValue(verb, out var exists)) return exists;
        if (presence?.Verbs is not null && !presence.Verbs.Contains(verb)) return false;
        if (presence is not null)
        {
            if (verb == "open" && presence.HasDoor == false) return false;
            if (verb == "use" && presence.HasUsable == false) return false;
            if ((verb is "talk" or "say" or "ask" or "answer") && presence.HasPerson == false) return false;
            if ((verb is "take" or "move") && presence.HasMovable == false) return false;
        }
        return place.Length > 0;
    }

    static List<string> Distinct(params IEnumerable<string>[] sources)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var source in sources)
            foreach (var value in source)
                if (seen.Add(value)) order.Add(value);
        return order;
    }

    public static IReadOnlyList<string> LegalVerbs(string baseState, IReadOnlyList<ModeOverlay> overlays, string place, ObjectPresence? presence = null)
    {
        var baseVerbs = BaseVerbs.TryGetValue(baseState, out var found) ? found : Array.Empty<string>();
        var added = overlays.SelectMany(o => o.Allows);
        var removed = new HashSet<string>(overlays.SelectMany(o => o.Forbids), StringComparer.Ordinal);
        var exits = new HashSet<string>(overlays.SelectMany(o => o.Exits), StringComparer.Ordinal);
        return Distinct(baseVerbs, added, exits)
            .Where(v => !removed.Contains(v) || exits.Contains(v))
            .Where(v => exits.Contains(v) || ObjectExistsFor(v, place, presence))
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToList();
    }

    public static IReadOnlyList<BlockedVerb> BlockedVerbs(string baseState, IReadOnlyList<ModeOverlay> overlays, string place, ObjectPresence? presence = null)
    {
        var baseVerbs = BaseVerbs.TryGetValue(baseState, out var found) ? found : Array.Empty<string>();
        var added = overlays.SelectMany(o => o.Allows);
        var exits = new HashSet<string>(overlays.SelectMany(o => o.Exits), StringComparer.Ordinal);
        var candidates = Distinct(baseVerbs, added, exits).Where(v => ObjectExistsFor(v, place, presence));
        var output = new List<BlockedVerb>();
        foreach (var verb in candidates)
        {
            if (exits.Contains(verb)) continue;
            var blocker = overlays.Where(o => o.Forbids.Contains(verb))
                .OrderBy(o => o.Id, StringComparer.InvariantCulture)
                .FirstOrDefault();
            if (blocker is not null) output.Add(new BlockedVerb(verb, blocker.Id));
        }
        return output
            .OrderBy(b => b.Verb, StringComparer.InvariantCulture)
            .ThenBy(b => b.By, StringComparer.InvariantCulture)
            .ToList();
    }

    public static ModeViewData ModeViewFor(string baseState, IReadOnlyList<ModeOverlay> overlays, string place, string cadence, ObjectPresence? presence = null)
    {
        var allowed = LegalVerbs(baseState, overlays, place, presence);
        var blocked = BlockedVerbs(baseState, overlays, place, presence);
        var exits = overlays.SelectMany(o => o.Exits).Distinct(StringComparer.Ordinal)
            .Where(v => allowed.Contains(v))
            .OrderBy(v => v, StringComparer.Ordinal)
            .ToList();
        return new ModeViewData(allowed, blocked, exits, baseState, overlays.Select(o => o.Id).ToList(), cadence);
    }

    public static IReadOnlyList<string> OverlayIssues(IReadOnlyList<ModeOverlay> overlays, IReadOnlyList<ActionLibraryRef>? library = null)
    {
        var issues = new List<string>();
        var byId = new Dictionary<string, ModeOverlay>(StringComparer.Ordinal);
        foreach (var overlay in overlays) byId[overlay.Id] = overlay;
        foreach (var o in overlays)
        {
            if (o.Exits.Count == 0 || o.Exits.Any(v => v is null || v.Trim().Length == 0))
                issues.Add($"{o.Id}: exits must not be empty");
            else if (o.Exits.Distinct(StringComparer.Ordinal).Count() != o.Exits.Count)
                issues.Add($"{o.Id}: duplicate exits");
            foreach (var conflict in o.Conflicts ?? Array.Empty<string>())
            {
                var other = byId.TryGetValue(conflict, out var found) ? found : null;
                if (other?.Conflicts is null || !other.Conflicts.Contains(o.Id))
                    issues.Add($"{o.Id}: conflicts with {conflict} is one-sided");
            }
            if (o.Profile is not null)
            {
                var routeVerbs = new HashSet<string>(o.Profile.Routes.Select(r => r.Verb), StringComparer.Ordinal);
                if (routeVerbs.Count != o.Exits.Count || o.Exits.Any(v => !routeVerbs.Contains(v)))
                    issues.Add($"{o.Id}: exits and profile.routes differ");
            }
        }
        issues.Sort(StringComparer.Ordinal);
        if (library is null || library.Count == 0) return issues;
        var live = new HashSet<string>(StringComparer.Ordinal);
        foreach (var action in library)
        {
            if (!string.IsNullOrEmpty(action.Id)) live.Add(action.Id);
            if (!string.IsNullOrEmpty(action.Action)) live.Add(action.Action);
        }
        var allVerbs = Distinct(
            BaseVerbs.Values.SelectMany(v => v),
            overlays.SelectMany(o => o.Allows),
            overlays.SelectMany(o => o.Exits));
        foreach (var v in allVerbs)
            if (!live.Contains(v)) issues.Add($"verb \"{v}\" is not a registered action");
        issues.Sort(StringComparer.Ordinal);
        return issues;
    }
}

public sealed class ModePort
{
    readonly string _base;
    readonly string _cadence;
    readonly string _initialPlace;
    readonly ObjectPresence? _presence;
    List<ModeOverlay> _overlays;

    public ModePort(ModePortInput input)
    {
        _base = input.Base;
        _cadence = input.Cadence;
        _initialPlace = input.Place;
        _presence = input.Presence;
        _overlays = input.Overlays.ToList();
    }

    public string Base() => _base;
    public IReadOnlyList<ModeOverlay> Overlays() => _overlays.ToList();
    public string Cadence() => _cadence;
    public IReadOnlyList<string> LegalVerbs(string place) => ModeModel.LegalVerbs(_base, _overlays, place, _presence);
    public IReadOnlyList<BlockedVerb> BlockedVerbs(string place) => ModeModel.BlockedVerbs(_base, _overlays, place, _presence);

    public ModeOpResult EnterOverlay(string id, IReadOnlyList<string> causeRef)
    {
        if (causeRef is null || causeRef.Count == 0) return new ModeOpResult(false, "empty_cause_ref");
        var overlay = ModeModel.BuiltinOverlays.FirstOrDefault(o => o.Id == id);
        if (overlay is null) return new ModeOpResult(false, "bad_proposal", $"unknown overlay {id}");
        if (_overlays.Any(o => o.Id == id)) return new ModeOpResult(true);
        var conflict = _overlays.FirstOrDefault(o =>
            (o.Conflicts is not null && o.Conflicts.Contains(id))
            || (overlay.Conflicts is not null && overlay.Conflicts.Contains(o.Id)));
        if (conflict is not null) return new ModeOpResult(false, "bad_proposal", $"conflicts with {conflict.Id}");
        _overlays.Add(overlay);
        return new ModeOpResult(true);
    }

    public ModeOpResult LeaveOverlay(string id, string via)
    {
        var overlay = _overlays.FirstOrDefault(o => o.Id == id);
        if (overlay is null) return new ModeOpResult(false, "bad_proposal", "overlay not present");
        if (!overlay.Exits.Contains(via)) return new ModeOpResult(false, "bad_proposal", "not an exit verb");
        _overlays.Remove(overlay);
        return new ModeOpResult(true);
    }
}
