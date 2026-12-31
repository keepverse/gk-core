using System.Text.Json.Nodes;
using FusionRpg.Core.Knowledge;
using Xunit;

namespace FusionRpg.Core.Tests.Knowledge;

/// <summary>
/// W8 T8.2g-2 parity with snapshot <c>shared/features/ext/ripening.ts</c> and the
/// structured parts of <c>shared/features/ext/knowledge/clue.ts</c> (readClueRules,
/// remapKnowledgeEntries). Golden vectors executed from snapshot TS under Node 25 (U3).
/// D11: prose [knowledge:]/[clue:] tag readers/redactor/stream filter are not ported.
/// </summary>
public class KnowledgeRipeningClueTests
{
    static KnowledgeSourceRef Ref(string message = "m1", long swipe = 0, string owner = "S1", double rev = 1) =>
        new() { ChatId = "c1", MessageId = message, SwipeIndex = swipe, Owner = owner, Revision = rev };

    static KnowledgeEntry Entry(string eventId, string holderId, string factId, string? factSource = "story",
        string stance = "suspects", string via = "heard", KnowledgeSourceRef? sourceRef = null,
        KnowledgeAnchor? anchor = null, KnowledgeRipening? ripening = null, string? derivedBy = null) =>
        new()
        {
            EventId = eventId, HolderId = holderId, FactId = factId, FactSource = factSource, Stance = stance,
            Via = via, SourceRef = sourceRef ?? Ref(), Anchor = anchor, Ripening = ripening, DerivedBy = derivedBy,
        };

    static KnowledgeFactDefinition[] Defs() => new[]
    {
        new KnowledgeFactDefinition { Id = "f1", Source = "story", Text = "Known fact" },
        new KnowledgeFactDefinition { Id = "f3", Source = "story", Text = "Third" },
    };

    [Fact]
    public void Can_start_ripening_validates_days_holder_definition_and_suspicion()
    {
        var entries = new[]
        {
            Entry("e1", "pc", "f1", stance: "suspects", via: "heard", anchor: new KnowledgeAnchor("m1", 2)),
            Entry("e3", "pc", "f3", stance: "denies", via: "seen", ripening: new KnowledgeRipening(5000, "rc-1")),
        };
        var defs = Defs();

        Assert.Equal("already_ripening", Ripening.CanStart(entries, defs, "pc", "f1", null, 7, 2500, "r").Code);
        Assert.Equal("bad_days", Ripening.CanStart(entries, defs, "pc", "f1", null, 0, 2500, "r").Code);
        Assert.Equal("bad_days", Ripening.CanStart(entries, defs, "pc", "f1", null, 1.5, 2500, "r").Code);
        Assert.Equal("bad_days", Ripening.CanStart(entries, defs, "pc", "f1", null, 7, 1e16, "r").Code);
        Assert.Equal("bad_days", Ripening.CanStart(entries, defs, "pc", "f9", "story", 7, 2500.6, "rc-9").Code);

        // Clean suspicion against an existing definition → defined.
        var suspicionOnly = new[] { Entry("e1", "pc", "f1", stance: "suspects") };
        Assert.Equal("defined", Ripening.CanStart(suspicionOnly, defs, "pc", "f1", "story", 7, 100, "r").Code);

        var freeEntries = new[]
        {
            Entry("e9", "pc", "f9", sourceRef: Ref(), stance: "suspects"),
            Entry("e10", "pc", "f9", factSource: null, stance: "believes"),
            Entry("e11", "npc:a", "f9", stance: "suspects"),
        };
        var started = Ripening.CanStart(freeEntries, defs, "pc", "f9", null, 7, 2500, "rc-9");
        Assert.True(started.Ok);
        Assert.Equal(12580, started.UntilMinute);
        Assert.Equal("e9", started.Entry!.EventId);
        Assert.Equal("suspects", started.Entry.Stance);
        Assert.Equal(new KnowledgeRipening(12580, "rc-9"), started.Entry.Ripening);
        Assert.Null(freeEntries[0].Ripening); // caller entries untouched

        var startedA = Ripening.CanStart(new[] { entries[1], Entry("e20", "a", "zz", stance: "suspects") }, defs, "a", "zz", null, 7, 100, "r");
        Assert.Equal(10180, startedA.UntilMinute);
        Assert.Equal("already_ripening", Ripening.CanStart(new[]
        {
            Entry("e20", "a", "zz", stance: "suspects", ripening: new KnowledgeRipening(10, "r0")),
        }, defs, "a", "zz", null, 7, 100, "r").Code);
        Assert.Equal("not_a_suspicion", Ripening.CanStart(new[] { Entry("x", "pc", "f9", stance: "knows", via: "seen") }, defs, "pc", "f9", null, 7, 100, "r").Code);
    }

    [Fact]
    public void Settle_ripening_resolves_true_false_unknown_and_s2_deep_grudge()
    {
        var entries = new[]
        {
            Entry("s1", "pc", "f1", stance: "suspects", via: "heard", ripening: new KnowledgeRipening(1440, "rc-1")),
            Entry("s2", "pc", "f3", stance: "believes", via: "heard", ripening: new KnowledgeRipening(1000, "rc-2")),
            Entry("s3", "npc:a", "undef", factSource: null, stance: "suspects", ripening: new KnowledgeRipening(100, "rc-3")),
            Entry("s4", "npc:b", "f3", stance: "denies", via: "seen", ripening: new KnowledgeRipening(100, "rc-4")),
            Entry("s5", "npc:c", "f1", stance: "believes", ripening: new KnowledgeRipening(9999, "rc-5")),
            Entry("s6", "npc:d", "f1", stance: "knows", via: "seen"),
        };
        var settled = Ripening.Settle(entries, Defs(), nowMinute: 2000, day: 5, s2Deep: true,
            contradicts: new HashSet<string> { "story:f1" });

        Assert.Equal(new[] { "s1:ripening", "s2:ripening", "s4:ripening" }, settled.Settled.Select(s => s.EventId).ToArray());
        Assert.Equal(new[] { ("pc", "f1", "false", "denies"), ("pc", "f3", "true", "knows"), ("npc:b", "f3", "false", "denies") },
            settled.Settled.Select(s => (s.HolderId, s.FactId, s.Outcome, s.Stance)).ToArray());
        Assert.Equal(0, settled.RewardPoints);
        Assert.Equal(("pc", "f1", 35.0), (settled.Grudge!.HolderId, settled.Grudge.FactId, settled.Grudge.DueDay));

        var s1 = settled.Entries[0];
        Assert.Equal(("denies", "heard", "prose"), (s1.Stance, s1.Via, s1.DerivedBy));
        Assert.Null(s1.Ripening);
        Assert.Null(s1.SourceRef.EventId);

        var s2 = settled.Entries[1];
        Assert.Equal(("knows", "inferred", "prose"), (s2.Stance, s2.Via, s2.DerivedBy));
        Assert.Null(s2.Ripening);
        Assert.Equal("rc-2", s2.SourceRef.EventId);
        Assert.Equal(("c1", "m1", 0L), (s2.SourceRef.ChatId, s2.SourceRef.MessageId, s2.SourceRef.SwipeIndex));

        var s3 = settled.Entries[2];
        Assert.Equal(("suspects", "heard"), (s3.Stance, s3.Via));
        Assert.Null(s3.Ripening);
        Assert.Null(s3.DerivedBy);

        var s4 = settled.Entries[3];
        Assert.Equal(("denies", "prose"), (s4.Stance, s4.DerivedBy));
        Assert.Null(s4.Ripening);

        Assert.NotNull(settled.Entries[4].Ripening); // not due yet
        Assert.Equal(new KnowledgeRipening(9999, "rc-5"), settled.Entries[4].Ripening);
        Assert.Null(settled.Entries[5].Ripening);

        // Original entries are untouched.
        Assert.Equal(new KnowledgeRipening(1440, "rc-1"), entries[0].Ripening);
        Assert.Equal(new KnowledgeRipening(100, "rc-3"), entries[2].Ripening);

        var noDeep = Ripening.Settle(new[] { entries[0] }, Defs(), nowMinute: 5000, day: 2, s2Deep: false);
        Assert.Equal("knows", noDeep.Entries[0].Stance);
        Assert.Equal("rc-1", noDeep.Entries[0].SourceRef.EventId);
        Assert.Null(noDeep.Grudge);
        Assert.Empty(noDeep.Settled.Where(s => s.Outcome == "false"));
    }

    [Fact]
    public void Obligation_kind_parser_label_and_entry_key_match_golden()
    {
        Assert.Equal(new[] { "promise", "debt", null, null, "grudge" },
            new[] { "promise", "Debt ", "bogus", null, "grudge" }.Select(Ripening.ParseObligationKind).ToArray());
        Assert.Equal("ngờ · ngày 4/7", Ripening.Label(new KnowledgeEntry { Stance = "suspects", Ripening = new KnowledgeRipening(5000, "r") }, 2000));
        Assert.Equal("tin · ngày 4/7", Ripening.Label(new KnowledgeEntry { Stance = "believes", Ripening = new KnowledgeRipening(5000, "r") }, 2000, 7));
        Assert.Equal("ngờ · ngày 10/10", Ripening.Label(new KnowledgeEntry { Stance = "suspects", Ripening = new KnowledgeRipening(500, "r") }, 2000, 10));
        Assert.Null(Ripening.Label(new KnowledgeEntry { Stance = "knows" }, 2000));
        Assert.Equal("pc:story:f1", Ripening.EntryKeyForRipening(new KnowledgeEntry { HolderId = "pc", FactSource = "story", FactId = "f1" }));
        Assert.Equal("npc:a::x", Ripening.EntryKeyForRipening(new KnowledgeEntry { HolderId = "npc:a", FactId = "x" }));
    }

    [Fact]
    public void Read_clue_rules_filters_shapes_trims_and_skips_empty_rules()
    {
        var meta = JsonNode.Parse("""
        {"gameStory":{"clueRules":[
          {"id":" r1 ","requires":[{"holderId":" npc:a ","factId":" f1 ","factSource":"story","via":["seen","bogus",5],"stance":"knows"}],"yields":[{"factId":" f2 ","factSource":"prose","stance":"believes","holderId":" pc "},{"factId":"f3","stance":"denies"},{"factId":""},{"factId":"f4","factSource":"nope"}]},
          {"id":"","requires":[{"holderId":"a","factId":"b"}],"yields":[{"factId":"c"}]},
          {"id":"noReq","requires":[{"holderId":"a"}],"yields":[{"factId":"c"}]},
          {"id":"noYield","requires":[{"holderId":"a","factId":"b"}],"yields":[]},
          {"id":"r2","requires":[{"holderId":"a","factId":"b","stance":"bogus","via":[]}],"yields":[{"factId":"c"}]},
          null,"bad"
        ]}}
        """)!.AsObject();
        var rules = ClueRules.ReadClueRules(meta);
        Assert.Equal(new[] { "r1", "r2" }, rules.Select(r => r.Id).ToArray());
        var r1 = rules[0];
        var req = Assert.Single(r1.Requires);
        Assert.Equal(("npc:a", "f1", "story", "knows"), (req.HolderId, req.FactId, req.FactSource, req.Stance));
        Assert.Equal(new[] { "seen" }, req.Via!.ToArray());
        Assert.Equal(3, r1.Yields.Count);
        Assert.Equal(("f2", "prose", "believes", "pc"), (r1.Yields[0].FactId, r1.Yields[0].FactSource, r1.Yields[0].Stance, r1.Yields[0].HolderId));
        Assert.Equal(("f3", (string?)null, (string?)null), (r1.Yields[1].FactId, r1.Yields[1].FactSource, r1.Yields[1].Stance));
        Assert.Equal(("f4", (string?)null), (r1.Yields[2].FactId, r1.Yields[2].FactSource));
        var r2 = rules[1];
        Assert.Null(r2.Requires[0].Via);
        Assert.Null(r2.Requires[0].Stance);
        Assert.Empty(ClueRules.ReadClueRules(null));
        Assert.Empty(ClueRules.ReadClueRules(new JsonObject()));
        Assert.Empty(ClueRules.ReadClueRules(JsonNode.Parse("{\"gameStory\":{\"clueRules\":\"x\"}}")!.AsObject()));
    }

    [Fact]
    public void Remap_knowledge_entries_updates_anchor_source_ref_event_prefix_and_drops_missing()
    {
        var entries = new[]
        {
            Entry("m1:0:gained", "pc", "f1", anchor: new KnowledgeAnchor("m1", 0)),
            Entry("m1:2:gained", "pc", "f2", anchor: new KnowledgeAnchor("m1", 2)),
            Entry("gone", "pc", "f3", sourceRef: Ref("gone")),
            Entry("m1:0:other", "pc", "f4", sourceRef: Ref("m1", 0)),
            Entry("empty", "pc", "f5", sourceRef: Ref("", 0, "studio", 0)),
            new KnowledgeEntry { EventId = "noAnchor", FactId = "f6", HolderId = "pc", Stance = "knows", Via = "seen" },
            Entry("m2:0:gained", "pc", "f7", anchor: new KnowledgeAnchor("m2", 0)),
        };
        var remapped = ClueRules.RemapKnowledgeEntries(entries,
            new Dictionary<string, string> { ["m1"] = "n1", ["m2"] = "" },
            new Dictionary<string, long> { ["m1:0"] = 3 });
        Assert.Equal(new[] { "n1:3:gained", "n1:2:gained", "n1:3:other", "empty", "noAnchor" },
            remapped.Select(e => e.EventId).ToArray());

        var first = remapped[0];
        Assert.Equal(("n1", 3L), (first.Anchor!.MessageId, first.Anchor.SwipeIndex));
        Assert.Equal(("n1", 3L), (first.SourceRef.MessageId, first.SourceRef.SwipeIndex));
        var second = remapped[1];
        Assert.Equal(("n1", 2L), (second.Anchor!.MessageId, second.Anchor.SwipeIndex));
        Assert.Equal(("n1", 2L), (second.SourceRef.MessageId, second.SourceRef.SwipeIndex));
        var fourth = remapped[2];
        Assert.Equal(("n1", 3L), (fourth.Anchor!.MessageId, fourth.Anchor.SwipeIndex));
        Assert.Equal(("n1", 3L), (fourth.SourceRef.MessageId, fourth.SourceRef.SwipeIndex));
        Assert.Equal("empty", remapped[3].EventId);
        Assert.Null(remapped[3].Anchor);
        Assert.Equal("noAnchor", remapped[4].EventId);
        Assert.Null(remapped[4].Anchor);

        var emptyMap = ClueRules.RemapKnowledgeEntries(entries.Take(2).ToArray(),
            new Dictionary<string, string>(),
            new Dictionary<string, long> { ["m1:0"] = 5 });
        Assert.Equal(new[] { "m1:5:gained", "m1:2:gained" }, emptyMap.Select(e => e.EventId).ToArray());
        Assert.Equal(5L, emptyMap[0].SourceRef.SwipeIndex);
        Assert.Equal("m1", emptyMap[0].SourceRef.MessageId);
    }
}
