using System.Text.Json.Nodes;
using FusionRpg.Core.Knowledge;
using Xunit;

namespace FusionRpg.Core.Tests.Knowledge;

/// <summary>
/// W8 T8.2g-2c parity with snapshot <c>ext/knowledge.service.ts buildKnowledgePresence</c>,
/// <c>ext/ripening.service.ts playerJournalEntries</c> and
/// <c>ext/facts.service.ts personCardFactLines</c>. Golden vectors executed from
/// snapshot TS under Node 25 (U3).
/// </summary>
public class KnowledgePresenceJournalTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Scene_place_prefers_world_region_or_place_else_map_label_then_field_site()
    {
        Assert.Equal("Gate", KnowledgeHolders.ScenePlace(Obj("{\"gameMap\":{\"nodes\":[{\"id\":\"n1\",\"label\":\"Gate\"}],\"partyPosition\":\"n1\"}}")));
        Assert.Equal("Forest", KnowledgeHolders.ScenePlace(Obj("{\"gameMap\":{\"cells\":[{\"x\":2,\"y\":3,\"label\":\"Forest\"}],\"partyPosition\":{\"x\":2,\"y\":3}}}")));
        Assert.Equal("missing", KnowledgeHolders.ScenePlace(Obj("{\"gameMap\":{\"partyPosition\":\"missing\"}}")));
        Assert.Equal("n1", KnowledgeHolders.ScenePlace(Obj("{\"gameMap\":{\"partyPosition\":\"n1\"},\"gameWorldRegions\":{\"current\":{\"regionId\":\"r\",\"placeId\":\"p1\"}}}")));
        Assert.Equal("p2", KnowledgeHolders.ScenePlace(Obj("{\"gameMap\":{\"partyPosition\":\"n1\"},\"gameWorldPlaceId\":\"p2\"}")));
        Assert.Equal("p3", KnowledgeHolders.ScenePlace(Obj("{\"gameWorldPlaceId\":\"p3\"}")));
        Assert.Equal("", KnowledgeHolders.ScenePlace(new JsonObject()));
    }

    static JsonObject PresenceMeta() => Obj("""
    {
      "gameMap": {"nodes":[{"id":"n1","label":"Gate"}],"partyPosition":"n1"},
      "gameNpcs": [
        {"id":"g1","name":"Guard","location":"gate"},
        {"id":"g2","name":"Bo","placeId":"river","regionId":"r1"},
        {"id":"g3","name":"Dead","location":"gate","dead":true},
        {"id":"g4","name":"Hidden","location":"gate","hidden":true},
        {"id":"g5","name":"Elsewhere","location":"farm","regionId":"r2"},
        {"id":"g6","name":"NoPlace"}
      ],
      "gameWorldRegions": {"current":{"regionId":"r1"}}
    }
    """);

    static SettingData PresenceSetting() => new()
    {
        Roles = new[]
        {
            new SettingRole { Id = "r1", Name = "Guard", Place = "gate", Aliases = new[] { "Gatekeeper" } },
            new SettingRole { Id = "r2", Name = "Bo", Place = "home" },
            new SettingRole { Id = "r3", Name = "Guard", Place = "gate" },
            new SettingRole { Id = "r4", Name = "Cook", Place = "kitchen" },
            new SettingRole { Id = "r5", Name = "Far", Device = "phone" },
            new SettingRole { Id = "r6", Name = "Nobody", Place = "cellar" },
            new SettingRole { Id = "r7", Name = "Dead", Place = "gate" },
        },
    };

    static (string?, string?, bool?, bool?, string?) Row(KnowledgePresenceView v) => (v.HolderId, v.PlaceId, v.Present, v.Confirmed, v.Channel);
    static (string?, string?, bool?, bool?, string?) E(string? holder, string? place, bool? present, bool? confirmed, string? channel) => (holder, place, present, confirmed, channel);

    [Fact]
    public void Build_presence_lists_party_roles_tracked_npcs_devices_and_skips_unavailable()
    {
        var presence = KnowledgeHolders.BuildKnowledgePresence(PresenceMeta(), PresenceSetting());
        Assert.Equal(new[]
        {
            E("npc:g1", "gate", true, true, "setting"),
            E("npc:g2", "river", true, true, "setting"),
            E("npc:r4", "kitchen", true, true, "setting"),
            E("npc:r5", null, false, false, "device"),
            E("npc:r6", "cellar", true, true, "setting"),
            E("party", "n1", true, true, "scene"),
            E("pc", "n1", true, true, "scene"),
        }, presence.Select(Row).ToArray());
        Assert.True(presence.First(v => v.HolderId == "npc:r5").Remote);
        Assert.DoesNotContain(presence, v => v.HolderId == "npc:g3" || v.HolderId == "npc:g4" || v.HolderId == "npc:g5");

        var transitMeta = PresenceMeta();
        transitMeta["gameTransitStop"] = true;
        transitMeta["gameWorldPlaceId"] = "pz";
        var transit = KnowledgeHolders.BuildKnowledgePresence(transitMeta, null);
        Assert.Equal(new[]
        {
            E("npc:g1", "gate", true, true, "npc"),
            E("npc:g2", "river", true, true, "npc"),
        }, transit.Select(Row).ToArray());

        var deviceMeta = Obj("""
        {
          "gameMap": {"nodes":[{"id":"n1","label":"Gate"}],"partyPosition":"n1"},
          "gameNpcs": [{"id":"t1","name":"Far","location":""}],
          "gameWorldRegions": {"current":{"regionId":"r1"}}
        }
        """);
        var device = KnowledgeHolders.BuildKnowledgePresence(deviceMeta, new SettingData
        {
            Roles = new[] { new SettingRole { Id = "rf", Name = "Far", Device = "call" } },
        });
        Assert.Equal(new[]
        {
            E("npc:t1", null, false, false, "device"),
            E("party", "n1", true, true, "scene"),
            E("pc", "n1", true, true, "scene"),
        }, device.Select(Row).ToArray());
        Assert.True(device[0].Remote);

        var cells = KnowledgeHolders.BuildKnowledgePresence(Obj("""
        {"gameMap":{"cells":[{"x":1,"y":2,"label":"Cell"}],"partyPosition":{"x":1,"y":2}},"gameNpcs":[{"id":"a","name":"A","placeId":"loc"}]}
        """), null);
        Assert.Equal(new[]
        {
            E("npc:a", "loc", true, true, "npc"),
            E("party", "Cell", true, true, "scene"),
            E("pc", "Cell", true, true, "scene"),
        }, cells.Select(Row).ToArray());

        Assert.Empty(KnowledgeHolders.BuildKnowledgePresence(Obj("{\"gameNpcs\":[{\"id\":\"z\",\"name\":\"Z\"}]}"), null));
    }

    [Fact]
    public void Player_journal_entries_keep_observed_rows_and_synthesize_pending_suspicions()
    {
        static KnowledgeEntry Mk(string eventId, string factId, string stance = "suspects", string via = "heard",
            string? holderId = "pc", string? derivedBy = null, string? mention = null, KnowledgeRipening? ripening = null) => new()
        {
            EventId = eventId, HolderId = holderId!, FactId = factId, FactSource = "story", Stance = stance, Via = via,
            DerivedBy = derivedBy, Mention = mention, Ripening = ripening,
            SourceRef = new KnowledgeSourceRef { ChatId = "c", MessageId = "m", SwipeIndex = 0, Owner = "S1", Revision = 1 },
        };
        var entries = new[]
        {
            Mk("e1", "f1", "knows", "seen"),
            Mk("e2", "f2", ripening: new KnowledgeRipening(5000, "r2")),
            Mk("e3", "f3", derivedBy: "mention", mention: "heard words"),
            Mk("e4", "f4"),
            Mk("e5", "f5", "believes", derivedBy: "mention", mention: "quoted"),
            Mk("e6", "f6", holderId: "npc:a"),
            Mk("e7", "f1", "believes"),
            Mk("e8", "f7", "believes", ripening: new KnowledgeRipening(1000, "r8")),
            Mk("e9", "f8", "knows", "seen"),
        };
        var defs = new[]
        {
            new KnowledgeFactDefinition { Id = "f1", Source = "story", Text = "One" },
            new KnowledgeFactDefinition { Id = "f2", Source = "story", Text = "Two" },
            new KnowledgeFactDefinition { Id = "f3", Source = "story" },
        };
        var state = KnowledgeCore.FoldKnowledge(entries, _ => true, defs);
        var meta = Obj("{\"gameSim\":{\"appliedMinute\":3000},\"gameRipening\":{\"days\":5}}");
        var visible = new[] { entries[0], entries[8] };

        var journal = JournalKnowledge.PlayerJournalEntries(state, visible, meta);
        Assert.Equal(7, journal.Count);
        Assert.Equal("e1", journal[0].Observed!.EventId);
        Assert.Equal("e9", journal[6].Observed!.EventId);

        var synth = journal.Where(j => j.Observed is null).ToList();
        Assert.Equal(new[] { "f2", "f3", "f4", "f5", "f7" }, synth.Select(j => j.FactId).ToArray());
        Assert.All(synth, j => Assert.Equal(("pc", "story"), (j.HolderId, j.FactSource)));
        Assert.Equal(new[] { "suspects", "suspects", "suspects", "believes", "believes" }, synth.Select(j => j.Stance).ToArray());
        Assert.Equal(new[] { (string?)null, "heard words", null, "quoted", null }, synth.Select(j => j.Text).ToArray());
        Assert.All(synth, j => Assert.False(j.CanRipen));

        var e2 = synth[0].Ripening!;
        Assert.Equal((5.0, 3.0, false), (e2.Days, e2.Elapsed, e2.Due));
        Assert.Null(synth[1].Ripening);
        var e8 = synth[4].Ripening!;
        Assert.Equal((5.0, 5.0, true), (e8.Days, e8.Elapsed, e8.Due));

        // Without any running ripening, canRipen is true only for undefined (not-found) facts.
        var noRunning = KnowledgeCore.FoldKnowledge(entries.Where(e => e.Ripening is null).ToArray(), _ => true, defs);
        var canRipen = JournalKnowledge.PlayerJournalEntries(noRunning, Array.Empty<KnowledgeEntry>(), meta);
        Assert.Equal(new[]
        {
            ("f3", "heard words", (bool?)false),
            ("f4", (string?)null, true),
            ("f5", "quoted", true),
        }, canRipen.Select(j => (j.FactId, j.Text, j.CanRipen)).ToArray());
    }

    [Fact]
    public void Person_card_fact_lines_pick_best_stance_by_npc_id_world_id_or_npc_key()
    {
        var defs = new[]
        {
            new KnowledgeFactDefinition { Id = "a", Source = "story", Text = "Rumour text", Person = "npc:g1" },
            new KnowledgeFactDefinition { Id = "b", Source = "story", Text = "Known text", Person = "g1" },
            new KnowledgeFactDefinition { Id = "c", Source = "story", Text = "World text", Person = "wg" },
            new KnowledgeFactDefinition { Id = "d", Source = "story", Text = "Other", Person = "npc:x" },
            new KnowledgeFactDefinition { Id = "e", Source = "story", Text = "", Person = "npc:g1" },
        };
        KnowledgeEntry E(string id, string factId, string stance, string via) => new()
        {
            EventId = id, HolderId = "pc", FactId = factId, FactSource = "story", Stance = stance, Via = via,
            SourceRef = new KnowledgeSourceRef { ChatId = "c", MessageId = "m", SwipeIndex = 0, Owner = "S1", Revision = 1 },
        };
        var state = KnowledgeCore.FoldKnowledge(new[]
        {
            E("1", "a", "believes", "heard"), E("2", "b", "knows", "seen"), E("3", "c", "suspects", "reported"),
            E("4", "d", "knows", "seen"), E("5", "e", "knows", "seen"),
        }, _ => true, defs);

        Assert.Equal(new KnowledgeHolders.PersonCardFactLine("Known text", "true", "seen"),
            KnowledgeHolders.PersonCardFactLines(state, new NpcInfo { Id = "g1", WorldId = "wg" }));
        Assert.Equal(new KnowledgeHolders.PersonCardFactLine("World text", "believed", "reported"),
            KnowledgeHolders.PersonCardFactLines(state, new NpcInfo { Id = "other", WorldId = "wg" }));
        Assert.Equal(new KnowledgeHolders.PersonCardFactLine("Other", "true", "seen"),
            KnowledgeHolders.PersonCardFactLines(state, new NpcInfo { Id = "x" }));
        Assert.Null(KnowledgeHolders.PersonCardFactLines(state, new NpcInfo { Id = "nobody" }));
    }
}
