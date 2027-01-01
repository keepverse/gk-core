using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.GameFlow;

/// <summary>
/// Aggregate <-> JsonNode serialization for kernel persistence. Field names
/// keep blueprint spelling (`in_story`, `running_vcmi`, ...) so stored payloads
/// stay readable against the blueprint; the campaign clock is `turn` under D1(a).
/// </summary>
public static class GameFlowSerialization
{
    public static JsonObject CampaignNode(CampaignNode node)
    {
        var result = new JsonObject
        {
            ["id"] = node.Id,
            ["state"] = GameFlowHelpers.CampaignStateName(node.State),
        };
        if (node.Title is not null) result["title"] = node.Title;
        if (node.ClockTurn is not null) result["clock"] = new JsonObject { ["turn"] = node.ClockTurn.Value };
        return result;
    }

    public static CampaignNode ToCampaign(JsonObject node) => new(
        Str(node, "id") ?? "",
        ParseCampaignState(Str(node, "state")),
        Str(node, "title"),
        node["clock"] is JsonObject clock ? IntOf(clock["turn"]) : null);

    public static JsonObject ChatSessionNode(ChatSessionNode node)
    {
        var characters = new JsonArray();
        foreach (var id in node.CharacterIds) characters.Add(id);
        return new JsonObject
        {
            ["id"] = node.Id,
            ["campaignId"] = node.CampaignId,
            ["state"] = GameFlowHelpers.ChatStateName(node.State),
            ["chatRef"] = new JsonObject
            {
                ["chatId"] = node.ChatRef.ChatId,
                ["branchId"] = node.ChatRef.BranchId is null ? null : JsonValue.Create(node.ChatRef.BranchId),
            },
            ["characterIds"] = characters,
            ["activeMapInstanceId"] = node.ActiveMapInstanceId is null ? null : JsonValue.Create(node.ActiveMapInstanceId),
        };
    }

    public static ChatSessionNode ToChatSession(JsonObject node)
    {
        var chatRef = node["chatRef"] as JsonObject ?? new JsonObject();
        var characters = new List<string>();
        if (node["characterIds"] is JsonArray arr)
            foreach (var item in arr) characters.Add(item?.GetValue<string>() ?? "");
        return new ChatSessionNode(
            Str(node, "id") ?? "",
            Str(node, "campaignId") ?? "",
            ParseChatState(Str(node, "state")),
            new ChatRef(Str(chatRef, "chatId") ?? "", Str(chatRef, "branchId")),
            characters,
            Str(node, "activeMapInstanceId"));
    }

    public static JsonObject MapInstanceNode(MapInstanceNode node)
    {
        var result = new JsonObject
        {
            ["id"] = node.Id,
            ["campaignId"] = node.CampaignId,
            ["state"] = GameFlowHelpers.MapStateName(node.State),
            ["mapRef"] = node.MapRef,
        };
        if (node.WorldRef is not null) result["worldRef"] = node.WorldRef;
        if (node.SaveRef is not null) result["saveRef"] = node.SaveRef;
        if (node.HeroTemplateRef is not null) result["heroTemplateRef"] = node.HeroTemplateRef;
        if (node.Runtime is not null)
        {
            var runtime = new JsonObject
            {
                ["sessionId"] = node.Runtime.SessionId,
                ["heartbeatAt"] = node.Runtime.HeartbeatAt,
            };
            if (node.Runtime.Pid is not null) runtime["pid"] = node.Runtime.Pid.Value;
            if (node.Runtime.StartedAt is not null) runtime["startedAt"] = node.Runtime.StartedAt;
            result["runtime"] = runtime;
        }
        return result;
    }

    public static MapInstanceNode ToMapInstance(JsonObject node)
    {
        MapInstanceRuntimeLease? runtime = null;
        if (node["runtime"] is JsonObject r)
        {
            runtime = new MapInstanceRuntimeLease(
                Str(r, "sessionId") ?? "",
                Str(r, "heartbeatAt") ?? "",
                IntOf(r["pid"]),
                Str(r, "startedAt"));
        }
        return new MapInstanceNode(
            Str(node, "id") ?? "",
            Str(node, "campaignId") ?? "",
            ParseMapState(Str(node, "state")),
            Str(node, "mapRef") ?? "",
            Str(node, "worldRef"),
            Str(node, "saveRef"),
            Str(node, "heroTemplateRef"),
            runtime);
    }

    public static JsonObject WorldMapNode(WorldMapNode node)
    {
        var nodes = new JsonArray();
        foreach (var location in node.Nodes)
        {
            var item = new JsonObject { ["id"] = location.Id };
            if (location.Name is not null) item["name"] = location.Name;
            if (location.Kind is not null) item["kind"] = location.Kind;
            if (location.ParentId is not null) item["parentId"] = location.ParentId;
            if (location.Links is not null)
            {
                var links = new JsonArray();
                foreach (var link in location.Links) links.Add(link);
                item["links"] = links;
            }
            nodes.Add(item);
        }
        var result = new JsonObject
        {
            ["id"] = node.Id,
            ["campaignId"] = node.CampaignId,
            ["chatSessionId"] = node.ChatSessionId,
            ["source"] = node.Source,
            ["startingNodeId"] = node.StartingNodeId,
            ["currentNodeId"] = node.CurrentNodeId,
            ["nodes"] = nodes,
        };
        if (node.SourceRevision is not null) result["sourceRevision"] = node.SourceRevision.Value;
        if (node.SyncedAt is not null) result["syncedAt"] = node.SyncedAt;
        return result;
    }

    public static WorldMapNode ToWorldMap(JsonObject node)
    {
        var locations = new List<WorldMapLocationNode>();
        if (node["nodes"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is not JsonObject location) continue;
                IReadOnlyList<string>? links = null;
                if (location["links"] is JsonArray linkArr)
                    links = linkArr.Select(l => l?.GetValue<string>() ?? "").ToArray();
                locations.Add(new WorldMapLocationNode(
                    Str(location, "id") ?? "", Str(location, "name"), Str(location, "kind"), Str(location, "parentId"), links));
            }
        }
        return new WorldMapNode(
            Str(node, "id") ?? "",
            Str(node, "campaignId") ?? "",
            Str(node, "chatSessionId") ?? "",
            Str(node, "source") ?? "",
            Str(node, "startingNodeId") ?? "",
            Str(node, "currentNodeId") ?? "",
            locations,
            LongOf(node["sourceRevision"]),
            Str(node, "syncedAt"));
    }

    public static JsonObject PartyNode(PartyNode node)
    {
        var members = new JsonArray();
        foreach (var member in node.Members)
        {
            members.Add(new JsonObject
            {
                ["characterId"] = member.CharacterId,
                ["role"] = RoleName(member.Role),
                ["active"] = member.Active,
                ["control"] = ControlName(member.Control),
                ["status"] = StatusName(member.Status),
            });
        }
        var result = new JsonObject
        {
            ["id"] = node.Id,
            ["campaignId"] = node.CampaignId,
            ["revision"] = node.Revision,
            ["members"] = members,
        };
        if (node.ChatSessionId is not null) result["chatSessionId"] = node.ChatSessionId;
        if (node.LeaderCharacterId is not null) result["leaderCharacterId"] = node.LeaderCharacterId;
        if (node.FormationSlots is not null)
        {
            var slots = new JsonArray();
            foreach (var slot in node.FormationSlots) slots.Add(slot is null ? null : JsonValue.Create(slot));
            result["formationSlots"] = slots;
        }
        return result;
    }

    public static PartyNode ToParty(JsonObject node)
    {
        var members = new List<PartyMemberNode>();
        if (node["members"] is JsonArray arr)
        {
            foreach (var item in arr)
            {
                if (item is not JsonObject member) continue;
                members.Add(new PartyMemberNode(
                    Str(member, "characterId") ?? "",
                    ParseRole(Str(member, "role")),
                    member["active"]?.GetValue<bool>() ?? false,
                    ParseControl(Str(member, "control")),
                    ParseStatus(Str(member, "status"))));
            }
        }
        IReadOnlyList<string?>? slots = null;
        if (node["formationSlots"] is JsonArray slotArr)
            slots = slotArr.Select(s => s?.GetValue<string>()).ToArray();
        return new PartyNode(
            Str(node, "id") ?? "",
            Str(node, "campaignId") ?? "",
            LongOf(node["revision"]) ?? 1,
            members,
            Str(node, "chatSessionId"),
            Str(node, "leaderCharacterId"),
            slots);
    }

    public static JsonObject EncounterNode(EncounterNode node)
    {
        var result = new JsonObject
        {
            ["id"] = node.Id,
            ["campaignId"] = node.CampaignId,
            ["sourceKind"] = SourceKindName(node.SourceKind),
            ["state"] = EncounterStateName(node.State),
            ["returnHolder"] = HolderNode(node.ReturnHolder),
        };
        if (node.ChatSessionId is not null) result["chatSessionId"] = node.ChatSessionId;
        if (node.MapInstanceId is not null) result["mapInstanceId"] = node.MapInstanceId;
        if (node.SourceRef is not null) result["sourceRef"] = node.SourceRef;
        if (node.SpecDigest is not null) result["specDigest"] = node.SpecDigest;
        if (node.ResultRef is not null) result["resultRef"] = node.ResultRef;
        return result;
    }

    public static EncounterNode ToEncounter(JsonObject node) => new(
        Str(node, "id") ?? "",
        Str(node, "campaignId") ?? "",
        ParseSourceKind(Str(node, "sourceKind")),
        ParseEncounterState(Str(node, "state")),
        ParseHolder(node["returnHolder"] as JsonObject),
        Str(node, "chatSessionId"),
        Str(node, "mapInstanceId"),
        Str(node, "sourceRef"),
        Str(node, "specDigest"),
        Str(node, "resultRef"));

    public static JsonObject AuthorityBinding(AuthorityBinding binding) => new()
    {
        ["chatSessionId"] = binding.ChatSessionId,
        ["holder"] = HolderNode(binding.Holder),
    };

    public static AuthorityBinding ToAuthorityBinding(JsonObject node) => new(
        Str(node, "chatSessionId") ?? "",
        ParseHolder(node["holder"] as JsonObject));

    public static JsonObject HolderNode(AuthorityHolder holder)
    {
        var node = new JsonObject { ["kind"] = GameFlowHelpers.AuthorityKindName(holder.Kind) };
        if (holder is AuthorityHolder.MapInstance m) node["mapInstanceId"] = m.MapInstanceId;
        if (holder is AuthorityHolder.Encounter e) node["encounterId"] = e.EncounterId;
        return node;
    }

    public static AuthorityHolder ParseHolder(JsonObject? node)
    {
        if (node is null) return new AuthorityHolder.None();
        return Str(node, "kind") switch
        {
            "marinara" => new AuthorityHolder.Marinara(),
            "mapInstance" => new AuthorityHolder.MapInstance(Str(node, "mapInstanceId") ?? ""),
            "encounter" => new AuthorityHolder.Encounter(Str(node, "encounterId") ?? ""),
            "suspended" => new AuthorityHolder.Suspended(),
            _ => new AuthorityHolder.None(),
        };
    }

    /// <summary>Serializes a command for intent hashing (blueprint field spellings, turn-based clock).</summary>
    public static JsonObject CommandNode(GameFlowCommand command)
    {
        var node = new JsonObject { ["type"] = command.Type };
        switch (command)
        {
            case GameFlowCommand.CreateCampaign c:
                node["campaignId"] = c.CampaignId;
                if (c.Title is not null) node["title"] = c.Title;
                break;
            case GameFlowCommand.ActivateCampaign c: node["campaignId"] = c.CampaignId; break;
            case GameFlowCommand.SuspendCampaign c: node["campaignId"] = c.CampaignId; break;
            case GameFlowCommand.ResumeCampaign c: node["campaignId"] = c.CampaignId; break;
            case GameFlowCommand.EndCampaign c: node["campaignId"] = c.CampaignId; break;
            case GameFlowCommand.CreateChatSession c:
                node["chatSessionId"] = c.ChatSessionId;
                node["campaignId"] = c.CampaignId;
                node["chatRef"] = new JsonObject
                {
                    ["chatId"] = c.ChatRef.ChatId,
                    ["branchId"] = c.ChatRef.BranchId is null ? null : JsonValue.Create(c.ChatRef.BranchId),
                };
                break;
            case GameFlowCommand.AttachCharacterToSession c:
                node["chatSessionId"] = c.ChatSessionId;
                node["characterId"] = c.CharacterId;
                break;
            case GameFlowCommand.CloseSession c: node["chatSessionId"] = c.ChatSessionId; break;
            case GameFlowCommand.ReturnToStory c: node["chatSessionId"] = c.ChatSessionId; break;
            case GameFlowCommand.CreateParty c:
                node["partyId"] = c.PartyId;
                node["campaignId"] = c.CampaignId;
                if (c.ChatSessionId is not null) node["chatSessionId"] = c.ChatSessionId;
                if (c.LeaderCharacterId is not null) node["leaderCharacterId"] = c.LeaderCharacterId;
                break;
            case GameFlowCommand.InviteMember c:
                node["partyId"] = c.PartyId;
                node["characterId"] = c.CharacterId;
                node["role"] = RoleName(c.Role);
                node["active"] = c.Active;
                break;
            case GameFlowCommand.DismissMember c:
                node["partyId"] = c.PartyId;
                node["characterId"] = c.CharacterId;
                break;
            case GameFlowCommand.SetMemberActive c:
                node["partyId"] = c.PartyId;
                node["characterId"] = c.CharacterId;
                node["active"] = c.Active;
                break;
            case GameFlowCommand.SetLeader c:
                node["partyId"] = c.PartyId;
                node["characterId"] = c.CharacterId;
                break;
            case GameFlowCommand.SetFormation c:
            {
                node["partyId"] = c.PartyId;
                var slots = new JsonArray();
                foreach (var slot in c.Slots) slots.Add(slot is null ? null : JsonValue.Create(slot));
                node["slots"] = slots;
                break;
            }
            case GameFlowCommand.SetControlMode c:
                node["partyId"] = c.PartyId;
                node["characterId"] = c.CharacterId;
                node["mode"] = ControlName(c.Mode);
                break;
            case GameFlowCommand.CreateMapInstance c:
                node["mapInstanceId"] = c.MapInstanceId;
                node["campaignId"] = c.CampaignId;
                node["mapRef"] = c.MapRef;
                if (c.WorldRef is not null) node["worldRef"] = c.WorldRef;
                if (c.SaveRef is not null) node["saveRef"] = c.SaveRef;
                if (c.HeroTemplateRef is not null) node["heroTemplateRef"] = c.HeroTemplateRef;
                break;
            case GameFlowCommand.RequestMapHandoff c:
                node["chatSessionId"] = c.ChatSessionId;
                node["mapInstanceId"] = c.MapInstanceId;
                break;
            case GameFlowCommand.CancelMapHandoff c: node["chatSessionId"] = c.ChatSessionId; break;
            case GameFlowCommand.StartMapRuntime c: node["mapInstanceId"] = c.MapInstanceId; break;
            case GameFlowCommand.SuspendMap c:
                node["mapInstanceId"] = c.MapInstanceId;
                if (c.SaveRef is not null) node["saveRef"] = c.SaveRef;
                break;
            case GameFlowCommand.RecordMapResult c:
                node["mapInstanceId"] = c.MapInstanceId;
                node["result"] = GameFlowHelpers.MapStateName(c.Result);
                if (c.SaveRef is not null) node["saveRef"] = c.SaveRef;
                break;
            case GameFlowCommand.ApplyMapBridgeOutcome c:
                node["mapInstanceId"] = c.MapInstanceId;
                node["result"] = GameFlowHelpers.MapStateName(c.Result);
                node["regenerate"] = c.Regenerate;
                if (c.SaveRef is not null) node["saveRef"] = c.SaveRef;
                break;
            case GameFlowCommand.RegisterWorldMap c:
                node["worldMapId"] = c.WorldMapId;
                node["campaignId"] = c.CampaignId;
                node["chatSessionId"] = c.ChatSessionId;
                node["startingNodeId"] = c.StartingNodeId;
                if (c.Source is not null) node["source"] = c.Source;
                if (c.SourceRevision is not null) node["sourceRevision"] = c.SourceRevision.Value;
                if (c.SyncedAt is not null) node["syncedAt"] = c.SyncedAt;
                node["nodes"] = WorldMapNode(new WorldMapNode(c.WorldMapId, c.CampaignId, c.ChatSessionId, "x", c.StartingNodeId, c.StartingNodeId, c.Nodes))["nodes"]!.DeepCloneCompat();
                break;
            case GameFlowCommand.SelectWorldNode c:
                node["worldMapId"] = c.WorldMapId;
                node["nodeId"] = c.NodeId;
                break;
            case GameFlowCommand.AdvanceCampaignTime c:
                node["campaignId"] = c.CampaignId;
                node["turns"] = c.Turns;
                break;
            case GameFlowCommand.RecordMapRuntimeLease c:
                node["mapInstanceId"] = c.MapInstanceId;
                node["sessionId"] = c.SessionId;
                node["heartbeatAt"] = c.HeartbeatAt;
                if (c.Pid is not null) node["pid"] = c.Pid.Value;
                if (c.StartedAt is not null) node["startedAt"] = c.StartedAt;
                break;
            case GameFlowCommand.HeartbeatMapRuntime c:
                node["mapInstanceId"] = c.MapInstanceId;
                node["sessionId"] = c.SessionId;
                node["heartbeatAt"] = c.HeartbeatAt;
                break;
            case GameFlowCommand.RequestEncounter c:
                node["encounterId"] = c.EncounterId;
                node["campaignId"] = c.CampaignId;
                node["sourceKind"] = SourceKindName(c.SourceKind);
                if (c.ChatSessionId is not null) node["chatSessionId"] = c.ChatSessionId;
                if (c.MapInstanceId is not null) node["mapInstanceId"] = c.MapInstanceId;
                if (c.SourceRef is not null) node["sourceRef"] = c.SourceRef;
                if (c.SpecDigest is not null) node["specDigest"] = c.SpecDigest;
                break;
            case GameFlowCommand.EndEncounter c:
                node["encounterId"] = c.EncounterId;
                if (c.ResultRef is not null) node["resultRef"] = c.ResultRef;
                break;
            case GameFlowCommand.AbandonEncounter c:
                node["encounterId"] = c.EncounterId;
                if (c.Reason is not null) node["reason"] = c.Reason;
                break;
        }
        return node;
    }

    /// <summary>Serializes an event for the outbox (blueprint event payloads, turn-based clock).</summary>
    public static JsonObject EventNode(GameFlowEvent evt)
    {
        var node = new JsonObject { ["type"] = evt.Type };
        switch (evt)
        {
            case GameFlowEvent.CampaignCreated e: node["campaignId"] = e.CampaignId; break;
            case GameFlowEvent.CampaignActivated e: node["campaignId"] = e.CampaignId; break;
            case GameFlowEvent.CampaignSuspended e: node["campaignId"] = e.CampaignId; break;
            case GameFlowEvent.CampaignResumed e: node["campaignId"] = e.CampaignId; break;
            case GameFlowEvent.CampaignEnded e: node["campaignId"] = e.CampaignId; break;
            case GameFlowEvent.SessionCreated e:
                node["chatSessionId"] = e.ChatSessionId;
                node["campaignId"] = e.CampaignId;
                break;
            case GameFlowEvent.SessionCharacterAttached e:
                node["chatSessionId"] = e.ChatSessionId;
                node["characterId"] = e.CharacterId;
                break;
            case GameFlowEvent.SessionAuthorityChanged e:
                node["chatSessionId"] = e.ChatSessionId;
                node["holder"] = HolderNode(e.Holder);
                break;
            case GameFlowEvent.SessionSuspended e:
                node["chatSessionId"] = e.ChatSessionId;
                node["mapInstanceId"] = e.MapInstanceId;
                break;
            case GameFlowEvent.SessionResumed e:
                node["chatSessionId"] = e.ChatSessionId;
                node["mapInstanceId"] = e.MapInstanceId;
                break;
            case GameFlowEvent.SessionClosed e: node["chatSessionId"] = e.ChatSessionId; break;
            case GameFlowEvent.PartyCreated e:
                node["partyId"] = e.PartyId;
                node["campaignId"] = e.CampaignId;
                break;
            case GameFlowEvent.PartyUpdated e:
                node["partyId"] = e.PartyId;
                node["campaignId"] = e.CampaignId;
                node["action"] = e.Action;
                break;
            case GameFlowEvent.MapCreated e:
                node["mapInstanceId"] = e.MapInstanceId;
                node["campaignId"] = e.CampaignId;
                node["mapRef"] = e.MapRef;
                break;
            case GameFlowEvent.MapHandoffRequested e:
                node["chatSessionId"] = e.ChatSessionId;
                node["mapInstanceId"] = e.MapInstanceId;
                node["mapRef"] = e.MapRef;
                break;
            case GameFlowEvent.MapHandoffCancelled e:
                node["chatSessionId"] = e.ChatSessionId;
                node["mapInstanceId"] = e.MapInstanceId;
                node["mapState"] = GameFlowHelpers.MapStateName(e.MapState);
                break;
            case GameFlowEvent.MapRuntimeStarted e:
                node["mapInstanceId"] = e.MapInstanceId;
                node["chatSessionId"] = e.ChatSessionId;
                break;
            case GameFlowEvent.MapSuspended e:
                node["mapInstanceId"] = e.MapInstanceId;
                node["saveRef"] = e.SaveRef is null ? null : JsonValue.Create(e.SaveRef);
                break;
            case GameFlowEvent.MapResultRecorded e:
                node["mapInstanceId"] = e.MapInstanceId;
                node["result"] = GameFlowHelpers.MapStateName(e.Result);
                node["saveRef"] = e.SaveRef is null ? null : JsonValue.Create(e.SaveRef);
                break;
            case GameFlowEvent.WorldMapRegistered e:
                node["worldMapId"] = e.WorldMapId;
                node["campaignId"] = e.CampaignId;
                node["chatSessionId"] = e.ChatSessionId;
                break;
            case GameFlowEvent.WorldMapNodeSelected e:
                node["worldMapId"] = e.WorldMapId;
                node["nodeId"] = e.NodeId;
                break;
            case GameFlowEvent.CampaignClockAdvanced e:
                node["campaignId"] = e.CampaignId;
                node["turns"] = e.Turns;
                node["clock"] = new JsonObject { ["turn"] = e.ClockTurn };
                break;
            case GameFlowEvent.MapRuntimeLeaseRecorded e:
                node["mapInstanceId"] = e.MapInstanceId;
                node["sessionId"] = e.SessionId;
                node["heartbeatAt"] = e.HeartbeatAt;
                if (e.Pid is not null) node["pid"] = e.Pid.Value;
                if (e.StartedAt is not null) node["startedAt"] = e.StartedAt;
                break;
            case GameFlowEvent.EncounterStarted e:
                node["encounterId"] = e.EncounterId;
                node["campaignId"] = e.CampaignId;
                node["chatSessionId"] = e.ChatSessionId;
                node["sourceKind"] = SourceKindName(e.SourceKind);
                if (e.MapInstanceId is not null) node["mapInstanceId"] = e.MapInstanceId;
                break;
            case GameFlowEvent.EncounterEnded e:
                node["encounterId"] = e.EncounterId;
                if (e.ResultRef is not null) node["resultRef"] = e.ResultRef;
                break;
            case GameFlowEvent.EncounterAbandoned e:
                node["encounterId"] = e.EncounterId;
                if (e.Reason is not null) node["reason"] = e.Reason;
                break;
        }
        return node;
    }

    internal static string? Str(JsonObject node, string field) =>
        node[field]?.GetValue<string>();

    internal static int? IntOf(JsonNode? node)
    {
        var value = SimulationSnapshotKind.AsInteger(node);
        return value is null ? null : (int)value.Value;
    }

    internal static long? LongOf(JsonNode? node) => SimulationSnapshotKind.AsInteger(node);

    static FsmCampaignState ParseCampaignState(string? raw) => raw switch
    {
        "created" => FsmCampaignState.Created,
        "active" => FsmCampaignState.Active,
        "suspended" => FsmCampaignState.Suspended,
        _ => FsmCampaignState.Ended,
    };

    static FsmChatSessionState ParseChatState(string? raw) => raw switch
    {
        "in_story" => FsmChatSessionState.InStory,
        "handoff_pending" => FsmChatSessionState.HandoffPending,
        "suspended_while_map_active" => FsmChatSessionState.SuspendedWhileMapActive,
        _ => FsmChatSessionState.Closed,
    };

    static FsmMapInstanceState ParseMapState(string? raw) => raw switch
    {
        "defined" => FsmMapInstanceState.Defined,
        "preparing" => FsmMapInstanceState.Preparing,
        "running_vcmi" => FsmMapInstanceState.RunningVcmi,
        "suspended" => FsmMapInstanceState.Suspended,
        "completed" => FsmMapInstanceState.Completed,
        _ => FsmMapInstanceState.Abandoned,
    };

    static PartyMemberRole ParseRole(string? raw) => raw switch
    {
        "protagonist" => PartyMemberRole.Protagonist,
        "companion" => PartyMemberRole.Companion,
        _ => PartyMemberRole.NpcAlly,
    };

    static PartyControlMode ParseControl(string? raw) => raw == "player" ? PartyControlMode.Player : PartyControlMode.Ai;

    static PartyMemberStatus ParseStatus(string? raw) => raw switch
    {
        "available" => PartyMemberStatus.Available,
        "resting" => PartyMemberStatus.Resting,
        "downed" => PartyMemberStatus.Downed,
        _ => PartyMemberStatus.Unavailable,
    };

    static EncounterSourceKind ParseSourceKind(string? raw) => raw switch
    {
        "visual_novel" => EncounterSourceKind.VisualNovel,
        "event_trigger" => EncounterSourceKind.EventTrigger,
        "map_instance" => EncounterSourceKind.MapInstance,
        "chat_session" => EncounterSourceKind.ChatSession,
        _ => EncounterSourceKind.Standalone,
    };

    static EncounterState ParseEncounterState(string? raw) => raw switch
    {
        "active" => EncounterState.Active,
        "ended" => EncounterState.Ended,
        _ => EncounterState.Abandoned,
    };

    internal static string RoleName(PartyMemberRole role) => role switch
    {
        PartyMemberRole.Protagonist => "protagonist",
        PartyMemberRole.Companion => "companion",
        _ => "npcAlly",
    };

    internal static string ControlName(PartyControlMode mode) => mode == PartyControlMode.Player ? "player" : "ai";

    internal static string StatusName(PartyMemberStatus status) => status switch
    {
        PartyMemberStatus.Available => "available",
        PartyMemberStatus.Resting => "resting",
        PartyMemberStatus.Downed => "downed",
        _ => "unavailable",
    };

    internal static string SourceKindName(EncounterSourceKind kind) => kind switch
    {
        EncounterSourceKind.VisualNovel => "visual_novel",
        EncounterSourceKind.EventTrigger => "event_trigger",
        EncounterSourceKind.MapInstance => "map_instance",
        EncounterSourceKind.ChatSession => "chat_session",
        _ => "standalone",
    };

    internal static string EncounterStateName(EncounterState state) => state switch
    {
        EncounterState.Active => "active",
        EncounterState.Ended => "ended",
        _ => "abandoned",
    };
}

internal static class JsonNodeCloneCompat
{
    public static JsonNode? DeepCloneCompat(this JsonNode? node) =>
        node is null ? null : JsonNode.Parse(node.ToJsonString());
}
