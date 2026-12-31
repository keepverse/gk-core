using System.Text.Json.Nodes;
using FusionRpg.Core.Agenda;
using Xunit;

namespace FusionRpg.Core.Tests.Agenda;

/// <summary>
/// W8 T8.2e-2 parity with snapshot <c>shared/features/ext/agenda/proposals.ts</c>
/// (structured fold, hooks, tick, sanitize, normalize, tool definition) and the pure
/// helpers of <c>ext/agenda.service.ts</c> (tick pending, branch remap, set edit,
/// public/journal DTOs). Golden vectors executed from the snapshot TypeScript under
/// Node 25 (U3). D11: prose [agenda:] tag parsing/redaction is not ported.
/// </summary>
public class AgendaCoreTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static AgendaSourceRef Ref(string? chatId = null, string? messageId = null, long? swipe = null, string? owner = null) =>
        new(chatId, messageId, swipe, owner);

    static AgendaProposal Proposal(
        string id, string agentId, string goalKind, string status = "active", string? visibility = "public",
        string? place = null, string? holder = null, string? fact = null, string? factSource = null,
        string? obligation = null, double? dueDay = null, double? priority = null, AgendaSourceRef? sourceRef = null)
        => new()
        {
            Id = id, AgentId = agentId, GoalKind = goalKind, Status = status, Visibility = visibility,
            TargetPlaceId = place, TargetHolderId = holder, TargetFactId = fact, TargetFactSource = factSource,
            TargetObligationId = obligation, DueDay = dueDay, Priority = priority, SourceRef = sourceRef,
        };

    [Fact]
    public void Normalize_state_filters_invalid_entries_and_keeps_overrides_and_tick_day()
    {
        Assert.Equal(250, AgendaCore.AgendaBlockMax);
        Assert.Equal(2, AgendaCore.MaxActivePerAgent);
        Assert.Equal(64, AgendaCore.MaxActiveTotal);

        var empty = AgendaCore.NormalizeAgendaState(null);
        Assert.Equal(1, empty.Version);
        Assert.Empty(empty.Agendas);
        Assert.Empty(empty.Presence);
        Assert.Null(empty.Overrides);
        Assert.Null(empty.LastTickDay);
        Assert.Empty(AgendaCore.NormalizeAgendaState(JsonValue.Create("bad")).Agendas);

        var messy = AgendaCore.NormalizeAgendaState(Obj("""
        {"version":9,"agendas":[{"id":"a","agentId":"npc:1","goalKind":"deliver"},{"id":"x","agentId":"npc:2","goalKind":"bogus"},{"agentId":"npc:1","goalKind":"deliver"},null],"presence":[{"agentId":"npc:1","placeId":"gate","source":"town"},{"agentId":"npc:1"},5],"overrides":{"a":{"status":"done"}},"lastTickDay":4}
        """));
        Assert.Equal(1, messy.Version);
        Assert.Equal("a", Assert.Single(messy.Agendas).Id);
        Assert.Equal("gate", Assert.Single(messy.Presence).PlaceId);
        Assert.Equal("done", messy.Overrides!["a"].Status);
        Assert.Equal(4, messy.LastTickDay);

        var lenient = AgendaCore.NormalizeAgendaState(Obj("{\"overrides\":[],\"lastTickDay\":\"3\",\"agendas\":\"x\",\"presence\":{}}"));
        Assert.Empty(lenient.Agendas);
        Assert.Empty(lenient.Presence);
        Assert.Null(lenient.Overrides);
        Assert.Null(lenient.LastTickDay);
    }

    [Fact]
    public void Fold_structured_replies_metadata_overrides_updates_order_and_caps_match_golden()
    {
        var replies = new[]
        {
            new AgendaReply(Ref("c1", "m1", 0), Obj("""
            {"agendaProposals":[
              {"id":"p2","agentId":"npc:a","goalKind":"deliver","targetPlaceId":"gate","targetHolderId":"npc:b","dueDay":3,"priority":5,"status":"active","visibility":"public","sourceRef":{"messageId":"m1","swipeIndex":0}},
              {"id":"p1","agentId":"npc:a","goalKind":"seek_rumor","targetFactId":"f1","targetFactSource":"story","priority":1,"status":"active","visibility":"gm"},
              {"id":"bad1","agentId":"npc:a","goalKind":"nope"},
              {"id":"bad2","agentId":5,"goalKind":"deliver"}
            ],
            "agendaProposalUpdates":[{"id":"p2","status":"done","closedDay":2},{"bad":1},{"id":"nope","status":"failed"}]}
            """)),
            new AgendaReply(Ref("c1", "m0", 2), Obj("""
            {"agendaProposals":[{"id":"p1","agentId":"npc:a","goalKind":"collect_debt","status":"active","visibility":"actor","dueDay":5,"sourceRef":{"messageId":"m0","swipeIndex":2}}]}
            """)),
            new AgendaReply(Ref("m2", "m2", 1), new JsonObject()),
        };
        var metadata = new[]
        {
            Proposal("p3", "npc:b", "deliver", status: "active", visibility: "gm", priority: 2, sourceRef: Ref(null, "md", 0)),
            Proposal("bad", "npc:b", "bogus", status: "active", visibility: "gm"),
            Proposal("p4", "npc:b", "deliver", status: "done", visibility: "public"),
            Proposal("p2", "npc:a", "deliver", status: "active", visibility: "gm"),
        };
        var overrides = new Dictionary<string, AgendaOverride>
        {
            ["p2"] = new("blocked", 8),
            ["missing"] = new("done"),
            ["p4"] = new("failed"),
        };
        var folded = AgendaCore.FoldAgendaProposals(replies, null, new AgendaFoldOptions(metadata, overrides));
        Assert.Equal(new[] { "p2", "p4", "p3", "p1" }, folded.Select(p => p.Id).ToArray());

        var p2 = folded[0];
        Assert.Equal(("npc:a", "deliver", "done", "gm", 3.0, 5.0, 2.0),
            (p2.AgentId, p2.GoalKind, p2.Status, p2.Visibility, p2.DueDay, p2.Priority, p2.ClosedDay));
        Assert.Equal(("gate", "npc:b"), (p2.TargetPlaceId, p2.TargetHolderId));
        Assert.Equal(("", "", 0L, "S3"), (p2.SourceRef!.MessageId, p2.SourceRef.ChatId, p2.SourceRef.SwipeIndex, p2.SourceRef.Owner));

        var p4 = folded[1];
        Assert.Equal(("failed", "public", (double?)null), (p4.Status, p4.Visibility, p4.DueDay));
        Assert.Equal(("", "", 0L, "S3"), (p4.SourceRef!.MessageId, p4.SourceRef.ChatId, p4.SourceRef.SwipeIndex, p4.SourceRef.Owner));
        Assert.Null(p4.ClosedDay);

        var p3 = folded[2];
        Assert.Equal(("npc:b", "deliver", 2.0, "active", "gm", "md", 0L),
            (p3.AgentId, p3.GoalKind, p3.Priority, p3.Status, p3.Visibility, p3.SourceRef!.MessageId, p3.SourceRef.SwipeIndex));
        Assert.Null(p3.SourceRef.ChatId);

        var p1 = folded[3];
        Assert.Equal(("npc:a", "collect_debt", "f1", "story", 1.0, "active", "actor", 5.0),
            (p1.AgentId, p1.GoalKind, p1.TargetFactId, p1.TargetFactSource, p1.Priority, p1.Status, p1.Visibility, p1.DueDay));
        Assert.Equal(("m0", 2L), (p1.SourceRef!.MessageId, p1.SourceRef.SwipeIndex));

        var live = AgendaCore.FoldAgendaProposals(replies, sourceRef => sourceRef.MessageId != "m1");
        var only = Assert.Single(live);
        Assert.Equal(("p1", "collect_debt", 5.0, "actor", "m0"), (only.Id, only.GoalKind, only.DueDay, only.Visibility, only.SourceRef!.MessageId));

        var capped = AgendaCore.FoldAgendaProposals(new[]
        {
            new AgendaReply(Ref(null, "m", 0), Obj("""
            {"agendaProposals":[
              {"id":"a1","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"public"},
              {"id":"a2","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"public"},
              {"id":"a3","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"public"},
              {"id":"b1","agentId":"npc:b","goalKind":"deliver","status":"done","visibility":"public"},
              {"id":"b2","agentId":"npc:b","goalKind":"deliver","status":"active","visibility":"public"}
            ]}
            """)),
        });
        Assert.Equal(new[] { "a1", "a2", "b1", "b2" }, capped.Select(p => p.Id).ToArray());
    }

    static IReadOnlyList<AgendaProposal> HookProposals() => new[]
    {
        Proposal("p1", "npc:a", "deliver", "active", "public", place: "gate", dueDay: 5, priority: 3),
        Proposal("p2", "npc:b", "collect_debt", "active", "gm", holder: "npc:c", dueDay: 2, priority: 5),
        Proposal("p3", "npc:b", "seek_rumor", "active", "actor", fact: "fact1", obligation: "ob1", priority: 5),
        Proposal("p4", "npc:a", "deliver", "done", "public"),
        Proposal("p5", "npc:a", "deliver", "active", "public", priority: 5),
    };

    static IReadOnlyList<AgendaPresenceView> HookPresence() => new[]
    {
        new AgendaPresenceView { AgentId = "npc:a", PlaceId = "home", Source = "town", Present = true, Confirmed = true },
        new AgendaPresenceView { AgentId = "npc:b", PlaceId = "market", Source = "town", Present = true, Confirmed = false },
        new AgendaPresenceView { AgentId = "npc:b", PlaceId = "hidden", Source = "manual", Confirmed = true },
    };

    [Fact]
    public void Hooks_scopes_presence_due_targets_sort_and_clip_match_golden()
    {
        var proposals = HookProposals();
        var presence = HookPresence();
        Assert.Equal(new[] { "AGENDA_HOOKS (gm): npc:b collect_debt at hidden with npc:c due day 2 overdue; npc:a deliver at home; npc:b seek_rumor at hidden fact fact1 obligation ob1; npc:a deliver at gate due day 5." },
            AgendaCore.Hooks(proposals, presence, "gm", nowDay: 4).ToArray());
        Assert.Equal(new[] { "AGENDA_HOOKS (public): npc:a deliver at home; npc:a deliver at gate due day 5." },
            AgendaCore.Hooks(proposals, presence, "player", nowDay: 4).ToArray());
        Assert.Equal(new[] { "AGENDA (actor npc:b): npc:b collect_debt at hidden with npc:c due day 2; npc:b seek_rumor at hidden fact fact1 obligation ob1." },
            AgendaCore.Hooks(proposals, presence, "actor", "npc:b").ToArray());
        Assert.Equal(new[] { "AGENDA_HOOKS (gm): npc:b collect_debt a…" },
            AgendaCore.Hooks(proposals, presence, "gm", maxChars: 40).ToArray());
        Assert.Empty(AgendaCore.Hooks(new[] { proposals[3] }, Array.Empty<AgendaPresenceView>(), "gm"));
    }

    [Fact]
    public void Tick_and_sanitize_and_tool_definition_match_golden()
    {
        Assert.Equal("ev:S3:agenda.expired:p2:2", AgendaCore.AgendaExpiredEventId("p2", 2));
        var tick = AgendaCore.TickAgendas(HookProposals(), 3);
        var closed = Assert.Single(tick.Closed);
        Assert.Equal(("p2", 3.0), (closed.Id, closed.ClosedDay));
        var expired = Assert.Single(tick.Events);
        Assert.Equal("agenda.expired", expired.Kind);
        Assert.Equal("p2", expired.Data["agendaId"]!.GetValue<string>());
        Assert.Equal("npc:b", expired.Data["agentId"]!.GetValue<string>());
        Assert.Equal("collect_debt", expired.Data["goalKind"]!.GetValue<string>());
        Assert.Equal(2, expired.Data["dueDay"]!.GetValue<double>());
        Assert.Equal(3, expired.Data["closedDay"]!.GetValue<double>());
        Assert.Equal("failed", expired.Data["status"]!.GetValue<string>());
        Assert.Equal("ev:S3:agenda.expired:p2:2", expired.Data["eventId"]!.GetValue<string>());
        var wrongDay = AgendaCore.TickAgendas(HookProposals(), 4);
        Assert.Empty(wrongDay.Closed);
        Assert.Empty(wrongDay.Events);

        var sanitized = AgendaCore.SanitizeAgendaExtraFields(Obj("""
        {"keep":1,"agendaProposals":[
          {"id":"a","agentId":"npc:a","goalKind":"deliver","visibility":"public","targetPlaceId":"g","targetHolderId":"h","targetFactId":"secret","dueDay":3,"status":"active","priority":4,"sourceRef":{"x":1},"extraField":"drop"},
          {"id":"b","agentId":"npc:b","goalKind":"deliver","visibility":"gm"}
        ],"agendaProposalUpdates":[{"id":"a","status":"done","closedDay":2,"extra":1}],"other":true}
        """));
        Assert.Equal(1, sanitized["keep"]!.GetValue<int>());
        Assert.True(sanitized["other"]!.GetValue<bool>());
        var publicEntry = Assert.Single(sanitized["agendaProposals"]!.AsArray());
        Assert.Equal("a", publicEntry!["id"]!.GetValue<string>());
        Assert.Equal("public", publicEntry["visibility"]!.GetValue<string>());
        Assert.Equal("g", publicEntry["targetPlaceId"]!.GetValue<string>());
        Assert.Equal("h", publicEntry["targetHolderId"]!.GetValue<string>());
        Assert.Equal(3, publicEntry["dueDay"]!.GetValue<double>());
        Assert.Null(publicEntry["targetFactId"]);
        Assert.Null(publicEntry["priority"]);
        Assert.Null(publicEntry["sourceRef"]);
        Assert.Null(publicEntry["extraField"]);
        var updateEntry = Assert.Single(sanitized["agendaProposalUpdates"]!.AsArray());
        Assert.Equal("done", updateEntry!["status"]!.GetValue<string>());
        Assert.Equal(2, updateEntry["closedDay"]!.GetValue<double>());
        Assert.Null(updateEntry["extra"]);

        var noProposals = AgendaCore.SanitizeAgendaExtraFields(Obj("{\"x\":1,\"agendaProposalUpdates\":[{\"id\":\"a\",\"status\":\"done\"}]}"));
        Assert.Equal(1, noProposals["x"]!.GetValue<int>());
        Assert.Equal("a", noProposals["agendaProposalUpdates"]![0]!["id"]!.GetValue<string>());

        var tools = AgendaCore.ToolDefinitions();
        var definition = Assert.Single(tools);
        var fn = definition!["function"]!;
        Assert.Equal("propose_agenda", fn["name"]!.GetValue<string>());
        Assert.Equal(new[] { "agent", "goalKind" }, fn["parameters"]!["required"]!.AsArray().Select(v => v!.GetValue<string>()).ToArray());
        Assert.False(fn["parameters"]!["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(3, fn["parameters"]!["properties"]!["goalKind"]!["enum"]!.AsArray().Count);
        Assert.Equal(10, fn["parameters"]!["properties"]!.AsObject().Count);
    }

    [Fact]
    public void Tick_pending_applies_overrides_idempotently_and_requires_s3()
    {
        var metaOn = Obj("{\"gameExtensions\":{\"S3\":true}}");
        Assert.Null(AgendaCore.ApplyAgendaTickPending(new JsonObject(), new[] { new AgendaPendingClose("p", "failed", 2) }));

        var first = AgendaCore.ApplyAgendaTickPending(metaOn, new[] { new AgendaPendingClose("p", "failed", 2) })!;
        Assert.Equal("failed", first.Overrides!["p"].Status);
        Assert.Equal(2, first.Overrides["p"].ClosedDay);
        Assert.Equal(2, first.LastTickDay);

        var existing = Obj("{\"gameExtensions\":{\"S3\":true},\"gameAgenda\":{\"version\":1,\"agendas\":[],\"presence\":[],\"overrides\":{\"p\":{\"status\":\"failed\",\"closedDay\":2}},\"lastTickDay\":2}}");
        Assert.Null(AgendaCore.ApplyAgendaTickPending(existing, new[] { new AgendaPendingClose("p", "failed", 2) }));
        existing["gameAgenda"]!["lastTickDay"] = 1;
        Assert.Equal(2, AgendaCore.ApplyAgendaTickPending(existing, new[] { new AgendaPendingClose("p", "failed", 2) })!.LastTickDay);
        existing["gameAgenda"]!["lastTickDay"] = 5;
        Assert.Null(AgendaCore.ApplyAgendaTickPending(existing, new[] { new AgendaPendingClose("p", "failed", 2) }));

        var multi = AgendaCore.ApplyAgendaTickPending(metaOn, new[]
        {
            new AgendaPendingClose("q", "done", 3), new AgendaPendingClose("r", "done", 7),
        })!;
        Assert.Equal("done", multi.Overrides!["q"].Status);
        Assert.Equal(7, multi.Overrides["r"].ClosedDay);
        Assert.Equal(7, multi.LastTickDay);
    }

    [Fact]
    public void Remap_branch_rewrites_drops_missing_and_updates_chat_only_refs()
    {
        var stateJson = """
        {"version":1,"agendas":[
          {"id":"a1","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"gm","sourceRef":{"messageId":"m1","swipeIndex":0,"owner":"S3"}},
          {"id":"a2","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"gm","sourceRef":{"messageId":"gone","swipeIndex":1,"owner":"S3"}},
          {"id":"a3","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"gm","sourceRef":{"chatId":"old","owner":"S3"}},
          {"id":"a4","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"gm"},
          {"id":"a5","agentId":"npc:a","goalKind":"deliver","status":"active","visibility":"gm","sourceRef":{"messageId":"m1","swipeIndex":0}}
        ],"presence":[
          {"agentId":"npc:a","placeId":"gate","source":"town","sourceRef":{"messageId":"m1","swipeIndex":0}},
          {"agentId":"npc:b","placeId":"home","source":"town","sourceRef":{"messageId":"gone","swipeIndex":0}},
          {"agentId":"npc:c","placeId":"road","source":"manual"}
        ]}
        """;
        var state = JsonNode.Parse(stateJson);
        Assert.Null(AgendaCore.RemapAgendaStateForBranch(state, null, new Dictionary<string, string>(), new Dictionary<string, long>()));

        var remapped = AgendaCore.RemapAgendaStateForBranch(state, "newChat",
            new Dictionary<string, string> { ["m1"] = "n1" },
            new Dictionary<string, long> { ["m1:0"] = 2 })!;
        Assert.Equal(new[] { "a1", "a3", "a4", "a5" }, remapped.Agendas.Select(a => a.Id).ToArray());
        var a1 = remapped.Agendas[0].SourceRef!;
        Assert.Equal(("n1", 2L, "newChat", "S3"), (a1.MessageId, a1.SwipeIndex, a1.ChatId, a1.Owner));
        var a3 = remapped.Agendas[1].SourceRef!;
        Assert.Equal(("newChat", "S3"), (a3.ChatId, a3.Owner));
        Assert.Null(a3.MessageId);
        Assert.Null(remapped.Agendas[2].SourceRef);
        var a5 = remapped.Agendas[3].SourceRef!;
        Assert.Equal(("n1", 2L, "newChat"), (a5.MessageId, a5.SwipeIndex, a5.ChatId));
        Assert.Null(a5.Owner);
        Assert.Equal(new[] { "npc:a", "npc:c" }, remapped.Presence.Select(p => p.AgentId).ToArray());
        Assert.Equal(("n1", 2L, "newChat"), (remapped.Presence[0].SourceRef!.MessageId, remapped.Presence[0].SourceRef!.SwipeIndex, remapped.Presence[0].SourceRef!.ChatId));

        // Without a message id map, only chat-scoped refs move; message refs are untouched (even dead ones).
        var chatOnly = AgendaCore.RemapAgendaStateForBranch(state, "newChat", new Dictionary<string, string>(), new Dictionary<string, long>())!;
        Assert.Equal(new[] { "a1", "a2", "a3", "a4", "a5" }, chatOnly.Agendas.Select(a => a.Id).ToArray());
        Assert.Equal("gone", chatOnly.Agendas[1].SourceRef!.MessageId);
        Assert.Equal("newChat", chatOnly.Agendas[2].SourceRef!.ChatId);
        Assert.Equal(3, chatOnly.Presence.Count);
        Assert.Null(chatOnly.Presence[0].SourceRef!.ChatId);
    }

    [Fact]
    public void Set_edit_defaults_source_status_visibility_presence_and_preserves_overrides()
    {
        var meta = Obj("""
        {"gameAgenda":{"version":1,"agendas":[{"id":"old","agentId":"npc:o","goalKind":"deliver"}],"presence":[],"overrides":{"old":{"status":"done"}},"lastTickDay":3}}
        """);
        var edited = AgendaCore.ApplyAgendaSetEdit(meta, JsonNode.Parse("""
        [{"id":"n1","agentId":"npc:a","goalKind":"deliver","targetPlaceId":"g","sourceRef":{"messageId":"m"}},{"id":"n2","agentId":"npc:b","goalKind":"collect_debt","status":"blocked"}]
        """)!.AsArray(), null);
        Assert.Equal(new[] { "n1", "n2" }, edited.Agendas.Select(a => a.Id).ToArray());
        var n1 = edited.Agendas[0];
        Assert.Equal(("npc:a", "deliver", "g", "active", "gm", "god", "m"), (n1.AgentId, n1.GoalKind, n1.TargetPlaceId, n1.Status, n1.Visibility, n1.Source, n1.SourceRef!.MessageId));
        var n2 = edited.Agendas[1];
        Assert.Equal(("blocked", "gm", "god"), (n2.Status, n2.Visibility, n2.Source));
        Assert.Empty(edited.Presence);
        Assert.Equal("done", edited.Overrides!["old"].Status);
        Assert.Equal(3, edited.LastTickDay);

        var presenceEdited = AgendaCore.ApplyAgendaSetEdit(new JsonObject(), null, JsonNode.Parse("""
        [{"agentId":"npc:a","placeId":"gate","source":"town"},{"agentId":"npc:b","placeId":"home"}]
        """)!.AsArray());
        Assert.Equal(new[] { "town", "manual" }, presenceEdited.Presence.Select(p => p.Source).ToArray());
        Assert.Empty(presenceEdited.Agendas);
    }

    [Fact]
    public void Public_and_journal_dtos_redact_private_hooks_and_unknown_presence()
    {
        var proposals = HookProposals();
        var presence = new[]
        {
            new AgendaPresenceView { AgentId = "npc:a", PlaceId = "gate", Source = "town", Present = true, Confirmed = true, LastSeenDay = 2, LastSeenPlaceId = "old" },
            new AgendaPresenceView { AgentId = "npc:b", PlaceId = "market", Source = "town", Present = false, Confirmed = false },
        };
        var publicDto = AgendaCore.PublicAgendaDto(proposals, presence);
        Assert.Equal(new[] { "p1", "p4", "p5" }, publicDto["hooksPublished"]!.AsArray().Select(h => h!["id"]!.GetValue<string>()).ToArray());
        Assert.Equal(5, publicDto["hooksPublished"]![0]!["dueDay"]!.GetValue<double>());
        Assert.Null(publicDto["hooksPublished"]![1]!["dueDay"]);
        var publicPresence = Assert.Single(publicDto["presence"]!.AsArray());
        Assert.Equal(("npc:a", "gate", 2.0, "old"),
            (publicPresence!["agentId"]!.GetValue<string>(), publicPresence["placeId"]!.GetValue<string>(), publicPresence["lastSeenDay"]!.GetValue<double>(), publicPresence["lastSeenPlaceId"]!.GetValue<string>()));
        Assert.Null(publicPresence["present"]);

        var meta = Obj("{\"gameNpcs\":[{\"id\":\"a\",\"name\":\"An\",\"worldId\":\"wa\"},{\"id\":\"x\",\"name\":\"\"},{\"id\":\"b\",\"name\":\"Bo\"}]}");
        var journal = AgendaCore.PublicJournalAgendaDto(proposals, presence, meta,
            new Dictionary<string, string> { ["c"] = "Cu" },
            new Dictionary<string, string> { ["gate"] = "The Gate" });
        Assert.Equal("An", journal["hooksPublished"]![0]!["agentName"]!.GetValue<string>());
        Assert.Equal(new[] { "p1", "p4", "p5" }, journal["hooksPublished"]!.AsArray().Select(h => h!["id"]!.GetValue<string>()).ToArray());
        var journalPresence = Assert.Single(journal["presence"]!.AsArray());
        Assert.Equal("An", journalPresence!["name"]!.GetValue<string>());
        Assert.Equal("The Gate", journalPresence["placeName"]!.GetValue<string>());
        Assert.True(journalPresence["present"]!.GetValue<bool>());
        Assert.Equal(2, journalPresence["lastSeenDay"]!.GetValue<double>());
        Assert.Equal("old", journalPresence["lastSeenPlaceId"]!.GetValue<string>());

        var noNpc = AgendaCore.PublicJournalAgendaDto(proposals, presence, new JsonObject());
        Assert.Empty(noNpc["presence"]!.AsArray());
        Assert.Null(noNpc["hooksPublished"]![0]!["agentName"]);
    }
}
