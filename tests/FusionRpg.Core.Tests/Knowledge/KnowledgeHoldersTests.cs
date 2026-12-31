using System.Text.Json.Nodes;
using FusionRpg.Core.Knowledge;
using Xunit;

namespace FusionRpg.Core.Tests.Knowledge;

/// <summary>
/// W8 T8.2g-2b parity with snapshot <c>ext/knowledge.service.ts</c> pure helpers +
/// shared <c>ids.ts</c> stable role helpers. Golden vectors executed from snapshot TS
/// under Node 25 (U3). DB/storage functions are host-side and not ported here.
/// </summary>
public class KnowledgeHoldersTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Stable_role_ids_index_and_fact_ref_keys_match_golden()
    {
        Assert.Equal("r1", KnowledgeHolders.StableSettingRoleId("  r1 ", "Ann", "gate"));
        Assert.Equal("role-628be2fd", KnowledgeHolders.StableSettingRoleId(null, "Bà Tư", "Chợ"));
        Assert.Equal("role-628be2fd", KnowledgeHolders.StableSettingRoleId(null, "Bà Tư", "Chợ"));
        Assert.Equal("role-d407bd3c", KnowledgeHolders.StableSettingRoleId(null, "Bà Tư", "Khác"));

        var indexed = KnowledgeHolders.IndexStableSettingRoles(new[]
        {
            new SettingRole { Id = "a", Name = "An", Place = "gate", Aliases = new[] { "Anh An" } },
            new SettingRole { Name = "Bo", Place = "home", Aliases = new[] { "B", "An" } },
            new SettingRole { Id = "c", Name = "Cu", Place = "road" },
        });
        Assert.Equal(new[] { "a", "role-ec98d169", "c" }, indexed.Roles.Select(r => r.Id).ToArray());
        Assert.Equal(new[] { "anh an", "bo", "b", "cu" }, indexed.NameMap.Keys.ToArray());
        Assert.Equal("a", indexed.NameMap["anh an"]);
        Assert.Equal("role-ec98d169", indexed.NameMap["bo"]);
        Assert.Equal("c", indexed.NameMap["cu"]);
        Assert.False(indexed.NameMap.ContainsKey("an"));
        Assert.Equal("Bo", indexed.IdMap["role-ec98d169"]);

        Assert.Equal("npc:r1", KnowledgeHolders.SettingRoleHolder(new SettingRole { Id = "r1", Name = "A", Place = "p" }));
        Assert.Equal("npc:z", KnowledgeHolders.SettingRoleHolder(new SettingRole { Id = "npc:z", Name = "Z" }));
        Assert.Equal("npc:role-628be2fd", KnowledgeHolders.SettingRoleHolder(new SettingRole { Name = "Bà Tư", Place = "Chợ" }));
        Assert.Equal("story:f1", KnowledgeHolders.FactRefKey("f1", "story"));
        Assert.Equal("f1", KnowledgeHolders.FactRefKey("f1", null));
        Assert.Equal("f1", KnowledgeHolders.FactRefKey("f1", ""));
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", KnowledgeHolders.SceneContentHash("abc"));
        Assert.Equal(300, KnowledgeHolders.KnowledgePromptMax);
    }

    static SettingData Setting() => new()
    {
        Roles = new[]
        {
            new SettingRole
            {
                Id = "r1", Name = "Guard", Place = "gate", Aliases = new[] { "guard" },
                Evidence = new[]
                {
                    new SettingRoleEvidence { Id = " e1 ", Value = "Gate is watched", Kind = "observation" },
                    new SettingRoleEvidence { Id = "e2", Value = "Rumor says dragon", Kind = "rumor", Secret = true },
                    new SettingRoleEvidence { Id = "e3", Kind = "belief", Hidden = true },
                    new SettingRoleEvidence { Id = "e4", Kind = "truth" },
                    new SettingRoleEvidence { Id = " ", Value = "skip" },
                    new SettingRoleEvidence { Id = "e1", Value = "dup" },
                },
            },
            new SettingRole
            {
                Id = "r2", Name = "Cook",
                Evidence = new[] { new SettingRoleEvidence { Id = "e5", Value = "Soup", Kind = "custom", Visibility = "secret" } },
            },
        },
    };

    static JsonObject MetaFixture() => Obj("""
    {
      "gameExtensions": { "FACT": true },
      "gameStory": { "knowledge": [
        { "id": " s1 ", "text": "Story fact", "person": "npc:a" },
        { "id": "s2", "text": "Hidden", "hidden": true },
        { "id": "s3", "secret": true },
        { "id": "s4", "visibility": "secret", "private": true },
        { "id": "" }, "bad",
        { "id": "e1", "text": "dup across sources" }
      ] },
      "gameStudioFacts": [
        { "id": " t1 ", "value": "Temple truth", "kind": "truth" },
        { "id": "t2", "value": "Temple obs", "kind": "observation", "secret": true, "site": "gate", "person": "npc:b", "occurredAtMinute": 120, "binding": { "k": 1 }, "anchor": { "eventId": "ev", "chapter": 2 } },
        { "id": "t3" },
        { "id": "t4", "kind": "belief", "visibility": "secret" },
        { "id": "t1", "value": "dup" }
      ],
      "gameKnownFacts": [
        { "id": " k1 ", "text": "Known", "source": "story" },
        { "factId": "k2", "value": "Val", "factSource": "bogus", "kind": "observation" },
        { "id": "k3", "text": "Denied elsewhere", "secret": true, "site": "gate", "person": "npc:c", "occurredAtMinute": 5, "revision": 2, "derivedBy": "tag", "originRef": { "chatId": "c", "messageId": "m", "swipeIndex": 1, "owner": "S1", "revision": 3 }, "binding": { "z": 2 } },
        { "id": "k2", "text": "dup" },
        { "id": "" },
        { "id": "k4", "kind": "truth", "gmOnly": true }
      ]
    }
    """);

    [Fact]
    public void Build_fact_definitions_dedupes_trims_marks_secrets_and_migrates_kinds()
    {
        var defs = KnowledgeHolders.BuildFactDefinitions(MetaFixture(), Setting());
        Assert.Equal(18, defs.Count);
        Assert.Equal(new[] { "s1", "s2", "s3", "s4", "e1", "t1", "t2", "t3", "t4", "e1", "e2", "e3", "e4", "e5", "k1", "k2", "k3", "k4" },
            defs.Select(d => d.Id).ToArray());
        Assert.Equal(new[] { "story", "story", "story", "story", "story", "studioFacts", "studioFacts", "studioFacts", "studioFacts", "settingEvidence", "settingEvidence", "settingEvidence", "settingEvidence", "settingEvidence", "story", "prose", "prose", "prose" },
            defs.Select(d => d.Source).ToArray());
        Assert.All(defs.Take(13), d => Assert.Equal("fact", d.Kind)); // FACT on: truth/legacy kinds convert; e5 stays custom below
        Assert.Equal("custom", defs[13].Kind);
        Assert.Equal("fact", defs[14].Kind);
        Assert.Equal("fact", defs[15].Kind); // observation converted because FACT enabled
        Assert.Equal("fact", defs[16].Kind);
        Assert.Equal("fact", defs[17].Kind);

        Assert.Equal(new[] { false, true, true, true, false, false, true, false, true, false, true, true, false, true, false, false, true, true },
            defs.Select(d => d.Secret == true).ToArray());
        Assert.Equal("Story fact", defs[0].Text);
        Assert.Equal("npc:a", defs[0].Person);
        Assert.Equal("", defs[2].Text);

        var t2 = defs[6];
        Assert.Equal(("gate", "npc:b", 120.0), (t2.Site, t2.Person, t2.OccurredAtMinute));
        Assert.Equal("{\"k\":1}", t2.Binding!.ToJsonString());
        Assert.Equal("ev", t2.Anchor!["eventId"]!.GetValue<string>());
        Assert.Equal(2, t2.Anchor["chapter"]!.GetValue<int>());

        var e1Setting = defs[9];
        Assert.Equal(("Gate is watched", false), (e1Setting.Text, e1Setting.Secret == true));
        Assert.Equal("e5", defs[13].Id);
        Assert.Equal("Soup", defs[13].Text);

        var k2 = defs[15];
        Assert.Equal(("prose", "Val"), (k2.Source, k2.Text));
        var k3 = defs[16];
        Assert.Equal(("prose", "Denied elsewhere", "gate", "npc:c", 5.0, true),
            (k3.Source, k3.Text, k3.Site, k3.Person, k3.OccurredAtMinute, k3.Secret == true));
        Assert.Equal((2.0, "tag", 3.0), (k3.Revision, k3.DerivedBy, k3.OriginRef!.Revision));
        Assert.Equal("{\"z\":2}", k3.Binding!.ToJsonString());
        Assert.Equal("k4", defs[17].Id);
        Assert.Equal("", defs[17].Text);

        var offMeta = MetaFixture();
        offMeta["gameExtensions"] = new JsonObject();
        var off = KnowledgeHolders.BuildFactDefinitions(offMeta, Setting());
        Assert.Equal("truth", off.First(d => d.Source == "studioFacts" && d.Id == "t1").Kind);
        Assert.Equal("observation", off.First(d => d.Source == "studioFacts" && d.Id == "t2").Kind);
        Assert.Equal("belief", off.First(d => d.Source == "studioFacts" && d.Id == "t4").Kind);
        Assert.Equal("observation", off.First(d => d.Source == "settingEvidence" && d.Id == "e1").Kind);
        Assert.Equal("rumor", off.First(d => d.Source == "settingEvidence" && d.Id == "e2").Kind);
        Assert.Equal("belief", off.First(d => d.Source == "settingEvidence" && d.Id == "e3").Kind);
        Assert.Equal("truth", off.First(d => d.Source == "settingEvidence" && d.Id == "e4").Kind);
        Assert.Equal("custom", off.First(d => d.Source == "settingEvidence" && d.Id == "e5").Kind);
        Assert.Equal("observation", off.First(d => d.Id == "k2").Kind);
        Assert.Equal("truth", off.First(d => d.Id == "k4").Kind);
    }

    [Fact]
    public void Setting_baseline_entries_follow_migration_holders_ordering_and_anchors()
    {
        var defs = KnowledgeHolders.BuildFactDefinitions(MetaFixture(), Setting());
        var meta = Obj("""
        {
          "gameExtensions": { "FACT": true },
          "gameNpcs": [{"id":"g1","name":"Guard"},{"id":"g2","name":"Bo"},{"id":"g3","name":"Cook","worldId":"w3"},{"id":"g4","name":"Other"}],
          "gameStudioFacts": [
            {"id":"t1","kind":"observation","known":["*","party","player","npc:n1","guard","g2","ghost","npc:n1"]},
            {"id":"t2","kind":"truth","known":["party"]},
            {"id":"t4","kind":"custom","known":["Bo"]},
            {"id":"t5","kind":"custom","known":[]},
            {"id":"unknown","kind":"observation","known":["party"]},
            {"id":"t3","kind":"belief"}
          ]
        }
        """);
        var entries = KnowledgeHolders.SettingBaselineEntries(Setting(), defs, "chat-1", meta);
        Assert.Equal(new[]
        {
            ("party", "t1", "knows", "seen", 0.0, false),
            ("npc:n1", "t1", "knows", "seen", 1.0, false),
            ("npc:r1", "t1", "knows", "seen", 2.0, false),
            ("npc:g2", "t1", "knows", "seen", 3.0, false),
            ("npc:ghost", "t1", "knows", "seen", 4.0, false),
            ("party", "t2", "knows", "read", 5.0, false),
            ("npc:Bo", "t4", "knows", "read", 6.0, false),
            ("party", "t3", "believes", "inferred", 7.0, false),
            ("npc:g1", "e2", "believes", "heard", 8.0, true),
            ("npc:g1", "e3", "believes", "inferred", 9.0, true),
            ("npc:g1", "e1", "knows", "seen", 10.0, false),
            ("npc:g3", "e5", "knows", "seen", 11.0, true),
        }, entries.Select(e => (e.HolderId, e.FactId, e.Stance, e.Via, e.Ordinal!.Value, e.Anchor is not null)).ToArray());

        var first = entries[0];
        Assert.Equal("open:chat-1:party:studioFacts:t1", first.EventId);
        Assert.Equal("studioFacts", first.FactSource);
        Assert.Equal(("chat-1", "studio", "open:chat-1:party:studioFacts:t1", 0.0),
            (first.SourceRef.ChatId, first.SourceRef.Owner, first.SourceRef.EventId, first.SourceRef.Revision));
        var secretAnchor = entries[8].Anchor!;
        Assert.Equal(("", 0L), (secretAnchor.MessageId, secretAnchor.SwipeIndex));
        Assert.Equal("settingEvidence", entries[8].FactSource);
        Assert.Equal("e5", entries[11].FactId);
        Assert.Equal("npc:g3", entries[11].HolderId);

        // Without FACT migration, studio-fact rows add no entries (evidence kinds stay as authored).
        var offMeta = Obj("{\"gameNpcs\":[{\"id\":\"g1\",\"name\":\"Guard\"}]}");
        var offSetting = new SettingData
        {
            Roles = new[]
            {
                new SettingRole
                {
                    Id = "r1", Name = "Guard",
                    Evidence = new[]
                    {
                        new SettingRoleEvidence { Id = "g1f", Kind = "observation", Value = "x" },
                        new SettingRoleEvidence { Id = "g2f", Kind = "rumor", Value = "y" },
                        new SettingRoleEvidence { Id = "g3f", Kind = "truth", Value = "z" },
                    },
                },
            },
        };
        var offDefs = KnowledgeHolders.BuildFactDefinitions(offMeta, offSetting);
        var offEntries = KnowledgeHolders.SettingBaselineEntries(Setting(), offDefs, "chat-2", Obj("{\"gameNpcs\":[{\"id\":\"g1\",\"name\":\"Guard\"}]}"));
        Assert.Empty(offEntries);
    }

    [Fact]
    public void Parse_entry_rows_reads_events_or_entries_and_skips_bad_shapes()
    {
        var state = """
        {"schemaVersion":1,"events":[
          {"eventId":"ev1","holderId":"pc","factId":"f1","factSource":"story","stance":"knows","via":"seen","sourceRef":{"chatId":"c","messageId":"m","swipeIndex":2,"owner":"S1","revision":4,"eventId":"x"},"anchor":{"messageId":"m","swipeIndex":2},"ordinal":3,"atMinute":10,"ripening":{"untilMinute":500,"receiptId":"r"}},
          {"eventId":"ev2","holderId":"pc","factId":"f2","stance":"believes","via":"heard","sourceRef":{}},
          {"eventId":"bad","holderId":"pc","factId":"f","stance":"knows","via":"seen"},
          null,"x"
        ]}
        """;
        var parsed = KnowledgeHolders.ParseEntryRows(state);
        Assert.Equal(2, parsed.Count);
        var ev1 = parsed[0];
        Assert.Equal(("ev1", "f1", "story", "knows", "seen"), (ev1.EventId, ev1.FactId, ev1.FactSource, ev1.Stance, ev1.Via));
        Assert.Equal(("c", "m", 2L, "S1", 4.0, "x"), (ev1.SourceRef.ChatId, ev1.SourceRef.MessageId, ev1.SourceRef.SwipeIndex, ev1.SourceRef.Owner, ev1.SourceRef.Revision, ev1.SourceRef.EventId));
        Assert.Equal(("m", 2L), (ev1.Anchor!.MessageId, ev1.Anchor.SwipeIndex));
        Assert.Equal(3, ev1.Ordinal);
        Assert.Equal(new KnowledgeRipening(500, "r"), ev1.Ripening);
        Assert.Equal(10, ev1.AtMinute);
        var ev2 = parsed[1];
        Assert.Equal(("ev2", "believes", "heard"), (ev2.EventId, ev2.Stance, ev2.Via));
        Assert.Equal(("", "", 0L, "", null, 0.0),
            (ev2.SourceRef.ChatId, ev2.SourceRef.MessageId, ev2.SourceRef.SwipeIndex, ev2.SourceRef.Owner, ev2.SourceRef.EventId, ev2.SourceRef.Revision));
        Assert.Null(ev2.Anchor);
        Assert.Null(ev2.Ripening);
        Assert.Null(ev2.AtMinute);

        var entriesKey = KnowledgeHolders.ParseEntryRows("{\"entries\":[{\"eventId\":\"x\",\"holderId\":\"a\",\"factId\":\"b\",\"via\":\"seen\",\"stance\":\"knows\",\"sourceRef\":{\"owner\":\"o\"}}]}");
        Assert.Equal(new[] { "x" }, entriesKey.Select(e => e.EventId).ToArray());
        Assert.Equal("o", entriesKey[0].SourceRef.Owner);
        Assert.Empty(KnowledgeHolders.ParseEntryRows("not json"));
        Assert.Empty(KnowledgeHolders.ParseEntryRows("[]"));
        Assert.Empty(KnowledgeHolders.ParseEntryRows("{}"));
    }

    [Fact]
    public void Action_keys_public_dto_and_render_wrappers_match_golden()
    {
        var defs = new[]
        {
            new KnowledgeFactDefinition { Id = "f1", Source = "story", Text = "A" },
            new KnowledgeFactDefinition { Id = "dup", Source = "story", Text = "S" },
            new KnowledgeFactDefinition { Id = "dup", Source = "prose", Text = "P" },
            new KnowledgeFactDefinition { Id = "f2", Source = "story", Text = "B", Secret = true },
            new KnowledgeFactDefinition { Id = "f3", Source = "story", Text = "C" },
        };
        KnowledgeEntry E(string id, string holder, string fact, string stance, string via, string message, string? from = null, string? source = "story") => new()
        {
            EventId = id, HolderId = holder, FactId = fact, FactSource = source, Stance = stance, Via = via,
            FromHolderId = from, SourceRef = new KnowledgeSourceRef { ChatId = "c", MessageId = message, SwipeIndex = 0, Owner = "S1", Revision = 1 },
        };
        var state = KnowledgeCore.FoldKnowledge(new[]
        {
            E("1", "pc", "f1", "knows", "seen", "m1"),
            E("2", "pc", "f2", "knows", "seen", "m1"),
            E("3", "pc", "dup", "knows", "seen", "m2"),
            E("4", "pc", "f3", "suspects", "heard", "m2"),
            E("5", "party", "f1", "knows", "read", "m3"),
            E("6", "party", "f3", "believes", "heard", "m3", "pc"),
            E("7", "pc", "undef", "knows", "seen", "m4", null, null),
        }, _ => true, defs);

        Assert.Equal(new[] { "story:dup", "story:f1", "f1" }, KnowledgeHolders.ActionKeysForKnowledge(state, true).ToArray());
        Assert.Equal(new[] { "story:dup", "story:f1", "f1", "story:f3", "f3" }, KnowledgeHolders.ActionKeysForKnowledge(state, false).ToArray());

        var dto = KnowledgeHolders.PublicKnowledgeDto(state);
        Assert.Equal(new[] { "dup", "f1", "f3" }, dto.Select(f => f.FactId).ToArray());
        Assert.Equal(new[] { "story", "story", "story" }, dto.Select(f => f.FactSource ?? "").ToArray());
        Assert.Equal(new[] { "knows", "knows", "suspects" }, dto.Select(f => f.Stance).ToArray());
        Assert.Equal(new[] { "seen", "seen", "heard" }, dto.Select(f => f.Via).ToArray());
        Assert.All(dto, f => Assert.Null(f.FromHolderId));
        Assert.Equal(new[] { "S", "A", "C" }, dto.Select(f => f.Text).ToArray());

        Assert.Equal(new[] { "dup", "f1", "f3" }, KnowledgeHolders.HolderKnowledgeFor(state, "pc", "player").Facts.Select(f => f.FactId).ToArray());
        Assert.Equal("CLUE_BOARD (gm): fact f1 — holders: pc (seen), party (read)…", KnowledgeHolders.ClueBoardFromState(state, 60));
        Assert.Equal("KNOWLEDGE (view: pc): knows dup (seen, source m2); knows f1 (seen, source m1);…", KnowledgeHolders.KnowledgeBlockFor(state, "pc", "player", 80));
    }

    [Fact]
    public void Resolve_setting_or_npc_holder_matches_golden_rules()
    {
        var meta = Obj("""
        {"gameNpcs":[
          {"id":"g1","name":"Guard","worldId":"wg1","aliases":["G"]},
          {"id":"g2","name":"Bo"},
          {"id":"g3","name":"Bo"},
          {"id":"g4","name":"Cook","location":"kitchen"}
        ]}
        """);
        var setting = new SettingData
        {
            Roles = new[]
            {
                new SettingRole { Id = "r1", Name = "Guard", Place = "gate", Aliases = new[] { "Gatekeeper" } },
                new SettingRole { Id = "r2", Name = "Cook", Place = "kitchen" },
                new SettingRole { Id = "r3", Name = "Twin", Aliases = new[] { "T" } },
                new SettingRole { Id = "r4", Name = "Twin", Aliases = new[] { "T2" } },
                new SettingRole { Name = "Nameless", Place = "road", Aliases = new[] { "N" } },
                new SettingRole { Id = "r5", Name = "Bo", Place = "home" },
            },
        };

        void Expect(string? raw, bool ok, string? holder, string? code = null, string? roleId = null, string? npcId = null)
        {
            var result = KnowledgeHolders.ResolveSettingOrNpcHolder(raw, meta, setting);
            Assert.Equal((ok, holder, code, roleId, npcId),
                (result.Ok, result.HolderId, result.Code, result.Role?.Id, result.Npc?.Id));
        }

        Expect("pc", true, "pc");
        Expect("Player", true, "pc");
        Expect("PARTY", true, "party");
        Expect(" hero ", true, "pc");
        Expect("guard", true, "npc:g1", null, "r1", "g1");
        Expect("Gatekeeper", true, "npc:g1", null, "r1", "g1");
        Expect("npc:r1", true, "npc:g1", null, "r1", "g1");
        Expect("role:r1", true, "npc:g1", null, "r1", "g1");
        Expect("g1", true, "npc:g1", null, null, "g1");
        Expect("wg1", true, "npc:g1", null, null, "g1");
        Expect("G", true, "npc:g1", null, null, "g1");
        Expect("Bo", false, null, "ambiguous_holder");
        Expect("cook", true, "npc:g4", null, "r2", "g4");
        Expect("Cook", true, "npc:g4", null, "r2", "g4");
        Expect("r3", true, "npc:r3", null, "r3", null);
        Expect("T", true, "npc:r3", null, "r3", null);
        Expect("T2", true, "npc:r4", null, "r4", null);
        Expect("nameless", true, "npc:role-9c7da0ff", null, "role-9c7da0ff", null);
        Expect("N", true, "npc:role-9c7da0ff", null, "role-9c7da0ff", null);
        Expect("", false, null, "unknown_holder");
        Expect(null, true, "pc");
        Expect("ghost", false, null, "unknown_holder");
        Expect("npc:g2", true, "npc:g2", null, null, "g2");
        Expect("npc:zz", false, null, "unknown_holder");
    }
}
