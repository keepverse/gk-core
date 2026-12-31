using System.Text.Json.Nodes;
using FusionRpg.Core.Checkpoint;
using FusionRpg.Core.Emotion;
using Xunit;

namespace FusionRpg.Core.Tests.Checkpoint;

/// <summary>
/// W8 T8.2d-1 parity with snapshot checkpoint pure core: shared <c>checkpoint-path.ts</c>,
/// <c>checkpoint.service.ts</c> metadata helpers/allow-list/world-edit capture/WFE pair/prune
/// selection, <c>ext/checkpoint-ledgers.ts</c> merge, <c>checkpoint-swipe.ts</c> selection
/// helpers, <c>checkpoint-map-state.ts</c>, <c>checkpoint-opening-scene.ts</c>. Golden
/// vectors executed from the snapshot TypeScript under Node 25 (U3; snapshot has no tests).
/// DB/storage orchestration (create/load/prune SQL, anchor resolution) stays host-side.
/// </summary>
public class CheckpointCoreTests
{
    static JsonObject Meta(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Game_checkpoint_path_follows_latest_restore_marker_and_keeps_legacy_rows()
    {
        var rows = new List<CheckpointTurnRow>
        {
            new("m1", "user", Meta("{\"a\":1}")),
            new("m2", "assistant", JsonValue.Create("{\"x\":2}")),
            new("s1", "system", Meta("{\"gameStateAnchor\":\"other\"}")),
            new("m3", "assistant"),
            new("r1", "system", Meta("{\"gameStateAnchor\":\"checkpoint_restore\",\"gameRestoreThrough\":\"m3\"}")),
            new("m4", "user"),
            new("r2", "system", JsonValue.Create("{\"gameStateAnchor\":\"checkpoint_restore\",\"gameRestoreThrough\":\"m1\"}")),
            new("m5", "assistant", Meta("{\"gameStateAnchor\":\"checkpoint_restore\"}")),
            new("m6", "assistant"),
        };
        Assert.Equal(new[] { "m1", "r2", "m5", "m6" }, CheckpointPath.GameHistory(rows).Select(r => r.Id).ToArray());

        var stringMarker = new List<CheckpointTurnRow>
        {
            new("m1", "user"),
            new("m2", "assistant"),
            new("r", "system", JsonValue.Create("{\"gameStateAnchor\":\"checkpoint_restore\",\"gameRestoreThrough\":\"m1\"}")),
            new("m3", "assistant"),
        };
        Assert.Equal(new[] { "m1", "r", "m3" }, CheckpointPath.GameHistory(stringMarker).Select(r => r.Id).ToArray());

        var legacy = new List<CheckpointTurnRow>
        {
            new("a", "user"), new("b", "system"), new("c", "assistant"),
        };
        Assert.Equal(new[] { "a", "b", "c" }, CheckpointPath.GameHistory(legacy).Select(r => r.Id).ToArray());
        var noMarker = new List<CheckpointTurnRow> { new("a", "user"), new("b", "assistant") };
        Assert.Equal(new[] { "a", "b" }, CheckpointPath.GameHistory(noMarker).Select(r => r.Id).ToArray());
    }

    [Fact]
    public void Allow_list_counts_and_character_ids_match_the_compiled_snapshot_registry()
    {
        Assert.Equal(80, CheckpointMetadata.CheckpointGameMetadataKeys.Count);
        Assert.Equal(18, CheckpointMetadata.CheckpointGameMetadataKeysV1.Count);
        Assert.Equal("gameCharacterCards", CheckpointMetadata.CheckpointGameMetadataKeys[0]);
        Assert.Equal("enableCustomWidgets", CheckpointMetadata.CheckpointGameMetadataKeys[^1]);
        Assert.Equal("gameMorale", CheckpointMetadata.CheckpointGameMetadataKeysV1[^1]);
        Assert.Equal(19, CheckpointMetadata.ExtensionLedgerEngineTypes.Count);
        Assert.Equal("experience:marinara-engine.sim", CheckpointMetadata.ExtensionLedgerEngineTypes[0]);

        Assert.Equal(new[] { "a", " b ", "c" },
            CheckpointMetadata.ReadCheckpointCharacterIds(JsonValue.Create("[\"a\",\" b \",\"a\",\"\",\"c\",5]")).ToArray());
        Assert.Equal(new[] { "x", "y" },
            CheckpointMetadata.ReadCheckpointCharacterIds(JsonNode.Parse("[\"x\",\"x\",\" \",\"y\"]")).ToArray());
        Assert.Empty(CheckpointMetadata.ReadCheckpointCharacterIds(JsonValue.Create("not json")));
        Assert.Empty(CheckpointMetadata.ReadCheckpointCharacterIds(Meta("{\"a\":1}")));
        Assert.Equal(new[] { "id1", "id2" },
            CheckpointMetadata.ReadCheckpointCharacterIds(JsonValue.Create("[\"id1\",\"id2\"]")).ToArray());
    }

    [Fact]
    public void Capture_and_restore_game_metadata_cover_keys_state_clears_and_revisions()
    {
        var meta = Meta("{\"gameCharacterCards\":{\"c1\":{\"name\":\"A\"}},\"gamePartyCharacterIds\":[\"c1\"],\"gamePartySheet\":{\"v\":1},\"gameInventory\":{\"stacks\":[]},\"gameJournal\":[\"j\"],\"other\":1}");
        var captured = CheckpointMetadata.CaptureGameMetadata(meta);
        Assert.Equal(80, captured["__capturedKeys"]!.AsArray().Count);
        Assert.True(captured.ContainsKey("gameCharacterCards"));
        Assert.True(captured.ContainsKey("gamePartySheet"));
        Assert.True(captured.ContainsKey("gameJournal"));
        Assert.False(captured.ContainsKey("other"));
        Assert.NotSame(meta["gameCharacterCards"], captured["gameCharacterCards"]); // copied by value

        var current = Meta("{\"gamePartySheet\":{\"v\":2},\"gamePartySheetRevision\":4,\"gameJournal\":null,\"gameNpcs\":[{\"n\":1}],\"gameInventory\":{\"stacks\":[1]},\"gameInventoryTurn\":\"t\",\"gameNewKey\":1}");
        var restore = CheckpointMetadata.BuildGameMetadataRestore(captured, current);
        Assert.Equal(8, restore.Count);
        Assert.Equal("{\"v\":1}", restore["gamePartySheet"]!.ToJsonString());
        Assert.Equal(5, restore["gamePartySheetRevision"]!.GetValue<double>());
        Assert.True(restore.ContainsKey("gameInventoryTurn") && restore["gameInventoryTurn"] is null);
        Assert.True(restore.ContainsKey("gameNpcs") && restore["gameNpcs"] is null);
        Assert.False(restore.ContainsKey("gameNewKey"));
        Assert.Equal("{\"stacks\":[]}", restore["gameInventory"]!.ToJsonString());

        // Legacy capture without __capturedKeys uses the V1 list.
        var legacy = CheckpointMetadata.BuildGameMetadataRestore(Meta("{\"gamePartySheet\":{\"v\":9}}"), Meta("{\"gameNpcs\":[1],\"gamePartySheetRevision\":0,\"gameTime\":{\"day\":1}}"));
        Assert.Equal(new[] { "gamePartySheet", "gameNpcs", "gameTime", "gamePartySheetRevision" }, legacy.Select(p => p.Key).ToArray());
        Assert.Equal(1, legacy["gamePartySheetRevision"]!.GetValue<double>());
        Assert.Null(legacy["gameNpcs"]);
        Assert.Equal(0, CheckpointMetadata.GamePartySheetRevision(Meta("{\"gamePartySheetRevision\":-2}")));
    }

    [Fact]
    public void World_edits_capture_and_extension_flags_match_golden()
    {
        var withExt = CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{\"gameWorld\":{\"brief\":{\"premise\":\"old\"},\"edits\":{\"towns\":[]}},\"gameExtensions\":{\"OPEN_WORLD\":true}}"))!;
        Assert.Equal("{\"edits\":{\"towns\":[]},\"premise\":\"old\"}", withExt.ToJsonString());
        var noExt = CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{\"gameWorld\":{}}"))!;
        Assert.Equal("{\"edits\":null}", noExt.ToJsonString());
        Assert.Equal("{\"edits\":null}", CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{\"gameWorld\":{\"brief\":{\"premise\":5},\"edits\":null},\"gameExtensions\":{\"OPEN_WORLD\":{\"enabled\":true}}}"))!.ToJsonString());
        Assert.Equal("{\"edits\":null}", CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{\"gameWorld\":{\"brief\":{\"premise\":\"p\"}},\"gameExtensions\":{\"OPEN_WORLD\":{\"enabled\":false}}}"))!.ToJsonString());
        Assert.Null(CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{}")));
        Assert.Null(CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{\"gameWorld\":[]}")));
        Assert.Null(CheckpointMetadata.CaptureCheckpointWorldEdits(Meta("{\"gameWorld\":null}")));

        Assert.True(CheckpointMetadata.IsExtensionEnabled(Meta("{\"gameExtensions\":{\"OPEN_WORLD\":true}}"), "OPEN_WORLD"));
        Assert.False(CheckpointMetadata.IsExtensionEnabled(Meta("{\"gameExtensions\":{\"OPEN_WORLD\":{\"enabled\":false}}}"), "OPEN_WORLD"));
        Assert.False(CheckpointMetadata.IsExtensionEnabled(null, "OPEN_WORLD"));
    }

    [Fact]
    public void Wfe_pair_problem_matches_golden_cases()
    {
        const string Proj = "\"gameWfe\":{\"version\":1,\"lastSettledDay\":3,\"grievances\":[],\"warCauses\":[],\"seeds\":[]}";
        const string Ptr = "\"gameEnrichment\":{\"version\":1,\"finalDigest\":\"a\",\"enrichmentDigest\":\"b\",\"journalDigest\":\"c\",\"packageRef\":\"pkg\"}";
        Assert.Null(CheckpointMetadata.CheckpointWfePairProblem(Meta("{}")));
        Assert.Equal("incomplete", CheckpointMetadata.CheckpointWfePairProblem(Meta("{" + Proj + "}")));
        Assert.Equal("incomplete", CheckpointMetadata.CheckpointWfePairProblem(Meta("{\"gameWfe\":[],\"gameEnrichment\":null}")));
        Assert.Equal("invalid", CheckpointMetadata.CheckpointWfePairProblem(Meta("{\"gameEnrichment\":{\"version\":2}}")));
        Assert.Null(CheckpointMetadata.CheckpointWfePairProblem(Meta("{" + Ptr + "}")));
        Assert.Null(CheckpointMetadata.CheckpointWfePairProblem(Meta("{" + Ptr + ",\"gameWfe\":null}")));
        Assert.Null(CheckpointMetadata.CheckpointWfePairProblem(Meta("{" + Ptr + "," + Proj + "}")));
        Assert.Equal("invalid", CheckpointMetadata.CheckpointWfePairProblem(Meta("{" + Ptr + ",\"gameWfe\":{\"version\":1,\"lastSettledDay\":3,\"grievances\":[],\"warCauses\":[]}}")));
        Assert.Equal("invalid", CheckpointMetadata.CheckpointWfePairProblem(Meta("{\"gameEnrichment\":{\"version\":1,\"finalDigest\":\"a\",\"enrichmentDigest\":\"b\",\"journalDigest\":\"c\",\"packageRef\":\"\"}," + Proj + "}")));
        Assert.Equal("invalid", CheckpointMetadata.CheckpointWfePairProblem(Meta("{" + Ptr + ",\"gameWfe\":\"x\"}")));
    }

    [Fact]
    public void Auto_prune_selection_keeps_newest_cap_per_trigger_protect_and_never_manual()
    {
        var rows = new List<AutoCheckpointRow>
        {
            new("a1", "combat_start", "2026-01-01T01:00:00Z"),
            new("a2", "combat_start", "2026-01-01T02:00:00Z"),
            new("a3", "combat_start", "2026-01-01T03:00:00Z"),
            new("a4", "combat_start", "2026-01-01T04:00:00Z"),
            new("a5", "combat_start", "2026-01-01T05:00:00Z"),
            new("a6", "combat_start", "2026-01-01T06:00:00Z"),
            new("a7", "combat_start", "2026-01-01T07:00:00Z"),
            new("m1", "manual", "2026-01-01T00:00:00Z"),
            new("s1", "session_start", "2026-01-01T01:00:00Z"),
        };
        Assert.Equal(new[] { "a2", "a1" }, CheckpointMetadata.SelectAutoPruneOverflow(rows).ToArray());
        Assert.Equal(new[] { "a3", "a2" }, CheckpointMetadata.SelectAutoPruneOverflow(rows, "a1").ToArray());

        // Same-millisecond tie: protected fresh row survives, evicts down to cap including it.
        var tie = new List<AutoCheckpointRow>();
        for (var i = 2; i <= 6; i++) tie.Add(new AutoCheckpointRow("t" + i, "auto_interval", "2026-01-01T05:00:00Z"));
        tie.Add(new AutoCheckpointRow("t1", "auto_interval", "2026-01-01T05:00:00Z"));
        Assert.Equal(new[] { "t2" }, CheckpointMetadata.SelectAutoPruneOverflow(tie, "t1").ToArray());
        Assert.Equal(5, CheckpointMetadata.MaxAutoCheckpointsPerTrigger);
    }

    [Fact]
    public void Merge_extension_ledger_rows_handles_person_sim_receipt_event_and_fallback_shapes()
    {
        Assert.Null(CheckpointLedgers.MergeExtensionLedgerRows(Array.Empty<string>()));
        Assert.Equal("raw", CheckpointLedgers.MergeExtensionLedgerRows(new[] { "raw" }));
        Assert.Equal("{\"x\":1}", CheckpointLedgers.MergeExtensionLedgerRows(new[] { "{}", "not json", "{\"x\":1}" }));
        Assert.Equal("{\"b\":2}", CheckpointLedgers.MergeExtensionLedgerRows(new[] { "{\"a\":1}", "{\"b\":2}" }));

        var persons = CheckpointLedgers.MergeExtensionLedgerRows(new[]
        {
            "{\"persons\":[{\"personId\":\"p1\",\"age\":1}],\"extra\":\"a\"}",
            "{\"persons\":[{\"personId\":\"p2\",\"age\":2}],\"extra\":\"b\"}",
            "{\"persons\":[{\"personId\":\"p1\",\"age\":3}],\"extra\":\"c\"}",
        });
        Assert.Equal("{\"persons\":[{\"personId\":\"p1\",\"age\":3},{\"personId\":\"p2\",\"age\":2}],\"extra\":\"c\"}", persons);

        var sim = CheckpointLedgers.MergeExtensionLedgerRows(new[]
        {
            "{\"receipt\":{\"receiptId\":\"r2\",\"serial\":2},\"recentReceipts\":[{\"receiptId\":\"r1\",\"serial\":1}]}",
            "{\"receipt\":{\"receiptId\":\"r3\",\"serial\":3},\"recentReceipts\":[{\"receiptId\":\"r2\",\"serial\":5},{\"serial\":0,\"requestId\":\"q1\"},{\"serial\":1,\"requestId\":\"q0\"}]}",
            "{\"recentReceipts\":[{\"serial\":7,\"requestId\":\"legacy\"}]}",
        });
        Assert.Equal("{\"schemaVersion\":1,\"receipt\":{\"serial\":7,\"requestId\":\"legacy\"},\"recentReceipts\":[{\"serial\":0,\"requestId\":\"q1\"},{\"serial\":1,\"requestId\":\"q0\"},{\"receiptId\":\"r1\",\"serial\":1},{\"receiptId\":\"r3\",\"serial\":3},{\"receiptId\":\"r2\",\"serial\":5},{\"serial\":7,\"requestId\":\"legacy\"}]}", sim);

        var events = CheckpointLedgers.MergeExtensionLedgerRows(new[]
        {
            "{\"schemaVersion\":1,\"events\":[{\"eventId\":\"e1\",\"v\":1},{\"eventId\":\"e2\",\"v\":1}],\"extra\":1}",
            "{\"schemaVersion\":1,\"events\":[{\"eventId\":\"e2\",\"v\":2},{\"eventId\":\"e3\",\"v\":2}],\"extra\":2}",
            "{\"schemaVersion\":1,\"events\":[{\"v\":3}]}",
        });
        Assert.Equal("{\"schemaVersion\":1,\"events\":[{\"eventId\":\"e1\",\"v\":1},{\"eventId\":\"e2\",\"v\":1},{\"eventId\":\"e3\",\"v\":2},{\"v\":3}],\"extra\":1}", events);
    }

    [Fact]
    public void Swipe_selection_shift_and_deletion_records_match_golden()
    {
        var selection = CheckpointSwipes.CaptureSwipeSelection(new[]
        {
            new SwipeTurn("m1", 0), new SwipeTurn("m2", 2), new SwipeTurn("m3", -1),
            new SwipeTurn("", 1), new SwipeTurn("m4", 1.5),
        });
        Assert.Equal("{\"gameSwipeSelection\":[{\"messageId\":\"m1\",\"swipeIndex\":0},{\"messageId\":\"m2\",\"swipeIndex\":2},{\"messageId\":\"m3\",\"swipeIndex\":0},{\"messageId\":\"m4\",\"swipeIndex\":0}]}", selection.ToJsonString());
        Assert.Equal("{}", CheckpointSwipes.CaptureSwipeSelection(new[] { new SwipeTurn("") }).ToJsonString());

        var capturedSel = JsonNode.Parse("""
        [{"messageId":"m1","swipeIndex":0},{"messageId":"m1","swipeIndex":2},{"messageId":"m1","swipeIndex":1},{"messageId":"m2","swipeIndex":1},{"bad":true},{"messageId":"m3","swipeIndex":-1},{"messageId":"","swipeIndex":0},{"messageId":"m4","swipeIndex":1.5}]
        """);
        var shifted = CheckpointSwipes.ShiftSwipeSelection(capturedSel, "m1", 1)!;
        Assert.Equal(new[] { ("m1", 0L), ("m1", 1L), ("m2", 1L) },
            shifted.Select(s => (s.MessageId, s.SwipeIndex)).ToArray());
        Assert.Null(CheckpointSwipes.ShiftSwipeSelection(null, "m1", 0));

        var deleted = CheckpointSwipes.RecordSwipeDeletion(Meta("{\"gameDeletedSwipeMessages\":[\"m1\",\"\"]}"), "m2")!;
        Assert.Equal("{\"gameDeletedSwipeMessages\":[\"m1\",\"m2\"]}", deleted.ToJsonString());
        Assert.Null(CheckpointSwipes.RecordSwipeDeletion(Meta("{\"gameDeletedSwipeMessages\":[\"m1\"]}"), "m1"));
        Assert.Equal("{\"gameDeletedSwipeMessages\":[\"m1\"]}", CheckpointSwipes.RecordSwipeDeletion(new JsonObject(), "m1")!.ToJsonString());
        Assert.Null(CheckpointSwipes.RecordSwipeDeletion(new JsonObject(), ""));
        Assert.Null(CheckpointSwipes.RecordSwipeDeletion(JsonNode.Parse("[]"), "m1"));
        Assert.Null(CheckpointSwipes.RecordSwipeDeletion(JsonValue.Create("x"), "m1"));
    }

    [Fact]
    public void Opening_map_and_scene_helpers_match_golden()
    {
        var mapMeta = Meta("{\"gameMap\":{\"id\":\"n1\"},\"activeGameMapId\":\"n1\",\"gameInitialMapFallback\":null,\"other\":1}");
        Assert.Equal("{\"gameMap\":{\"id\":\"n1\"},\"activeGameMapId\":\"n1\",\"gameInitialMapFallback\":null}",
            CheckpointMapState.CaptureOpeningMap(mapMeta)!.ToJsonString());
        Assert.Null(CheckpointMapState.CaptureOpeningMap(new JsonObject()));
        Assert.Equal("{\"gameOpeningMap\":{\"gameMap\":{\"id\":\"n1\"},\"activeGameMapId\":\"n1\",\"gameInitialMapFallback\":null}}",
            CheckpointMapState.OpeningMapMetadataPatch(mapMeta).ToJsonString());
        Assert.Equal("{}", CheckpointMapState.OpeningMapMetadataPatch(new JsonObject()).ToJsonString());
        Assert.Equal("gameOpeningMap", CheckpointMapState.OpeningMapKey);

        Assert.True(CheckpointMapState.IsOpeningCheckpoint("SIM2 · WorldEpoch", ""));
        Assert.False(CheckpointMapState.IsOpeningCheckpoint("SIM2 · WorldEpoch", "m1"));
        Assert.False(CheckpointMapState.IsOpeningCheckpoint("Other", ""));

        var restore = CheckpointMapState.CheckpointOpeningMapRestorePatch("SIM2 · WorldEpoch", "",
            Meta("{\"gameOpeningMap\":{\"gameMap\":{\"id\":\"n1\"},\"activeGameMapId\":\"n1\",\"extra\":1},\"gameMap\":{\"id\":\"n2\"}}"));
        Assert.Equal("{\"gameMap\":{\"id\":\"n1\"},\"activeGameMapId\":\"n1\"}", restore.ToJsonString());
        Assert.Equal("{}", CheckpointMapState.CheckpointOpeningMapRestorePatch("Other", "", Meta("{\"gameOpeningMap\":{\"gameMap\":{\"id\":\"n1\"}}}")).ToJsonString());
        Assert.Equal("{}", CheckpointMapState.CheckpointOpeningMapRestorePatch("SIM2 · WorldEpoch", "", Meta("{\"gameOpeningMap\":\"bad\"}")).ToJsonString());

        var messages = new List<SceneMessage>
        {
            new("u1", "user", "hi"),
            new("h1", "assistant", "hidden", JsonValue.Create("{\"hiddenFromUser\":true}")),
            new("c1", "narrator", "   ", new JsonObject()),
            new("o1", "narrator", "Opening text", Meta("{\"commandOnly\":false}")),
        };
        Assert.Equal("o1", CheckpointOpeningScene.OpeningSceneMessageId(messages));
        Assert.Null(CheckpointOpeningScene.OpeningSceneMessageId(new[] { new SceneMessage("a", "assistant", "x", Meta("{\"commandOnly\":true}")) }));
        Assert.Equal("a", CheckpointOpeningScene.OpeningSceneMessageId(new[] { new SceneMessage("a", "narrator", "ok") }));
    }

    [Fact]
    public void Affect_ledger_from_meta_walks_the_checkpoint_path_for_assistant_deltas()
    {
        var meta = Meta("""
        {
          "gameSim": { "appliedMinute": 7200 },
          "gameAffectDeltas": {
            "m2:0": [{ "id": "discarded", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": {}, "birth": 0.8, "halfLife": 6, "at": 10 }],
            "m3:0": [{ "id": "kept", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": {}, "birth": 0.7, "halfLife": 6, "at": 20 }]
          }
        }
        """);
        var turns = new[]
        {
            new AffectTurnRow("m1", "user", "hi"),
            new AffectTurnRow("m2", "assistant", "discarded reply", 0),
            new AffectTurnRow("r", "system", "", Extra: Meta("{\"gameStateAnchor\":\"checkpoint_restore\",\"gameRestoreThrough\":\"m1\"}")),
            new AffectTurnRow("m3", "assistant", "kept reply", 0),
        };
        var ledger = AffectLedger.AffectLedgerFromMeta(meta, turns);
        Assert.Equal(new[] { "kept" }, ledger.Select(e => e.Id).ToArray());
        Assert.Equal(0.7, Assert.Single(ledger).Birth, 12);
    }
}
