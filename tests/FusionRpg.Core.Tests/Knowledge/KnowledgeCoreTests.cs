using System.Text.Json.Nodes;
using FusionRpg.Core.Knowledge;
using Xunit;

namespace FusionRpg.Core.Tests.Knowledge;

/// <summary>
/// W8 T8.2g-1 parity with snapshot <c>shared/features/ext/knowledge/{types,fold}.ts</c> and
/// <c>ext/knowledge-privacy.ts</c>. Golden vectors executed from snapshot TS under Node 25
/// (U3; snapshot has no tests).
/// </summary>
public class KnowledgeCoreTests
{
    static KnowledgeSourceRef Ref(string message, long swipe = 0, string owner = "S1", double revision = 1, string chat = "c1") =>
        new() { ChatId = chat, MessageId = message, SwipeIndex = swipe, Owner = owner, Revision = revision };

    static KnowledgeEntry Entry(string eventId = "e0", string holderId = "pc", string factId = "f1",
        string? factSource = "story", string stance = "knows", string via = "seen", string message = "m1",
        double? ordinal = null, string? fromHolderId = null, KnowledgeSourceRef? sourceRef = null,
        double? atMinute = null, string? derivedBy = null, KnowledgeRipening? ripening = null) =>
        new()
        {
            EventId = eventId, HolderId = holderId, FactId = factId, FactSource = factSource, Stance = stance,
            Via = via, FromHolderId = fromHolderId, SourceRef = sourceRef ?? Ref(message), Ordinal = ordinal,
            AtMinute = atMinute, DerivedBy = derivedBy, Ripening = ripening,
        };

    static KnowledgeEntry WithAnchor(KnowledgeEntry entry, KnowledgeAnchor anchor)
    {
        entry.Anchor = anchor;
        return entry;
    }

    static KnowledgeFactDefinition[] Definitions() => new[]
    {
        new KnowledgeFactDefinition { Id = "f1", Source = "story", Text = "The gate  is   open" },
        new KnowledgeFactDefinition { Id = "f2", Source = "story", Text = "Secret treasure", Secret = true },
        new KnowledgeFactDefinition { Id = "f3", Source = "story", Text = "Gate rumor" },
        new KnowledgeFactDefinition { Id = "f1", Source = "story", Text = "duplicate" },
        new KnowledgeFactDefinition { Id = "f1", Source = "prose", Text = "other source" },
        new KnowledgeFactDefinition { Id = "s", Source = "prose", Text = "short" },
    };

    [Fact]
    public void Resolve_fact_via_strength_and_secret_match_golden()
    {
        var defs = Definitions();
        var resolved = KnowledgeCore.ResolveKnowledgeFact(defs, "f1", "story");
        Assert.True(resolved.Ok);
        Assert.Equal("The gate  is   open", resolved.Definition!.Text);

        var ambiguous = KnowledgeCore.ResolveKnowledgeFact(defs, "f1");
        Assert.Equal((false, "ambiguous_fact"), (ambiguous.Ok, ambiguous.Code));
        Assert.Equal("not_found", KnowledgeCore.ResolveKnowledgeFact(defs, "nope").Code);

        var two = new[]
        {
            new KnowledgeFactDefinition { Id = "g", Source = "story", Text = "x" },
            new KnowledgeFactDefinition { Id = "g", Source = "prose", Text = "y" },
        };
        Assert.Equal("ambiguous_fact", KnowledgeCore.ResolveKnowledgeFact(two, "g").Code);
        Assert.Equal("y", KnowledgeCore.ResolveKnowledgeFact(two, "g", "prose").Definition!.Text);

        Assert.Equal(new[] { 5, 5, 4, 3, 2, 0 },
            new[] { "seen", "read", "heard", "reported", "inferred", "bogus" }.Select(KnowledgeCore.KnowledgeViaStrength).ToArray());
        Assert.True(KnowledgeCore.IsSecretKnowledgeFact(defs[1]));
        Assert.False(KnowledgeCore.IsSecretKnowledgeFact(defs[0]));
        Assert.False(KnowledgeCore.IsSecretKnowledgeFact(null));
        Assert.Equal(300, KnowledgeCore.KnowledgeBlockMax);
    }

    static KnowledgeEntry[] FoldEntries() => new[]
    {
        Entry("e1", via: "heard", stance: "believes", ordinal: 2),
        Entry("e2", via: "seen", stance: "knows", ordinal: 1, fromHolderId: "npc:a"),
        Entry("e3", via: "read", stance: "suspects", ordinal: 1),
        Entry("e1", via: "inferred", stance: "denies", ordinal: 0),
        Entry("e4", factId: "f2", via: "seen", stance: "knows", ordinal: 2),
        Entry("e5", holderId: "npc:b", factId: "f3", stance: "knows", via: "heard", sourceRef: Ref("m2", 1, "S1", 3)),
        Entry("e6", holderId: "npc:b", factId: "f3", stance: "denies", via: "seen", sourceRef: Ref("m2", 1, "S1", 3)),
        Entry("e7", factId: "f1", sourceRef: Ref("m3")),
        Entry("e8", holderId: "player", factId: "f1", factSource: "prose", via: "reported"),
        Entry("e9", factId: "undef"),
        null!,
    };

    [Fact]
    public void Fold_orders_dedupes_definitions_and_builds_conflicts()
    {
        var folded = KnowledgeCore.FoldKnowledge(FoldEntries(), null, Definitions());
        Assert.Equal(new[] { "e1", "e5", "e6", "e7", "e8", "e9", "e2", "e3", "e4" }, folded.Entries.Select(e => e.EventId).ToArray());
        Assert.Equal(new[] { "story:f1", "story:f2", "story:f3", "prose:f1", "prose:s" },
            folded.Definitions.Select(d => KnowledgeCore.DefinitionKey(d.Source, d.Id)).ToArray());

        Assert.Equal(2, folded.Conflicts.Count);
        var npcConflict = folded.Conflicts[0];
        Assert.Equal(("npc:b", "f3", "story"), (npcConflict.HolderId, npcConflict.FactId, npcConflict.FactSource));
        Assert.Equal(new[] { "knows", "denies" }, npcConflict.Stances.ToArray());
        var pcConflict = folded.Conflicts[1];
        Assert.Equal(("pc", "f1", "story"), (pcConflict.HolderId, pcConflict.FactId, pcConflict.FactSource));
        Assert.Equal(new[] { "knows", "suspects", "denies" }, pcConflict.Stances.ToArray());

        var live = KnowledgeCore.FoldKnowledge(FoldEntries(), sourceRef => sourceRef.MessageId != "m2", Definitions());
        Assert.Equal(new[] { "e1", "e7", "e8", "e9", "e2", "e3", "e4" }, live.Entries.Select(e => e.EventId).ToArray());

        Assert.True(KnowledgeCore.IsPendingKnowledge(new KnowledgeEntry { Ripening = new KnowledgeRipening(10, "r") }));
        Assert.True(KnowledgeCore.IsPendingKnowledge(new KnowledgeEntry { DerivedBy = "mention", Via = "heard" }));
        Assert.False(KnowledgeCore.IsPendingKnowledge(new KnowledgeEntry { DerivedBy = "mention", Via = "seen" }));
        Assert.Equal(new[] { "e1", "e5", "e6", "e7", "e8", "e9", "e2", "e3", "e4" },
            folded.Entries.Select(e => e.EventId).ToArray());
    }

    [Fact]
    public void Holder_views_apply_pov_privacy_pending_and_gm_visibility()
    {
        var folded = KnowledgeCore.FoldKnowledge(FoldEntries(), null, Definitions());

        var pcPlayer = KnowledgeCore.HolderKnowledge(folded, "pc", "player");
        var playerFact = Assert.Single(pcPlayer.Facts);
        Assert.Equal(("pc", "f1", "story", "knows", "seen", "npc:a"), (playerFact.HolderId, playerFact.FactId, playerFact.FactSource, playerFact.Stance, playerFact.Via, playerFact.FromHolderId));
        Assert.Equal(new[] { "read", "seen", "inferred" }, playerFact.Vias.ToArray());
        Assert.Equal(new[] { "m1", "m3" }, playerFact.SourceRefs.Select(r => r.MessageId).ToArray());
        Assert.Equal("The gate  is   open", playerFact.Text);
        Assert.False(playerFact.Secret);
        Assert.Null(playerFact.DerivedBy);
        Assert.Equal(new[] { "e1", "e7", "e2", "e3" }, pcPlayer.Entries.Select(e => e.EventId).ToArray());

        var pcActor = KnowledgeCore.HolderKnowledge(folded, "pc", "actor");
        Assert.Equal(new[] { "f1", "f2" }, pcActor.Facts.Select(f => f.FactId).ToArray());
        Assert.Equal(new[] { "e1", "e7", "e9", "e2", "e3", "e4" }, pcActor.Entries.Select(e => e.EventId).ToArray());
        Assert.True(pcActor.Facts[1].Secret);
        var playerAlias = KnowledgeCore.HolderKnowledge(folded, "player", "actor");
        Assert.Equal("pc", playerAlias.HolderId);
        Assert.Equal(new[] { "f1", "f2" }, playerAlias.Facts.Select(f => f.FactId).ToArray());

        var npcActor = KnowledgeCore.HolderKnowledge(folded, "npc:b", "actor");
        var npcFact = Assert.Single(npcActor.Facts);
        Assert.Equal(("f3", "knows", "seen"), (npcFact.FactId, npcFact.Stance, npcFact.Via));
        Assert.Equal(new[] { "seen", "heard" }, npcFact.Vias.ToArray());
        Assert.Equal("Gate rumor", npcFact.Text);
        Assert.Equal(new[] { "e5", "e6" }, npcActor.Entries.Select(e => e.EventId).ToArray());

        var pcGm = KnowledgeCore.HolderKnowledge(folded, "pc", "gm");
        Assert.Equal(new[] { "f3", "f1", "f2", "undef", "f1" }, pcGm.Facts.Select(f => f.FactId).ToArray());
        Assert.Equal(new[] { "story", "story", "story", "story", "prose" }, pcGm.Facts.Select(f => f.FactSource ?? "").ToArray());
        Assert.Null(pcGm.Facts[3].Text);
        Assert.Equal("player", pcGm.Facts[4].HolderId);
        Assert.Equal(new[] { "e1", "e5", "e6", "e7", "e8", "e9", "e2", "e3", "e4" }, pcGm.Entries.Select(e => e.EventId).ToArray());
    }

    [Fact]
    public void Render_knowledge_blocks_and_clue_board_match_golden_strings()
    {
        var folded = KnowledgeCore.FoldKnowledge(FoldEntries(), null, Definitions());
        Assert.Equal("KNOWLEDGE (view: pc): knows f1 (seen, source m1 from npc:a).",
            KnowledgeCore.KnowledgeBlockForHolder(folded, "pc", "player").Text);
        Assert.Equal("KNOWLEDGE (view: pc): knows f1 (seen, source m1 from npc:a); knows f2 (seen, source m1).",
            KnowledgeCore.KnowledgeBlockForHolder(folded, "pc", "actor").Text);
        Assert.Equal("KNOWLEDGE (view: npc:b): knows f3 (seen, source m2).",
            KnowledgeCore.KnowledgeBlockForHolder(folded, "npc:b", "actor").Text);
        Assert.Equal("KNOWLEDGE (view: pc): knows f3 (seen, source m2); knows f1 (seen, source m1 from npc:a); knows f2 (seen, source m1); knows undef (seen, source m1); knows f1 (reported).",
            KnowledgeCore.KnowledgeBlockForHolder(folded, "pc", "gm").Text);
        Assert.Equal("", KnowledgeCore.RenderKnowledgeBlock(new KnowledgeView { HolderId = "pc", Facts = Array.Empty<KnowledgeFactView>() }));

        Assert.Equal("CLUE_BOARD (gm): fact f1 — holders: pc (inferred), pc (seen), pc (read); fact f3 — holders: npc:b (heard), npc:b (seen); fact f1 — holders: player (reported); fact undef — holders: pc (seen); fact f2 — holders: pc (seen); conflict npc:b f3 (knows/denies); conflict pc f1 (knows/suspects/denies).",
            KnowledgeCore.RenderClueBoard(folded));
        Assert.Equal("CLUE_BOARD (gm): fact f1 — ho…", KnowledgeCore.RenderClueBoard(folded, 30));
        Assert.Equal("", KnowledgeCore.RenderClueBoard(new KnowledgeState()));
    }

    [Fact]
    public void Derive_knowledge_fires_clue_rules_once_copies_provenance_and_reports_conflicts()
    {
        var defs = Definitions();
        var state = KnowledgeCore.FoldKnowledge(new[]
        {
            WithAnchor(Entry("d1", holderId: "npc:a", factId: "f1", sourceRef: Ref("m1", 0, "S1", 2), atMinute: 5, ordinal: 1,
                message: "m1"), new KnowledgeAnchor("m1", 0)),
            Entry("d2", holderId: "npc:b", factId: "f3", stance: "denies", sourceRef: Ref("m2")),
            Entry("d3", holderId: "npc:b", factId: "f1", sourceRef: Ref("m2")),
        }, _ => true, defs);
        var rules = new[]
        {
            new ClueRule { Id = "r2", Requires = new[] { new ClueRuleRequirement { HolderId = "npc:a", FactId = "f1", FactSource = "story" } },
                Yields = new[] { new ClueRuleYield { FactId = "f3", FactSource = "story" } } },
            new ClueRule { Id = "r1", Requires = new[] { new ClueRuleRequirement { HolderId = "npc:a", FactId = "f1" } },
                Yields = new[] { new ClueRuleYield { FactId = "f2", FactSource = "story", Stance = "believes" } } },
            new ClueRule { Id = "r3", Requires = new[] { new ClueRuleRequirement { HolderId = "npc:b", FactId = "f3" } },
                Yields = new[] { new ClueRuleYield { FactId = "f1" } } },
            new ClueRule { Id = "r4", Requires = new[]
                { new ClueRuleRequirement { HolderId = "npc:a", FactId = "f1" }, new ClueRuleRequirement { HolderId = "npc:b", FactId = "f1" } },
                Yields = new[] { new ClueRuleYield { FactId = "f3" } } },
            new ClueRule { Id = "r5", Requires = new[] { new ClueRuleRequirement { HolderId = "npc:x", FactId = "f1" } },
                Yields = new[] { new ClueRuleYield { FactId = "f2" } } },
        };
        var derived = KnowledgeCore.DeriveKnowledge(state, rules);
        var only = Assert.Single(derived.Derived);
        Assert.Equal("clue:r2:npc:a:story:f3", only.EventId);
        Assert.Equal(("npc:a", "f3", "story", "knows", "inferred"), (only.HolderId, only.FactId, only.FactSource, only.Stance, only.Via));
        Assert.Equal(5, only.AtMinute);
        Assert.Equal(("S1", 2.0, "m1", 0L), (only.SourceRef.Owner, only.SourceRef.Revision, only.SourceRef.MessageId, only.SourceRef.SwipeIndex));
        Assert.Equal("r2", only.DerivedBy);
        Assert.Equal(1, only.Ordinal);
        Assert.Equal(("m1", 0L), (only.Anchor!.MessageId, only.Anchor.SwipeIndex));
        Assert.Empty(derived.Contradictions);
        Assert.Equal(new[] { ("f1", "knows", "seen"), ("f3", "knows", "inferred") },
            KnowledgeCore.HolderKnowledge(derived.State, "npc:a", "actor").Facts.Select(f => (f.FactId, f.Stance, f.Via)).ToArray());
        Assert.Empty(KnowledgeCore.DeriveKnowledge(derived.State, rules).Derived);
    }

    [Fact]
    public void Privacy_terms_redaction_stream_prefix_and_projection_match_golden()
    {
        var state = KnowledgeCore.FoldKnowledge(new[]
        {
            Entry("p1", factId: "f1", factSource: "story"),
            Entry("p2", factId: "f2", factSource: "story"),
        }, _ => true, new[]
        {
            new KnowledgeFactDefinition { Id = "f1", Source = "story", Text = "The gate  is   open" },
            new KnowledgeFactDefinition { Id = "secret_id_long", Source = "story", Text = " Secret treasure ", Secret = true },
            new KnowledgeFactDefinition { Id = "x", Source = "story", Text = "hidden short", Secret = true },
            new KnowledgeFactDefinition { Id = "y", Source = "story", Text = "", Secret = true },
        });
        Assert.Equal(new[] { "Secret treasure", "secret_id_long", "hidden short" },
            KnowledgePrivacyTools.PrivateTerms(state).ToArray());
        Assert.Equal(new[] { "Secret treasure", "secret_id_long", "hidden short" },
            KnowledgePrivacyTools.PrivateTerms(state, "npc:b").ToArray());
        Assert.Equal("knows (seen) The gate is open",
            KnowledgePrivacyTools.VisibleKnowledgeText(KnowledgeCore.HolderKnowledge(state, "pc", "actor").Facts));

        var engine = KnowledgePrivacyTools.KnowledgePrivacy(state)!;
        Assert.Equal("The […] and […] here", engine.Redact("The secret_id_long and Secret treasure here"));
        Assert.Equal(" nothing ", engine.Redact(" nothing "));
        var projected = engine.Project(JsonNode.Parse("{\"a\":\"fetch Secret treasure!\",\"b\":[\"x secret_id_long\",5,{\"c\":\"ok\"}],\"n\":null}"));
        Assert.Equal("{\"a\":\"fetch […]!\",\"b\":[\"x […]\",5,{\"c\":\"ok\"}],\"n\":null}",
            FusionRpg.Core.Hashing.JsJson.Stringify(projected));

        Assert.Equal("look: ", engine.Push("look: Sec"));
        Assert.Equal("", engine.Push("ret trea"));
        Assert.Equal("[…]!", engine.Push("sure!"));
        Assert.Equal("", engine.Flush());
        Assert.Equal("", engine.Push(""));
        Assert.Equal("", engine.Flush());

        Assert.NotNull(KnowledgePrivacyTools.KnowledgePrivacy(state, "pc")); // other secrets still denied for a secret-knowing actor
        Assert.NotNull(KnowledgePrivacyTools.KnowledgePrivacy(state, "npc:b"));
        var allVisible = KnowledgeCore.FoldKnowledge(new[]
        {
            Entry("a", holderId: "npc:b", factId: "secret_id_long", factSource: "story", via: "seen"),
        }, _ => true, new[]
        {
            new KnowledgeFactDefinition { Id = "secret_id_long", Source = "story", Text = "Secret treasure", Secret = true },
        });
        Assert.Null(KnowledgePrivacyTools.KnowledgePrivacy(allVisible, "npc:b"));
    }
}
