using System.Text.Json.Nodes;
using FusionRpg.Core.Checkpoint;

namespace FusionRpg.Core.Agenda;

public sealed record AgendaSourceRef(
    string? ChatId = null,
    string? MessageId = null,
    long? SwipeIndex = null,
    string? Owner = null,
    string? EventId = null,
    long? Revision = null);

public sealed class AgendaProposal
{
    public string Id { get; set; } = "";
    public string AgentId { get; set; } = "";
    public string GoalKind { get; set; } = "";
    public string? TargetPlaceId { get; set; }
    public string? TargetHolderId { get; set; }
    public string? TargetFactId { get; set; }
    public string? TargetFactSource { get; set; }
    public string? TargetObligationId { get; set; }
    public double? DueDay { get; set; }
    public double? Priority { get; set; }
    public string Status { get; set; } = "active";
    public string? Visibility { get; set; }
    public double? ClosedDay { get; set; }
    public AgendaSourceRef? SourceRef { get; set; }
    public string? Source { get; set;  } // god | reply (NpcAgenda)

    public AgendaProposal Clone() => (AgendaProposal)MemberwiseClone();
}

public sealed record AgendaOverride(string Status, double? ClosedDay = null);

public sealed class AgendaPresenceView
{
    public string AgentId { get; set; } = "";
    public string PlaceId { get; set; } = "";
    public double? SinceDay { get; set; }
    public double? LastSeenDay { get; set; }
    public string? LastSeenPlaceId { get; set; }
    public string Source { get; set; } = "manual";
    public AgendaSourceRef? SourceRef { get; set; }
    public bool? Present { get; set; }
    public bool? Remote { get; set; }
    public bool? Confirmed { get; set; }
    public string? Channel { get; set; }

    public AgendaPresenceView Clone() => (AgendaPresenceView)MemberwiseClone();
}

public sealed record AgendaState(
    int Version,
    IReadOnlyList<AgendaProposal> Agendas,
    IReadOnlyList<AgendaPresenceView> Presence,
    IReadOnlyDictionary<string, AgendaOverride>? Overrides = null,
    double? LastTickDay = null);

public sealed record AgendaHook(
    string AgendaId,
    string AgentId,
    string GoalKind,
    string? Visibility,
    double? DueDay,
    string Text,
    double Priority);

public sealed record AgendaClosed(string Id, double ClosedDay);

public sealed record AgendaTickEvent(string Kind, JsonObject Data);

public sealed record AgendaTickResult(IReadOnlyList<AgendaClosed> Closed, IReadOnlyList<AgendaTickEvent> Events);

public sealed record AgendaReply(AgendaSourceRef Ref, JsonObject? Extra = null);

public sealed record AgendaFoldOptions(
    IReadOnlyList<AgendaProposal>? MetadataAgendas = null,
    IReadOnlyDictionary<string, AgendaOverride>? Overrides = null);

public sealed record AgendaPendingClose(string Id, string Status, double ClosedDay);

/// <summary>
/// Structured deterministic agenda core from snapshot <c>shared/features/ext/agenda/proposals.ts</c>
/// and the pure server helpers in <c>ext/agenda.service.ts</c> (W8 T8.2e-2, U3).
///
/// D11: prose <c>[agenda: ...]</c> tag readers/redactor and the tag branch of
/// <c>foldAgendaProposals</c> are NOT ported — the host/clean-fork transport parses
/// reply tags into structured <c>extra.agendaProposals</c> / <c>agendaProposalUpdates</c>
/// / metadata proposals consumed here. <c>validateAgendaProposalInput</c> depends on
/// knowledge/bond/open-world owners (T8.2g / W12) and stays there.
/// </summary>
public static class AgendaCore
{
    public const int AgendaBlockMax = 250;
    public const int MaxActivePerAgent = 2;
    public const int MaxActiveTotal = 64;

    public static readonly IReadOnlyList<string> GoalKinds = new[] { "deliver", "collect_debt", "seek_rumor" };
    public static readonly IReadOnlyList<string> Visibilities = new[] { "public", "gm", "actor" };

    static bool IsGoalKind(string? value) => value is not null && GoalKinds.Contains(value);
    static bool IsVisibility(string? value) => value is not null && Visibilities.Contains(value);

    static string AsStatus(string? value) => value is "done" or "failed" or "blocked" ? value : "active";

    // ── JSON helpers ─────────────────────────────────────────────────────────

    static string? Str(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<long>(out var l)) return l;
        if (v.TryGetValue<int>(out var i)) return i;
        return null;
    }

    static bool? Bool(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    static string? LowerKey(string? value) => value?.Normalize(System.Text.NormalizationForm.FormC).Trim().ToLowerInvariant();

    public static AgendaSourceRef? ParseSourceRef(JsonNode? node)
    {
        if (node is not JsonObject obj) return null;
        var revision = Num(obj["revision"]);
        return new AgendaSourceRef(
            Str(obj["chatId"]),
            Str(obj["messageId"]),
            Num(obj["swipeIndex"]) is double swipe ? (long)swipe : null,
            Str(obj["owner"]),
            Str(obj["eventId"]),
            revision is double rev ? (long)rev : null);
    }

    public static JsonObject? SourceRefToJson(AgendaSourceRef? sourceRef)
    {
        if (sourceRef is null) return null;
        var obj = new JsonObject();
        if (sourceRef.ChatId is not null) obj["chatId"] = sourceRef.ChatId;
        if (sourceRef.MessageId is not null) obj["messageId"] = sourceRef.MessageId;
        if (sourceRef.SwipeIndex is not null) obj["swipeIndex"] = sourceRef.SwipeIndex.Value;
        if (sourceRef.Owner is not null) obj["owner"] = sourceRef.Owner;
        if (sourceRef.EventId is not null) obj["eventId"] = sourceRef.EventId;
        if (sourceRef.Revision is not null) obj["revision"] = sourceRef.Revision.Value;
        return obj;
    }

    static AgendaProposal ParseProposal(JsonObject obj)
    {
        var proposal = new AgendaProposal
        {
            Id = Str(obj["id"]) ?? "",
            AgentId = Str(obj["agentId"]) ?? "",
            GoalKind = Str(obj["goalKind"]) ?? "",
            TargetPlaceId = Str(obj["targetPlaceId"]),
            TargetHolderId = Str(obj["targetHolderId"]),
            TargetFactId = Str(obj["targetFactId"]),
            TargetFactSource = Str(obj["targetFactSource"]),
            TargetObligationId = Str(obj["targetObligationId"]),
            DueDay = Num(obj["dueDay"]),
            Priority = Num(obj["priority"]),
            Status = Str(obj["status"]) ?? "active",
            Visibility = Str(obj["visibility"]),
            ClosedDay = Num(obj["closedDay"]),
            SourceRef = ParseSourceRef(obj["sourceRef"]),
            Source = Str(obj["source"]),
        };
        return proposal;
    }

    static AgendaPresenceView ParsePresence(JsonObject obj) => new()
    {
        AgentId = Str(obj["agentId"]) ?? "",
        PlaceId = Str(obj["placeId"]) ?? "",
        SinceDay = Num(obj["sinceDay"]),
        LastSeenDay = Num(obj["lastSeenDay"]),
        LastSeenPlaceId = Str(obj["lastSeenPlaceId"]),
        Source = Str(obj["source"]) ?? "manual",
        SourceRef = ParseSourceRef(obj["sourceRef"]),
        Present = Bool(obj["present"]),
        Remote = Bool(obj["remote"]),
        Confirmed = Bool(obj["confirmed"]),
        Channel = Str(obj["channel"]),
    };

    public static JsonObject ProposalToJson(AgendaProposal p, string? visibilityDefault = null)
    {
        var obj = new JsonObject { ["id"] = p.Id, ["agentId"] = p.AgentId, ["goalKind"] = p.GoalKind };
        if (p.TargetPlaceId is not null) obj["targetPlaceId"] = p.TargetPlaceId;
        if (p.TargetHolderId is not null) obj["targetHolderId"] = p.TargetHolderId;
        if (p.TargetFactId is not null) obj["targetFactId"] = p.TargetFactId;
        if (p.TargetFactSource is not null) obj["targetFactSource"] = p.TargetFactSource;
        if (p.TargetObligationId is not null) obj["targetObligationId"] = p.TargetObligationId;
        if (p.DueDay is not null) obj["dueDay"] = p.DueDay.Value;
        if (p.Priority is not null) obj["priority"] = p.Priority.Value;
        obj["status"] = p.Status;
        var visibility = p.Visibility ?? visibilityDefault ?? "";
        if (visibility.Length > 0) obj["visibility"] = visibility;
        if (p.ClosedDay is not null) obj["closedDay"] = p.ClosedDay.Value;
        var sourceRef = SourceRefToJson(p.SourceRef);
        if (sourceRef is not null) obj["sourceRef"] = sourceRef;
        if (p.Source is not null) obj["source"] = p.Source;
        return obj;
    }

    static JsonObject PresenceToJson(AgendaPresenceView p)
    {
        var obj = new JsonObject { ["agentId"] = p.AgentId, ["placeId"] = p.PlaceId };
        if (p.SinceDay is not null) obj["sinceDay"] = p.SinceDay.Value;
        if (p.LastSeenDay is not null) obj["lastSeenDay"] = p.LastSeenDay.Value;
        if (p.LastSeenPlaceId is not null) obj["lastSeenPlaceId"] = p.LastSeenPlaceId;
        obj["source"] = p.Source;
        if (p.SourceRef is not null) obj["sourceRef"] = SourceRefToJson(p.SourceRef);
        if (p.Present is not null) obj["present"] = p.Present.Value;
        if (p.Remote is not null) obj["remote"] = p.Remote.Value;
        if (p.Confirmed is not null) obj["confirmed"] = p.Confirmed.Value;
        if (p.Channel is not null) obj["channel"] = p.Channel;
        return obj;
    }

    public static JsonObject StateToJson(AgendaState state)
    {
        var agendas = new JsonArray();
        foreach (var agenda in state.Agendas) agendas.Add(ProposalToJson(agenda, "active"));
        var presence = new JsonArray();
        foreach (var record in state.Presence) presence.Add(PresenceToJson(record));
        var obj = new JsonObject { ["version"] = 1, ["agendas"] = agendas, ["presence"] = presence };
        if (state.Overrides is not null)
        {
            var overrides = new JsonObject();
            foreach (var pair in state.Overrides)
            {
                var entry = new JsonObject { ["status"] = pair.Value.Status };
                if (pair.Value.ClosedDay is not null) entry["closedDay"] = pair.Value.ClosedDay.Value;
                overrides[pair.Key] = entry;
            }
            obj["overrides"] = overrides;
        }
        if (state.LastTickDay is not null) obj["lastTickDay"] = state.LastTickDay.Value;
        return obj;
    }

    // ── normalizeAgendaState ─────────────────────────────────────────────────

    public static AgendaState NormalizeAgendaState(JsonNode? raw)
    {
        var source = raw as JsonObject;
        var agendas = new List<AgendaProposal>();
        if (source?["agendas"] is JsonArray agendaArray)
        {
            foreach (var item in agendaArray)
            {
                if (item is not JsonObject entry) continue;
                var id = Str(entry["id"]);
                var agentId = Str(entry["agentId"]);
                if (id is null || agentId is null || !IsGoalKind(Str(entry["goalKind"]))) continue;
                agendas.Add(ParseProposal(entry));
            }
        }
        var presence = new List<AgendaPresenceView>();
        if (source?["presence"] is JsonArray presenceArray)
        {
            foreach (var item in presenceArray)
            {
                if (item is not JsonObject entry) continue;
                var agentId = Str(entry["agentId"]);
                var placeId = Str(entry["placeId"]);
                if (agentId is null || placeId is null) continue;
                presence.Add(ParsePresence(entry));
            }
        }
        Dictionary<string, AgendaOverride>? overrides = null;
        if (source?["overrides"] is JsonObject overrideObj)
        {
            overrides = new Dictionary<string, AgendaOverride>(StringComparer.Ordinal);
            foreach (var pair in overrideObj)
            {
                if (pair.Value is not JsonObject entry) continue;
                overrides[pair.Key] = new AgendaOverride(Str(entry["status"]) ?? "active", Num(entry["closedDay"]));
            }
        }
        return new AgendaState(1, agendas, presence, overrides, Num(source?["lastTickDay"]));
    }

    // ── Structured fold (D11: extras/metadata/updates/overrides only) ────────

    static AgendaProposal? ProposalFromExtra(JsonObject raw, AgendaReply reply, AgendaSourceRef? sourceRef)
    {
        if (!IsGoalKind(Str(raw["goalKind"]))) return null;
        var proposal = new AgendaProposal
        {
            Id = Str(raw["id"]) ?? "",
            AgentId = Str(raw["agentId"]) ?? "",
            GoalKind = Str(raw["goalKind"])!,
            Status = AsStatus(Str(raw["status"])),
            Visibility = IsVisibility(Str(raw["visibility"])) ? Str(raw["visibility"]) : "gm",
            SourceRef = sourceRef ?? new AgendaSourceRef(
                reply.Ref.ChatId, reply.Ref.MessageId, reply.Ref.SwipeIndex ?? 0, "S3"),
        };
        if (!string.IsNullOrEmpty(Str(raw["targetPlaceId"]))) proposal.TargetPlaceId = Str(raw["targetPlaceId"]);
        if (!string.IsNullOrEmpty(Str(raw["targetHolderId"]))) proposal.TargetHolderId = Str(raw["targetHolderId"]);
        if (!string.IsNullOrEmpty(Str(raw["targetFactId"]))) proposal.TargetFactId = Str(raw["targetFactId"]);
        if (!string.IsNullOrEmpty(Str(raw["targetFactSource"]))) proposal.TargetFactSource = Str(raw["targetFactSource"]);
        if (!string.IsNullOrEmpty(Str(raw["targetObligationId"]))) proposal.TargetObligationId = Str(raw["targetObligationId"]);
        if (Num(raw["dueDay"]) is double due) proposal.DueDay = due;
        if (Num(raw["priority"]) is double priority) proposal.Priority = priority;
        if (Num(raw["closedDay"]) is double closedDay) proposal.ClosedDay = closedDay;
        return proposal;
    }

    /// <summary>Merge fields present on <paramref name="patch"/> onto <paramref name="target"/> (Object.assign semantics).</summary>
    static void MergeProposal(AgendaProposal target, AgendaProposal patch)
    {
        target.Id = patch.Id;
        target.AgentId = patch.AgentId;
        target.GoalKind = patch.GoalKind;
        target.Status = patch.Status;
        target.Visibility = patch.Visibility;
        target.SourceRef = patch.SourceRef;
        if (patch.TargetPlaceId is not null) target.TargetPlaceId = patch.TargetPlaceId;
        if (patch.TargetHolderId is not null) target.TargetHolderId = patch.TargetHolderId;
        if (patch.TargetFactId is not null) target.TargetFactId = patch.TargetFactId;
        if (patch.TargetFactSource is not null) target.TargetFactSource = patch.TargetFactSource;
        if (patch.TargetObligationId is not null) target.TargetObligationId = patch.TargetObligationId;
        if (patch.DueDay is not null) target.DueDay = patch.DueDay;
        if (patch.Priority is not null) target.Priority = patch.Priority;
        if (patch.ClosedDay is not null) target.ClosedDay = patch.ClosedDay;
        if (patch.Source is not null) target.Source = patch.Source;
    }

    public static IReadOnlyList<AgendaProposal> FoldAgendaProposals(
        IReadOnlyList<AgendaReply> replies,
        Func<AgendaSourceRef, bool>? live = null,
        AgendaFoldOptions? options = null)
    {
        live ??= _ => true;
        var order = new List<string>();
        var found = new Dictionary<string, AgendaProposal>(StringComparer.Ordinal);
        void Set(string id, AgendaProposal proposal)
        {
            if (found.TryGetValue(id, out var existing))
            {
                MergeProposal(existing, proposal);
            }
            else
            {
                found[id] = proposal;
                order.Add(id);
            }
        }

        var closed = new Dictionary<string, AgendaOverride>(StringComparer.Ordinal);
        foreach (var reply in replies)
        {
            var extra = reply.Extra;
            if (extra?["agendaProposals"] is JsonArray extras)
            {
                foreach (var item in extras)
                {
                    if (item is not JsonObject raw) continue;
                    if (Str(raw["id"]) is not { } id || Str(raw["agentId"]) is not { } agentId) continue;
                    var sourceRef = ParseSourceRef(raw["sourceRef"]) ?? new AgendaSourceRef(
                        reply.Ref.ChatId, reply.Ref.MessageId, reply.Ref.SwipeIndex ?? 0, "S3");
                    if (!IsGoalKind(Str(raw["goalKind"]))) continue;
                    if (!live(sourceRef)) continue;
                    var patch = ProposalFromExtra(raw, reply, sourceRef);
                    if (patch is null) continue;
                    patch.Id = id;
                    patch.AgentId = agentId;
                    // When raw carries its own sourceRef, visibility default gm; otherwise sourceRef default object.
                    patch.SourceRef = sourceRef;
                    Set(id, patch);
                }
            }
            if (extra?["agendaProposalUpdates"] is JsonArray updates)
            {
                foreach (var item in updates)
                {
                    if (item is not JsonObject update) continue;
                    if (Str(update["id"]) is not { } id) continue;
                    closed[id] = new AgendaOverride(AsStatus(Str(update["status"])), Num(update["closedDay"]));
                }
            }
        }

        foreach (var agenda in options?.MetadataAgendas ?? Array.Empty<AgendaProposal>())
        {
            if (string.IsNullOrEmpty(agenda.Id) || string.IsNullOrEmpty(agenda.AgentId)) continue;
            if (!IsGoalKind(agenda.GoalKind)) continue;
            var patch = new AgendaProposal
            {
                Id = agenda.Id,
                AgentId = agenda.AgentId,
                GoalKind = agenda.GoalKind,
                Status = agenda.Status,
                Visibility = agenda.Visibility,
                SourceRef = agenda.SourceRef ?? new AgendaSourceRef("", "", 0, "S3"),
                TargetPlaceId = agenda.TargetPlaceId,
                TargetHolderId = agenda.TargetHolderId,
                TargetFactId = agenda.TargetFactId,
                TargetFactSource = agenda.TargetFactSource,
                TargetObligationId = agenda.TargetObligationId,
                DueDay = agenda.DueDay,
                Priority = agenda.Priority,
                ClosedDay = agenda.ClosedDay,
            };
            // Object.assign keeps optional keys absent when the metadata row omits them.
            if (found.TryGetValue(agenda.Id, out var existing))
            {
                var merged = new AgendaProposal
                {
                    Id = patch.Id,
                    AgentId = patch.AgentId,
                    GoalKind = patch.GoalKind,
                    Status = patch.Status,
                    Visibility = patch.Visibility ?? existing.Visibility,
                    SourceRef = patch.SourceRef,
                    TargetPlaceId = patch.TargetPlaceId,
                    TargetHolderId = patch.TargetHolderId,
                    TargetFactId = patch.TargetFactId,
                    TargetFactSource = patch.TargetFactSource,
                    TargetObligationId = patch.TargetObligationId,
                    DueDay = patch.DueDay,
                    Priority = patch.Priority,
                    ClosedDay = patch.ClosedDay,
                };
                MergeProposal(existing, merged);
            }
            else
            {
                found[agenda.Id] = patch;
                order.Add(agenda.Id);
            }
        }

        foreach (var pair in options?.Overrides ?? new Dictionary<string, AgendaOverride>())
        {
            if (!found.TryGetValue(pair.Key, out var proposal)) continue;
            proposal.Status = pair.Value.Status;
            if (pair.Value.ClosedDay is not null) proposal.ClosedDay = pair.Value.ClosedDay;
        }
        foreach (var pair in closed)
        {
            if (!found.TryGetValue(pair.Key, out var proposal)) continue;
            proposal.Status = pair.Value.Status;
            if (pair.Value.ClosedDay is not null) proposal.ClosedDay = pair.Value.ClosedDay;
        }

        var ordered = order.Select(id => found[id])
            .OrderBy(p => p.SourceRef?.SwipeIndex ?? 0)
            .ThenBy(p => p.SourceRef?.MessageId ?? "", StringComparer.InvariantCulture)
            .ThenBy(p => p.Id, StringComparer.InvariantCulture)
            .ToList();

        var activePerAgent = new Dictionary<string, int>(StringComparer.Ordinal);
        var activeTotal = 0;
        var result = new List<AgendaProposal>();
        foreach (var proposal in ordered)
        {
            if (proposal.Status == "active")
            {
                activePerAgent.TryGetValue(proposal.AgentId, out var perAgent);
                if (activeTotal >= MaxActiveTotal || perAgent >= MaxActivePerAgent) continue;
                activePerAgent[proposal.AgentId] = perAgent + 1;
                activeTotal += 1;
            }
            result.Add(proposal);
        }
        return result;
    }

    // ── Hooks / tick / sanitize / tool definitions ───────────────────────────

    static string Clip(string text, int maxChars)
    {
        if (text.Length <= maxChars) return text;
        if (maxChars <= 1) return text[..Math.Max(0, maxChars)];
        return text[..(maxChars - 1)].TrimEnd() + "…";
    }

    public static IReadOnlyList<string> Hooks(
        IReadOnlyList<AgendaProposal> proposals,
        IReadOnlyList<AgendaPresenceView> presence,
        string scope,
        string? holderId = null,
        double? nowDay = null,
        int maxChars = AgendaBlockMax)
    {
        string? PlaceOf(string agentId)
        {
            foreach (var view in presence)
                if (view.AgentId == agentId && view.Present != false && view.Confirmed != false) return view.PlaceId;
            return null;
        }

        var hooks = proposals
            .Where(p => p.Status == "active")
            .Where(p => scope == "gm"
                || (scope == "actor" && holderId is not null && p.AgentId == holderId)
                || (scope != "gm" && scope != "actor" && p.Visibility == "public"))
            .Select(p =>
            {
                var place = !string.IsNullOrEmpty(p.TargetPlaceId) ? p.TargetPlaceId : PlaceOf(p.AgentId);
                var due = p.DueDay is double dueDay
                    ? nowDay is double now && now > dueDay ? $" due day {JsNum(dueDay)} overdue" : $" due day {JsNum(dueDay)}"
                    : "";
                var target = string.Join(" ", new[]
                {
                    !string.IsNullOrEmpty(p.TargetHolderId) ? $"with {p.TargetHolderId}" : "",
                    !string.IsNullOrEmpty(p.TargetFactId) ? $"fact {p.TargetFactId}" : "",
                    !string.IsNullOrEmpty(p.TargetObligationId) ? $"obligation {p.TargetObligationId}" : "",
                }.Where(part => part.Length > 0));
                var text = $"{p.AgentId} {p.GoalKind}{(!string.IsNullOrEmpty(place) ? $" at {place}" : "")}{(!string.IsNullOrEmpty(target) ? $" {target}" : "")}{due}";
                return new AgendaHook(p.Id, p.AgentId, p.GoalKind, p.Visibility, p.DueDay, text, p.Priority ?? 0);
            })
            .OrderByDescending(h => h.Priority)
            .ThenBy(h => h.DueDay ?? 9007199254740991.0)
            .ThenBy(h => h.AgentId, StringComparer.InvariantCulture)
            .ThenBy(h => h.AgendaId, StringComparer.InvariantCulture)
            .ToList();
        if (hooks.Count == 0) return Array.Empty<string>();
        var prefix = scope == "gm" ? "AGENDA_HOOKS (gm):"
            : scope == "player" ? "AGENDA_HOOKS (public):"
            : $"AGENDA (actor {holderId ?? "?"}):";
        var full = $"{prefix} {string.Join("; ", hooks.Select(h => h.Text))}.";
        return new[] { Clip(full, maxChars) };
    }

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(System.Globalization.CultureInfo.InvariantCulture)
            : value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

    public static string AgendaExpiredEventId(string agendaId, double dueDay) =>
        $"ev:S3:agenda.expired:{agendaId}:{JsNum(dueDay)}";

    public static AgendaTickResult TickAgendas(IReadOnlyList<AgendaProposal> agendas, double day)
    {
        var closed = new List<AgendaClosed>();
        var events = new List<AgendaTickEvent>();
        foreach (var agenda in agendas.OrderBy(a => a.Id, StringComparer.InvariantCulture).ToList())
        {
            if (agenda.Status != "active" || agenda.DueDay is not double dueDay) continue;
            if (dueDay + 1 != day) continue;
            closed.Add(new AgendaClosed(agenda.Id, day));
            events.Add(new AgendaTickEvent("agenda.expired", new JsonObject
            {
                ["agendaId"] = agenda.Id,
                ["agentId"] = agenda.AgentId,
                ["goalKind"] = agenda.GoalKind,
                ["dueDay"] = dueDay,
                ["closedDay"] = day,
                ["status"] = "failed",
                ["eventId"] = AgendaExpiredEventId(agenda.Id, dueDay),
            }));
        }
        return new AgendaTickResult(closed, events);
    }

    public static JsonObject SanitizeAgendaExtraFields(JsonObject extra)
    {
        if (extra["agendaProposals"] is not JsonArray proposals) return JsonRecord.CloneObject(extra);
        var output = JsonRecord.CloneObject(extra);
        var mapped = new JsonArray();
        foreach (var entry in proposals)
        {
            if (entry is not JsonObject obj) continue;
            if (Str(obj["visibility"]) != "public") continue;
            var item = new JsonObject();
            if (obj.ContainsKey("id")) item["id"] = obj["id"]?.DeepCloneNode();
            if (obj.ContainsKey("agentId")) item["agentId"] = obj["agentId"]?.DeepCloneNode();
            if (obj.ContainsKey("goalKind")) item["goalKind"] = obj["goalKind"]?.DeepCloneNode();
            if (Str(obj["targetPlaceId"]) is string place) item["targetPlaceId"] = place;
            if (Str(obj["targetHolderId"]) is string holder) item["targetHolderId"] = holder;
            if (Num(obj["dueDay"]) is double due) item["dueDay"] = due;
            if (Str(obj["status"]) is string status) item["status"] = status;
            item["visibility"] = "public";
            mapped.Add(item);
        }
        output["agendaProposals"] = mapped;
        if (output["agendaProposalUpdates"] is JsonArray updates)
        {
            var mappedUpdates = new JsonArray();
            foreach (var entry in updates)
            {
                if (entry is not JsonObject obj) continue;
                var item = new JsonObject();
                if (obj.ContainsKey("id")) item["id"] = obj["id"]?.DeepCloneNode();
                if (Str(obj["status"]) is string status) item["status"] = status;
                if (Num(obj["closedDay"]) is double closedDay) item["closedDay"] = closedDay;
                mappedUpdates.Add(item);
            }
            output["agendaProposalUpdates"] = mappedUpdates;
        }
        return output;
    }

    public static JsonArray ToolDefinitions() => JsonNode.Parse("[{\"type\":\"function\",\"function\":{\"name\":\"propose_agenda\",\"description\":\"Propose an NPC agenda (deliver, collect_debt or seek_rumor) with a real agent, target and evidence; the Engine validates and never accepts results or secrets.\",\"parameters\":{\"type\":\"object\",\"additionalProperties\":false,\"required\":[\"agent\",\"goalKind\"],\"properties\":{\"agent\":{\"type\":\"string\"},\"goalKind\":{\"type\":\"string\",\"enum\":[\"deliver\",\"collect_debt\",\"seek_rumor\"]},\"place\":{\"type\":\"string\"},\"target\":{\"type\":\"string\"},\"fact\":{\"type\":\"string\"},\"factSource\":{\"type\":\"string\",\"enum\":[\"story\",\"studioFacts\",\"settingEvidence\"]},\"obligation\":{\"type\":\"string\"},\"dueDay\":{\"type\":\"integer\",\"minimum\":0},\"priority\":{\"type\":\"number\"},\"visibility\":{\"type\":\"string\",\"enum\":[\"public\",\"gm\",\"actor\"]}}}}}]")!.AsArray();

    // ── Server pure helpers (ext/agenda.service.ts) ──────────────────────────

    public static AgendaState? ApplyAgendaTickPending(JsonObject meta, IReadOnlyList<AgendaPendingClose> pending)
    {
        if (pending.Count == 0 || !CheckpointMetadata.IsExtensionEnabled(meta, "S3")) return null;
        var current = NormalizeAgendaState(meta["gameAgenda"]);
        var overrides = new Dictionary<string, AgendaOverride>(StringComparer.Ordinal);
        if (current.Overrides is not null)
            foreach (var pair in current.Overrides) overrides[pair.Key] = pair.Value;
        var changed = false;
        foreach (var entry in pending)
        {
            if (overrides.TryGetValue(entry.Id, out var existing)
                && existing.Status == entry.Status && existing.ClosedDay == entry.ClosedDay) continue;
            overrides[entry.Id] = new AgendaOverride(entry.Status, entry.ClosedDay);
            changed = true;
        }
        var lastTickDay = Math.Max(current.LastTickDay ?? 0, pending.Max(p => p.ClosedDay));
        if (!changed && current.LastTickDay == lastTickDay) return null;
        return current with { Overrides = overrides, LastTickDay = lastTickDay };
    }

    static AgendaSourceRef? RemapRef(
        AgendaSourceRef? sourceRef,
        string? chatId,
        IReadOnlyDictionary<string, string> messageIdMap,
        IReadOnlyDictionary<string, long> swipeIndexMap,
        ref bool changed)
    {
        if (sourceRef is null) return null;
        var messageId = sourceRef.MessageId ?? "";
        if (messageId.Length == 0)
        {
            if (string.IsNullOrEmpty(chatId) || string.IsNullOrEmpty(sourceRef.ChatId)) return sourceRef;
            changed = true;
            return sourceRef with { ChatId = chatId };
        }
        if (messageIdMap.Count == 0) return sourceRef;
        if (!messageIdMap.TryGetValue(messageId, out var nextId)) return null;
        var swipe = swipeIndexMap.TryGetValue($"{messageId}:{sourceRef.SwipeIndex ?? 0}", out var mapped)
            ? mapped
            : sourceRef.SwipeIndex ?? 0;
        changed = true;
        return sourceRef with
        {
            ChatId = string.IsNullOrEmpty(chatId) ? sourceRef.ChatId : chatId,
            MessageId = nextId,
            SwipeIndex = swipe,
        };
    }

    public static AgendaState? RemapAgendaStateForBranch(
        JsonNode? raw,
        string? chatId,
        IReadOnlyDictionary<string, string> messageIdMap,
        IReadOnlyDictionary<string, long> swipeIndexMap)
    {
        var state = NormalizeAgendaState(raw);
        var changed = false;
        var agendas = new List<AgendaProposal>();
        foreach (var agenda in state.Agendas)
        {
            var remapped = RemapRef(agenda.SourceRef, chatId, messageIdMap, swipeIndexMap, ref changed);
            if (agenda.SourceRef is not null && remapped is null)
            {
                changed = true;
                continue;
            }
            agendas.Add(remapped is not null && !ReferenceEquals(remapped, agenda.SourceRef)
                ? agenda.CloneWithSourceRef(remapped)
                : agenda);
        }
        var presence = new List<AgendaPresenceView>();
        foreach (var record in state.Presence)
        {
            var remapped = RemapRef(record.SourceRef, chatId, messageIdMap, swipeIndexMap, ref changed);
            if (record.SourceRef is not null && remapped is null)
            {
                changed = true;
                continue;
            }
            if (remapped is not null && !ReferenceEquals(remapped, record.SourceRef))
            {
                var copy = record.Clone();
                copy.SourceRef = remapped;
                presence.Add(copy);
            }
            else presence.Add(record);
        }
        if (!changed) return null;
        return state with { Agendas = agendas, Presence = presence };
    }

    public static AgendaState ApplyAgendaSetEdit(JsonObject meta, JsonArray? agendasInput, JsonArray? presenceInput)
    {
        var current = NormalizeAgendaState(meta["gameAgenda"]);
        var agendas = current.Agendas;
        if (agendasInput is not null)
        {
            var list = new List<AgendaProposal>();
            foreach (var item in agendasInput)
            {
                if (item is not JsonObject obj) continue;
                var entry = ParseProposal(obj);
                entry.Status = Str(obj["status"]) ?? "active";
                entry.Visibility = Str(obj["visibility"]) ?? "gm";
                entry.Source = "god";
                list.Add(entry);
            }
            agendas = list;
        }
        var presence = current.Presence;
        if (presenceInput is not null)
        {
            var list = new List<AgendaPresenceView>();
            foreach (var item in presenceInput)
            {
                if (item is not JsonObject obj) continue;
                var entry = ParsePresence(obj);
                entry.Source = Str(obj["source"]) ?? "manual";
                list.Add(entry);
            }
            presence = list;
        }
        return NormalizeAgendaState(StateToJson(current with { Agendas = agendas, Presence = presence }));
    }

    public static JsonObject PublicAgendaDto(IReadOnlyList<AgendaProposal> proposals, IReadOnlyList<AgendaPresenceView> presence)
    {
        var hooks = new JsonArray();
        foreach (var proposal in proposals.Where(p => p.Visibility == "public"))
        {
            var item = new JsonObject { ["id"] = proposal.Id, ["agentId"] = proposal.AgentId, ["goalKind"] = proposal.GoalKind };
            if (proposal.DueDay is not null) item["dueDay"] = proposal.DueDay.Value;
            item["status"] = proposal.Status;
            hooks.Add(item);
        }
        var presenceOut = new JsonArray();
        foreach (var view in presence.Where(v => v.Confirmed != false && !string.IsNullOrEmpty(v.PlaceId)))
        {
            var item = new JsonObject { ["agentId"] = view.AgentId, ["placeId"] = view.PlaceId };
            if (view.LastSeenDay is not null) item["lastSeenDay"] = view.LastSeenDay.Value;
            if (view.LastSeenPlaceId is not null) item["lastSeenPlaceId"] = view.LastSeenPlaceId;
            presenceOut.Add(item);
        }
        return new JsonObject { ["hooksPublished"] = hooks, ["presence"] = presenceOut };
    }

    public static JsonObject PublicJournalAgendaDto(
        IReadOnlyList<AgendaProposal> proposals,
        IReadOnlyList<AgendaPresenceView> presence,
        JsonObject? meta,
        IReadOnlyDictionary<string, string>? knownRoleNames = null,
        IReadOnlyDictionary<string, string>? placeNames = null)
    {
        var known = new Dictionary<string, string>(StringComparer.Ordinal);
        if (meta?["gameNpcs"] is JsonArray npcs)
        {
            foreach (var item in npcs)
            {
                if (item is not JsonObject npc) continue;
                if (Str(npc["id"]) is not { } id || Str(npc["name"]) is not { } name) continue;
                known[$"npc:{id}"] = name;
                if (Str(npc["worldId"]) is { Length: > 0 } worldId) known[$"npc:{worldId}"] = name;
            }
        }
        if (knownRoleNames is not null)
        {
            foreach (var pair in knownRoleNames)
            {
                if (string.IsNullOrEmpty(pair.Key) || pair.Value.Trim().Length == 0) continue;
                var key = pair.Key.StartsWith("npc:", StringComparison.Ordinal) ? pair.Key : $"npc:{pair.Key}";
                known[key] = pair.Value.Trim();
            }
        }
        var hooks = new JsonArray();
        foreach (var proposal in proposals.Where(p => p.Visibility == "public"))
        {
            var item = new JsonObject { ["id"] = proposal.Id, ["agentId"] = proposal.AgentId };
            if (known.TryGetValue(proposal.AgentId, out var agentName)) item["agentName"] = agentName;
            item["goalKind"] = proposal.GoalKind;
            if (proposal.DueDay is not null) item["dueDay"] = proposal.DueDay.Value;
            item["status"] = proposal.Status;
            hooks.Add(item);
        }
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var presenceRows = new List<JsonObject>();
        foreach (var view in presence)
        {
            if (view.Confirmed == false) continue;
            if (string.IsNullOrEmpty(view.AgentId) || !view.AgentId.StartsWith("npc:", StringComparison.Ordinal)) continue;
            if (!known.TryGetValue(view.AgentId, out var name)) continue;
            var placeId = !string.IsNullOrEmpty(view.PlaceId) ? view.PlaceId : view.LastSeenPlaceId;
            if (string.IsNullOrEmpty(placeId)) continue;
            if (!seen.Add(view.AgentId)) continue;
            var item = new JsonObject { ["agentId"] = view.AgentId, ["name"] = name, ["placeId"] = placeId };
            if (placeNames is not null && placeNames.TryGetValue(placeId!, out var placeName)) item["placeName"] = placeName;
            item["present"] = view.Present == true && view.Remote != true;
            if (view.LastSeenDay is not null) item["lastSeenDay"] = view.LastSeenDay.Value;
            if (view.LastSeenPlaceId is not null) item["lastSeenPlaceId"] = view.LastSeenPlaceId;
            presenceRows.Add(item);
        }
        var sortedPresence = new JsonArray();
        foreach (var item in presenceRows
            .OrderByDescending(r => r["present"]!.GetValue<bool>() ? 1 : 0)
            .ThenBy(r => r["name"]!.GetValue<string>(), StringComparer.InvariantCulture))
            sortedPresence.Add(item);
        return new JsonObject { ["hooksPublished"] = hooks, ["presence"] = sortedPresence };
    }
}

internal static class AgendaProposalCloneExtensions
{
    internal static AgendaProposal CloneWithSourceRef(this AgendaProposal proposal, AgendaSourceRef sourceRef)
    {
        var copy = proposal.Clone();
        copy.SourceRef = sourceRef;
        return copy;
    }

    internal static JsonNode? DeepCloneNode(this JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());
}
