using System.Text.Json.Nodes;
using FusionRpg.Core.Emotion;
using Xunit;

namespace FusionRpg.Core.Tests.Emotion;

/// <summary>
/// W8 T8.2c-2 parity with snapshot <c>ext/affect-history.ts</c> and
/// <c>ext/affect-privacy.ts</c> (pure metadata transforms). Golden vectors produced
/// by executing the snapshot TypeScript under Node 25 (U3). `gameHistory(turns)`
/// resolution stays in the T8.2d checkpoint-history owner; `BuildLedger` receives
/// its rows. HUD roster redaction (`publicAffectMetadata`) waits for `visibleNpc`
/// in W13/scene.
/// </summary>
public class AffectLedgerTests
{
    static JsonObject Event(string id, double at, double birth = 0.8, string? kind = "anger", double halfLife = 6)
    {
        return new JsonObject
        {
            ["id"] = id,
            ["holder"] = "npc:k",
            ["kind"] = kind ?? "anger",
            ["about"] = new JsonObject { ["kind"] = "person", ["id"] = "p", ["label"] = "P" },
            ["cause"] = new JsonObject { ["kind"] = "act", ["ref"] = "x" },
            ["birth"] = birth,
            ["halfLife"] = halfLife,
            ["at"] = at,
            ["standing"] = false,
            ["source"] = "tag",
            ["buckets"] = new JsonObject { ["rel"] = "mid", ["unexp"] = "no", ["agency"] = "other" },
        };
    }

    static void Approx(double[] expected, IEnumerable<double> actual)
    {
        var values = actual.ToArray();
        Assert.Equal(expected.Length, values.Length);
        for (var i = 0; i < expected.Length; i++) Assert.Equal(expected[i], values[i], 12);
    }

    [Fact]
    public void Sim_hash_and_source_checksum_match_node_vectors()
    {
        Assert.Equal(3625603751u, AffectLedger.SimHashString("Hello world"));
        Assert.Equal(2872998923u, AffectLedger.SimHashString(""));
        Assert.Equal(2875641219u, AffectLedger.SimHashString("Xin chào\n"));
        Assert.Equal("11:3625603751", AffectLedger.AffectSource("Hello world"));
        Assert.Equal("0:2872998923", AffectLedger.AffectSource(""));
        Assert.Equal("9:2875641219", AffectLedger.AffectSource("Xin chào\n"));
    }

    [Fact]
    public void Clear_view_and_minute_helpers_match_golden_vectors()
    {
        var patch = AffectLedger.ClearAffectView(JsonNode.Parse("{\"gameAffectHud\":{\"a\":1},\"gameAffectPlace\":null,\"gameAffectCandidates\":{},\"other\":1}")!.AsObject());
        Assert.Equal("{\"gameAffectCandidates\":null,\"gameAffectHud\":null}", patch.ToJsonString());

        Assert.Equal(2500, AffectLedger.AffectMinute(JsonNode.Parse("{\"gameSim\":{\"appliedMinute\":2500}}")!.AsObject()));
        Assert.Equal(3065, AffectLedger.AffectMinute(JsonNode.Parse("{\"gameTime\":{\"day\":2,\"hour\":3,\"minute\":5}}")!.AsObject()));
        Assert.Equal(3060, AffectLedger.AffectMinute(JsonNode.Parse("{\"gameTime\":{\"day\":2,\"hour\":3}}")!.AsObject()));
        Assert.Equal(1920, AffectLedger.AffectMinute(new JsonObject()));
        Assert.Equal(1440, AffectLedger.AffectMinute(JsonNode.Parse("{\"gameTime\":{\"day\":\"x\",\"hour\":1}}")!.AsObject()));
        Assert.Equal(1560, AffectLedger.AffectMinute(JsonNode.Parse("{\"gameTime\":{\"day\":0.5,\"hour\":2}}")!.AsObject()));
        Assert.Equal(20, AffectLedger.AffectTurnOf(JsonNode.Parse("{\"gameSim\":{\"appliedMinute\":2500}}")!.AsObject()));
        Assert.Equal(24, AffectLedger.AffectTurnOf(JsonNode.Parse("{\"gameTime\":{\"day\":2,\"hour\":0,\"minute\":0}}")!.AsObject()));
        Assert.Equal(16, AffectLedger.AffectTurnOf(new JsonObject()));
    }

    [Fact]
    public void Turn_key_supports_legacy_unscoped_saves()
    {
        var deltas = JsonNode.Parse("{\"m1\":[1]}")!.AsObject();
        Assert.Equal("m1", AffectLedger.TurnKey("m1", 0, deltas));
        Assert.Equal("m1", AffectLedger.TurnKey("m1", null, deltas));
        Assert.Equal("m1:1", AffectLedger.TurnKey("m1", 1, deltas));
        var alternates = JsonNode.Parse("{\"m1:0\":[1]}")!.AsObject();
        Assert.Equal("m1:0", AffectLedger.TurnKey("m1", 0, alternates));
    }

    [Fact]
    public void Build_ledger_keeps_carry_valid_rows_and_skips_edited_or_non_assistant_turns()
    {
        var meta = JsonNode.Parse("""
        {
          "gameSim": { "appliedMinute": 7200 },
          "gameAffectDeltas": {
            "m1:0": [{ "id": "a1", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": { "kind": "act", "ref": "x" }, "birth": 0.9, "halfLife": 6, "at": 10, "standing": false, "source": "tag", "buckets": { "rel": "mid", "unexp": "no", "agency": "other" } }],
            "m2:1": [{ "id": "a2", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": { "kind": "act", "ref": "x" }, "birth": 0.75, "halfLife": 6, "at": 20, "standing": false, "source": "tag" }, { "id": "bad", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": {}, "birth": 0.5, "halfLife": 0, "at": 20 }],
            "m3:0": [{ "id": "stale", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": {}, "birth": 0.9, "halfLife": 6, "at": 30 }]
          },
          "gameAffectSources": { "m2:1": "9:2097319890", "m3:0": "6:old" },
          "gameAffectCarry": [{ "id": "car", "holder": "npc:k", "kind": "anger", "about": { "kind": "person", "id": "p", "label": "P" }, "cause": { "kind": "act", "ref": "x" }, "birth": 0.7, "halfLife": 6, "at": 5 }]
        }
        """)!.AsObject();
        meta["gameAffectSources"]!["m2:1"] = AffectLedger.AffectSource("M2 text");
        var turns = new[]
        {
            new AffectTurnRow("m1", "assistant", "M1 text", 0),
            new AffectTurnRow("m2", "assistant", "M2 text", 1),
            new AffectTurnRow("m3", "assistant", "M3 EDITED", 0),
            new AffectTurnRow("u1", "user", "hi"),
        };
        var ledger = AffectLedger.BuildLedger(meta, turns);
        Assert.Equal(new[] { "car", "a1", "a2" }, ledger.Select(e => e.Id).ToArray());
        Assert.Equal(new[] { 5L, 10L, 20L }, ledger.Select(e => e.At).ToArray());
        Assert.Equal(new[] { 0.7, 0.9, 0.75 }, ledger.Select(e => e.Birth).ToArray());
        Assert.Equal("anger", ledger[0].Kind);
        Assert.Equal("person", ledger[0].About.Kind);
        Assert.Equal("p", ledger[0].About.Id);
        Assert.Equal("act", ledger[0].Cause.Kind);

        var legacy = JsonNode.Parse("{\"gameSim\":{\"appliedMinute\":7200},\"gameAffectDeltas\":{\"m1\":[{\"id\":\"old1\",\"holder\":\"npc:k\",\"kind\":\"anger\",\"about\":{\"kind\":\"person\",\"id\":\"p\",\"label\":\"P\"},\"cause\":{},\"birth\":0.5,\"halfLife\":6,\"at\":10}]}}")!.AsObject();
        var legacyRows = new[]
        {
            new AffectTurnRow("m1", "assistant", "L", 0),
            new AffectTurnRow("m1", "assistant", "L2", 1),
        };
        Assert.Equal(new[] { "old1" }, AffectLedger.BuildLedger(legacy, legacyRows).Select(e => e.Id).ToArray());
    }

    [Fact]
    public void Remove_swipe_and_branch_remap_delta_and_source_keys_and_clear_transient_view()
    {
        var meta = JsonNode.Parse("""
        {
          "gameSim": { "appliedMinute": 7200 },
          "gameAffectDeltas": { "m1:0": [1], "m1:1": [2], "m1:2": [3], "m2:0": [4], "bad:z": [5], ":0": [6], "x": [7] },
          "gameAffectSources": { "m1:0": "s0", "m1:1": "s1", "m2:0": "s2" },
          "gameAffectHud": { "a": 1 }
        }
        """)!.AsObject();
        var removed = AffectLedger.RemoveAffectSwipe(meta, "m1", 1);
        Assert.Equal("{\"m1:0\":[1],\"m1:1\":[3],\"m2:0\":[4],\":0:0\":[6],\"x:0\":[7]}", removed["gameAffectDeltas"]!.ToJsonString());
        Assert.Equal("{\"m1:0\":\"s0\",\"m2:0\":\"s2\"}", removed["gameAffectSources"]!.ToJsonString());
        Assert.True(removed.ContainsKey("gameAffectHud") && removed["gameAffectHud"] is null);
        // Applied in place: transient hud removed, delta keys replaced.
        Assert.False(meta.ContainsKey("gameAffectHud"));
        Assert.Equal("{\"m1:0\":[1],\"m1:1\":[3],\"m2:0\":[4],\":0:0\":[6],\"x:0\":[7]}", meta["gameAffectDeltas"]!.ToJsonString());

        var branch = JsonNode.Parse("""
        { "gameAffectDeltas": { "m1:0": [1], "m1:1": [2], "m2:2": [3] }, "gameAffectSources": { "m1:1": "s" }, "gameAffectCandidates": { "x": [] } }
        """)!.AsObject();
        var patch = AffectLedger.BranchAffect(branch,
            new Dictionary<string, string> { ["m1"] = "n1" },
            new Dictionary<string, IReadOnlyDictionary<long, long>>
            {
                ["m1"] = new Dictionary<long, long> { [1] = 0 },
            });
        Assert.Equal("{\"n1:0\":[2]}", patch["gameAffectDeltas"]!.ToJsonString());
        Assert.Equal("{\"n1:0\":\"s\"}", patch["gameAffectSources"]!.ToJsonString());
        Assert.True(patch.ContainsKey("gameAffectCandidates") && patch["gameAffectCandidates"] is null);
        Assert.Equal("{\"n1:0\":[2]}", branch["gameAffectDeltas"]!.ToJsonString());
    }

    [Fact]
    public void Carry_clears_ledgers_copies_settings_and_keeps_surfaceable_memories()
    {
        var meta = JsonNode.Parse("""
        {
          "gameAffect": { "enabled": true, "preset": "classic" },
          "gameAffectHudEnabled": true,
          "gameAffectPrivateTurns": true,
          "gameSim": { "appliedMinute": 7200 },
          "gameAffectDeltas": { "m1:0": [1] },
          "gameAffectCandidates": { "a": 1 },
          "gameAffectHud": { "x": 1 }
        }
        """)!.AsObject();
        var next = JsonNode.Parse("{\"gameAffectDeltas\":{},\"gameAffectCarry\":[1],\"gameAffectHud\":{},\"keepMe\":1}")!.AsObject();
        var ledger = new[]
        {
            AffectLedger.EventsFromJson(new JsonArray(Event("a1", 40, 0.9), Event("a2", 30, 0.5)))[0],
            AffectLedger.EventsFromJson(new JsonArray(Event("a2", 30, 0.5)))[0],
        };
        // Add an event that falls below every sumFloor even under the slowest preset.
        var stale = AffectLedger.EventsFromJson(new JsonArray(Event("stale", 1, 0.05)))[0];
        AffectLedger.CarryAffect(meta, next, ledger.Append(stale).ToArray());

        Assert.Equal(new[] { "keepMe", "gameAffect", "gameAffectHudEnabled", "gameAffectPrivateTurns", "gameAffectCarry" },
            next.Select(pair => pair.Key).ToArray());
        var carry = next["gameAffectCarry"]!.AsArray();
        Assert.Equal(new[] { "a1", "a2" }, carry.Select(e => e!["id"]!.GetValue<string>()).ToArray());
        Assert.Equal(new[] { 40L, 30L }, carry.Select(e => e!["at"]!.GetValue<long>()).ToArray());
        Approx(new[] { 0.9, 0.5 }, carry.Select(e => e!["birth"]!.GetValue<double>()));
        Assert.Null(carry[0]!["i"]); // derived intensity is never stored

        // Empty ledger leaves no carry key.
        var emptyNext = new JsonObject();
        AffectLedger.CarryAffect(new JsonObject { ["gameAffect"] = new JsonObject { ["preset"] = "layered" } }, emptyNext, Array.Empty<AffectEvent>());
        Assert.False(emptyNext.ContainsKey("gameAffectCarry"));
        Assert.True(emptyNext.ContainsKey("gameAffect"));
    }

    [Fact]
    public void Privacy_helpers_and_player_patch_match_golden_vectors()
    {
        Assert.False(AffectLedger.HasPrivateAffect(JsonNode.Parse("{\"gameAffect\":{\"enabled\":false}}")!.AsObject()));
        Assert.True(AffectLedger.HasPrivateAffect(JsonNode.Parse("{\"gameAffect\":{\"preset\":\"classic\"}}")!.AsObject()));
        Assert.True(AffectLedger.HasPrivateAffect(JsonNode.Parse("{\"gameAffectPrivateTurns\":true}")!.AsObject()));
        Assert.True(AffectLedger.HasPrivateAffect(JsonNode.Parse("{\"gameAffectCarry\":[1]}")!.AsObject()));
        Assert.True(AffectLedger.HasPrivateAffect(JsonNode.Parse("{\"gameAffectDeltas\":{\"k\":[1]}}")!.AsObject()));
        Assert.False(AffectLedger.HasPrivateAffect(new JsonObject()));

        var current = JsonNode.Parse("""
        { "gameAffect": { "preset": "classic" }, "gameAffectDeltas": { "k": [1] }, "gameAffectHud": { "hud": 1 }, "gameAffectHudEnabled": false, "x": 1 }
        """)!.AsObject();

        var patch1 = AffectLedger.PlayerAffectPatch(current, JsonNode.Parse("""
        { "gameAffect": { "preset": "wide" }, "gameAffectDeltas": { "evil": 1 }, "gameAffectCandidates": { "a": 1 }, "gameAffectHud": { "fake": 1 }, "gameAffectHudEnabled": true, "x": 2 }
        """)!.AsObject());
        Assert.False(patch1.ContainsKey("gameAffectDeltas"));
        Assert.True(patch1["gameAffectPrivateTurns"]!.GetValue<bool>());
        Assert.Equal("{}", patch1["gameAffectCandidates"]!.ToJsonString());
        Assert.Null(patch1["gameAffectCandidatesTurn"]);
        Assert.Equal("{}", patch1["gameAffectHolders"]!.ToJsonString());
        Assert.Null(patch1["gameAffectPlace"]);
        Assert.Null(patch1["gameAffectLastBlock"]);
        Assert.Null(patch1["gameAffectHud"]);
        Assert.Equal(2, patch1["x"]!.GetValue<int>());
        Assert.Equal("wide", patch1["gameAffect"]!["preset"]!.GetValue<string>());

        var patch2 = AffectLedger.PlayerAffectPatch(current, JsonNode.Parse("""
        { "gameAffect": { "preset": "classic" }, "gameAffectHudEnabled": true, "gameAffectHud": { "fake": 1 } }
        """)!.AsObject());
        Assert.Null(patch2["gameAffectHud"]);
        Assert.False(patch2.ContainsKey("gameAffectPrivateTurns"));
        Assert.True(patch2["gameAffectHudEnabled"]!.GetValue<bool>());

        var patch2NoChange = AffectLedger.PlayerAffectPatch(current, JsonNode.Parse("""
        { "gameAffect": { "preset": "classic" }, "gameAffectHudEnabled": false }
        """)!.AsObject());
        Assert.False(patch2NoChange.ContainsKey("gameAffectHud"));

        var patch3 = AffectLedger.PlayerAffectPatch(
            JsonNode.Parse("{\"gameAffect\":{\"preset\":\"classic\"}}")!.AsObject(),
            JsonNode.Parse("{\"gameAffect\":{\"preset\":\"wide\"}}")!.AsObject());
        Assert.False(patch3.ContainsKey("gameAffectPrivateTurns"));
        Assert.Null(patch3["gameAffectHud"]);
        Assert.Equal("{}", patch3["gameAffectCandidates"]!.ToJsonString());
    }
}
