using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-3b-1 parity with snapshot <c>shared/features/ext/sim.ts</c> pure helpers
/// (applied tick marker, seeds, state normalization/digest, receipts, storage split/remap,
/// deterministic rolls, ENGINE_APPLIED block). Golden vectors executed from snapshot TS
/// under Node 25 (U3). advanceSim lands in T8.3-3b-2.
/// </summary>
public class SimCoreTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Constants_applied_tick_marker_and_seeds_match_golden()
    {
        Assert.Equal("experience:marinara-engine.sim", SimCore.SimGameType);
        Assert.Equal(64, SimCore.MaxBoundarySteps);
        Assert.Equal(8192, SimCore.MaxSim2TickBudget);
        Assert.Equal(525600, SimCore.MaxCatchupMinutes);
        Assert.Equal(32, SimCore.MaxRecentRequests);
        Assert.Equal(new[] { "turn", "action", "travel", "rest", "god", "legacy", "absence", "montage" }, SimCore.AdvanceCauses.ToArray());
        Assert.Equal("gameAppliedTickEvents", SimCore.AppliedTickEventsKey);
        Assert.Equal(256, SimCore.AppliedTickEventsMax);

        Assert.Equal(new[] { "a", "b" },
            SimCore.ReadAppliedTickEventIds(Obj("{\"eventIds\":[\" a \",\"b\",\"a\",\"\",5,\" b\"]}")).ToArray());
        Assert.Empty(SimCore.ReadAppliedTickEventIds(null));
        Assert.Empty(SimCore.ReadAppliedTickEventIds(Obj("{\"eventIds\":\"x\"}")));
        Assert.Empty(SimCore.ReadAppliedTickEventIds(JsonNode.Parse("[\"a\"]")));
        Assert.Empty(SimCore.ReadAppliedTickEventIds(new JsonObject()));

        var appended = SimCore.AppendAppliedTickEvents(Obj("{\"eventIds\":[\"a\",\"b\"]}"), new[] { " b ", "c", "", null, "d", "c" })!;
        Assert.Equal(1, appended.Version);
        Assert.Equal(new[] { "a", "b", "c", "d" }, appended.EventIds.ToArray());
        Assert.Null(SimCore.AppendAppliedTickEvents(Obj("{\"eventIds\":[\"a\"]}"), new[] { "a", " " }));
        Assert.Null(SimCore.AppendAppliedTickEvents(null, Array.Empty<string?>()));

        var old = new JsonArray();
        for (var i = 0; i < 255; i++) old.Add("e" + i);
        var bounded = SimCore.AppendAppliedTickEvents(new JsonObject { ["eventIds"] = old }, new[] { "new1", "new2" })!;
        Assert.Equal(256, bounded.EventIds.Count);
        Assert.Equal("e1", bounded.EventIds[0]);
        Assert.Equal("e254", bounded.EventIds[253]);
        Assert.Equal(new[] { "new1", "new2" }, bounded.EventIds.Skip(254).ToArray());

        var seeds = new[]
        {
            (new JsonObject { ["worldSeed"] = -5.9, ["gameId"] = "g" }, 5.0, "world"),
            (Obj("{\"worldSeed\":\"5\",\"gameId\":\"g\",\"campaignId\":\"c\"}"), 1584802176.0, "campaign"),
            (Obj("{\"gameId\":\"g1\",\"campaignId\":\"c1\"}"), 1760527330.0, "campaign"),
            (Obj("{\"gameId\":\"g1\"}"), 2947848195.0, "campaign"),
            (Obj("{\"gameId\":0,\"campaignId\":\"c\"}"), 663485755.0, "campaign"),
            (Obj("{\"chatId\":\"chat-x\"}"), 2456342962.0, "chat"),
            (new JsonObject(), 1693486945.0, "chat"),
            (Obj("{\"worldSeed\":4294967300}"), 4.0, "world"),
            (Obj("{\"gameId\":true,\"campaignId\":12}"), 3872699555.0, "campaign"),
        };
        foreach (var (input, seed, source) in seeds)
        {
            var result = SimCore.SimSeedFor(input);
            Assert.Equal((seed, source), (result.Seed, result.SeedSource));
        }

        var created = SimCore.CreateGameSimState(-3.7, "world", 5.6);
        Assert.Equal((1, 3.0, "world", 0.0, 0.0, 6.0),
            (created.Version, created.Seed, created.SeedSource, created.Serial, created.Revision, created.AppliedMinute));
        var created2 = SimCore.CreateGameSimState(2.2, "chat");
        Assert.Equal((2.0, 0.0), (created2.Seed, created2.AppliedMinute));
        var created3 = SimCore.CreateGameSimState(4294967300, "game", -3);
        Assert.Equal((4.0, 0.0), (created3.Seed, created3.AppliedMinute));
    }

    [Fact]
    public void Normalize_state_digest_and_clock_visibility_match_golden()
    {
        var fallback = (Seed: 9.9, Source: "chat", Minute: 10.4);
        var n0 = SimCore.NormalizeGameSimState(null, fallback.Seed, fallback.Source, fallback.Minute);
        Assert.Equal((9.0, "chat", 0.0, 0.0, 10.0), (n0.Seed, n0.SeedSource, n0.Serial, n0.Revision, n0.AppliedMinute));
        Assert.Equal(9.0, SimCore.NormalizeGameSimState("x", fallback.Seed, fallback.Source, fallback.Minute).Seed);

        var n1 = SimCore.NormalizeGameSimState(Obj("""
        {"seed":3.8,"seedSource":"game","serial":4.9,"revision":-2,"appliedMinute":999,"head":" h ","branchLife":0,"swipeRevision":1.5,"seedVersion":2.7,"rulesVersion":"r1","packDigest":"p1","recentRequests":[{"requestId":"r"}],"recentReceipts":[{"receiptId":"rc"}],"lastReceipt":{"receiptId":"l"}}
        """), 1, "world", 0);
        Assert.Equal((3.0, "game", 4.0, 0.0, 0.0, " h "),
            (n1.Seed, n1.SeedSource, n1.Serial, n1.Revision, n1.AppliedMinute, n1.Head!));
        Assert.Equal((0.0, (double?)null, 2.0, "r1", "p1"), (n1.BranchLife!.Value, n1.SwipeRevision, n1.SeedVersion!.Value, n1.RulesVersion, n1.PackDigest));
        Assert.Single(n1.RecentRequests!);
        Assert.Single(n1.RecentReceipts!);
        Assert.Equal("l", n1.LastReceipt!["receiptId"]!.GetValue<string>());

        var n2 = SimCore.NormalizeGameSimState(Obj("""
        {"seed":"x","serial":-1,"revision":3.9,"head":"","swipeRevision":2,"rulesVersion":"","lastReceipt":0,"recentRequests":"bad"}
        """), -4.5, "world", double.NaN);
        Assert.Equal((4.0, "world", 0.0, 3.0, 0.0), (n2.Seed, n2.SeedSource, n2.Serial, n2.Revision, n2.AppliedMinute));
        Assert.Equal(2.0, n2.SwipeRevision!.Value);
        Assert.Equal("", n2.RulesVersion);
        Assert.Null(n2.LastReceipt);
        Assert.Null(n2.RecentRequests);

        var baseSim = "{\"version\":1,\"seed\":42,\"seedSource\":\"world\",\"serial\":3,\"revision\":7,\"appliedMinute\":2500,\"seedVersion\":2,\"rulesVersion\":\"v2\",\"packDigest\":\"pd\",\"head\":\"h\"}";
        var d1 = SimCore.SimStateDigest(Obj("{\"sim\":" + baseSim + "}"));
        var d2 = SimCore.SimStateDigest(Obj("{\"sim\":{\"version\":1,\"seed\":42,\"seedSource\":\"world\",\"serial\":8,\"revision\":99,\"appliedMinute\":2500,\"seedVersion\":2,\"rulesVersion\":\"v2\",\"packDigest\":\"pd\",\"head\":\"h\",\"recentRequests\":[{\"requestId\":\"x\"}]},\"time\":{\"day\":1,\"hour\":1,\"minute\":1}}"));
        var d3 = SimCore.SimStateDigest(Obj("""
        {"sim":{"version":1,"seed":7,"seedSource":"chat","serial":0,"revision":0,"appliedMinute":0},"placeId":"gate","weather":{"temperature":4,"type":"rain"},"climate":{"z":1,"a":{"y":2,"x":3}},"survival":{"needs":[{"id":"h","value":50}],"paused":false},"inventory":[{"name":"x","tags":{"b":1,"a":2}}],"economy":null,"contracts":{"b":[2,1],"a":true},"world":{"places":[]},"story":{"title":"Hi"}}
        """));
        Assert.Equal("sim2:cc8cfdab", d1);
        Assert.Equal("sim2:cc8cfdab", d2);
        Assert.Equal("sim2:ed1faf58", d3);

        var ev = new List<EngineEvent>
        {
            new() { EventId = "e-1", Kind = "agenda.expired", Owner = "S3", AtMinute = 5, Data = Obj("{\"visibility\":\"public\"}") },
            new() { EventId = "e-1", Kind = "agenda.expired", Owner = "S3", AtMinute = 5, Data = Obj("{\"visibility\":\"gm\"}") },
            new() { EventId = "e-1", Kind = "agenda.expired", Owner = "S3", AtMinute = 5 },
            new() { EventId = "e-1", Kind = "thread.expired", Owner = "S3", AtMinute = 5, Data = Obj("{\"visibility\":\"revealed\"}") },
            new() { EventId = "e-1", Kind = "thread.expired", Owner = "S3", AtMinute = 5, Data = Obj("{\"visibility\":\"gm\"}") },
            new() { EventId = "e-1", Kind = "turn", Owner = "S3", AtMinute = 5 },
            new() { EventId = "e-1", Kind = "weather", Owner = "S3", AtMinute = 5, Data = Obj("{\"visibility\":\"x\"}") },
        };
        var visible = SimCore.PlayerClockEvents(ev);
        Assert.Equal(new[] { "agenda.expired:public", "thread.expired:revealed", "turn:", "weather:x" },
            visible.Select(e => e.Kind + ":" + (e.Data?["visibility"]?.GetValue<string>() ?? "")).ToArray());
    }

    [Fact]
    public void Receipt_digest_and_storage_split_match_golden()
    {
        var receipt = new SimReceipt
        {
            ReceiptId = "rc-1", Owner = "F1", RequestId = "req-1", IntentHash = "intent-1", ActionKey = "move",
            Serial = 3, StateRevision = 7, Accepted = true, Cause = "turn", FromMinute = 2500, ToMinute = 2560, AppliedMinute = 2560,
            Events = new List<EngineEvent>
            {
                new()
                {
                    EventId = "ev:3:F1:turn:0", Kind = "turn", Owner = "F1", SourceRef = new EngineSourceRef { Owner = "F1", Revision = 7 },
                    AtMinute = 2500, Data = Obj("{\"summary\":\"done\"}"),
                },
            },
            Rolls = new List<JsonObject> { Obj("{\"rollId\":\"r1\",\"die\":100,\"value\":5}") },
        };
        Assert.Equal("F1:3:intent-1:218033c1", SimCore.ReceiptDigest(receipt));
        var committed = new SimReceipt
        {
            ReceiptId = receipt.ReceiptId, Owner = receipt.Owner, RequestId = receipt.RequestId, IntentHash = receipt.IntentHash,
            ActionKey = receipt.ActionKey, Serial = receipt.Serial, StateRevision = receipt.StateRevision, Accepted = receipt.Accepted,
            Cause = receipt.Cause, FromMinute = receipt.FromMinute, ToMinute = receipt.ToMinute, AppliedMinute = receipt.AppliedMinute,
            Events = receipt.Events, Rolls = receipt.Rolls, StateDigest = "sim2:abc", SeedVersion = 2, RulesVersion = "v2", PackDigest = "pd",
            Children = JsonNode.Parse("[{\"receiptId\":\"child-1\",\"key\":\"leg1\",\"minutes\":10,\"parentReceiptId\":\"rc-1\"}]")!.AsArray(),
        };
        Assert.Equal("F1:3:intent-1:6de1af92", SimCore.ReceiptDigest(committed));
        Assert.Equal("F1:3:intent-1:218033c1", SimCore.ReceiptDigest(new SimReceipt
        {
            ReceiptId = receipt.ReceiptId, Owner = receipt.Owner, RequestId = receipt.RequestId, IntentHash = receipt.IntentHash,
            ActionKey = receipt.ActionKey, Serial = receipt.Serial, StateRevision = receipt.StateRevision, Accepted = receipt.Accepted,
            Cause = receipt.Cause, FromMinute = receipt.FromMinute, ToMinute = receipt.ToMinute, AppliedMinute = receipt.AppliedMinute,
            Events = receipt.Events, Rolls = receipt.Rolls, StateDigest = "",
        }));

        var requests = new List<JsonObject>();
        for (var i = 0; i < 40; i++) requests.Add(new JsonObject { ["requestId"] = "r" + i });
        var receipts = new List<JsonObject>();
        for (var i = 0; i < 40; i++) receipts.Add(new JsonObject { ["receiptId"] = "c" + i });
        var sim = new GameSimState
        {
            Seed = 42, SeedSource = "world", Serial = 3, Revision = 7, AppliedMinute = 2500, Head = "h", BranchLife = 0,
            SwipeRevision = 0, SeedVersion = 0, RulesVersion = "", PackDigest = "", RecentRequests = requests,
            RecentReceipts = receipts, LastReceipt = new JsonObject { ["receiptId"] = "last" },
        };
        var split = SimCore.SplitSimForStorage(sim);
        Assert.Equal(32, split.Metadata.RecentRequests!.Count);
        Assert.Equal("r8", split.Metadata.RecentRequests[0]["requestId"]!.GetValue<string>());
        Assert.Equal("r39", split.Metadata.RecentRequests[^1]["requestId"]!.GetValue<string>());
        Assert.Equal(32, split.Receipts.Count);
        Assert.Equal("c8", split.Receipts[0]["receiptId"]!.GetValue<string>());
        Assert.Equal("c39", split.Receipts[^1]["receiptId"]!.GetValue<string>());
        Assert.Equal(("h", 0.0, 0.0, 0.0, "", ""),
            (split.Metadata.Head, split.Metadata.BranchLife!.Value, split.Metadata.SwipeRevision!.Value, split.Metadata.SeedVersion!.Value, split.Metadata.RulesVersion, split.Metadata.PackDigest));
        Assert.Null(split.Metadata.RecentReceipts);
        Assert.Null(split.Metadata.LastReceipt);

        var minimal = SimCore.SplitSimForStorage(new GameSimState { Seed = 1, SeedSource = "chat" });
        Assert.Empty(minimal.Metadata.RecentRequests!);
        Assert.Empty(minimal.Receipts);
        Assert.Null(minimal.Metadata.Head);
        Assert.Null(minimal.Metadata.BranchLife);
        Assert.Null(minimal.Metadata.SwipeRevision);
        Assert.Null(minimal.Metadata.SeedVersion);
        Assert.Null(minimal.Metadata.RulesVersion);
        Assert.Null(minimal.Metadata.PackDigest);
    }

    static string RawState()
    {
        var receipt = new JsonObject
        {
            ["receiptId"] = "rc-1", ["owner"] = "F1", ["requestId"] = "req", ["intentHash"] = "ih", ["actionKey"] = "k",
            ["serial"] = 2, ["stateRevision"] = 4, ["accepted"] = true, ["cause"] = "turn",
            ["fromMinute"] = 10, ["toMinute"] = 20, ["appliedMinute"] = 20,
            ["events"] = new JsonArray(
                Event("e1", "k1", 5, 1, "m1", 0, "m1:0"),
                Event("e2", "k2", 6, 1, "m1", 2, "m1:2"),
                Event("e3", "k3", 7, 1, "gone", 0, "gone:0"),
                new JsonObject { ["eventId"] = "e4", ["kind"] = "k4", ["owner"] = "S1", ["sourceRef"] = new JsonObject { ["owner"] = "S1", ["revision"] = 1 }, ["atMinute"] = 8 },
                new JsonObject { ["eventId"] = "e5", ["kind"] = "k5", ["owner"] = "S1", ["sourceRef"] = new JsonObject { ["owner"] = "S1", ["anchor"] = "bad" }, ["atMinute"] = 9 },
                new JsonObject { ["eventId"] = "e6", ["kind"] = "k6", ["owner"] = "S1", ["sourceRef"] = new JsonObject { ["owner"] = "S1", ["anchor"] = new JsonObject { ["swipeIndex"] = "x" } }, ["atMinute"] = 10 }),
            ["rolls"] = new JsonArray(),
            ["digest"] = "old",
        };
        var rc2 = new JsonObject
        {
            ["receiptId"] = "rc-2",
            ["events"] = new JsonArray(new JsonObject
            {
                ["eventId"] = "z",
                ["sourceRef"] = new JsonObject { ["owner"] = "o", ["anchor"] = new JsonObject { ["messageId"] = "p9", ["swipeIndex"] = 1 } },
            }),
            ["digest"] = "d2",
        };
        var recent = JsonNode.Parse("[" + receipt.ToJsonString() + "," + receipt.ToJsonString() + "," + rc2.ToJsonString() + ",\"junk\"]")!.AsArray();
        var state = new JsonObject
        {
            ["gameSim"] = new JsonObject { ["serial"] = 2 },
            ["receipt"] = JsonNode.Parse(receipt.ToJsonString()),
            ["recentReceipts"] = recent,
            ["keep"] = 1,
        };
        return JsJson.Stringify(state);
    }

    static JsonObject Event(string id, string kind, double atMinute, double revision, string message, double swipe, string turnKey) => new()
    {
        ["eventId"] = id,
        ["kind"] = kind,
        ["owner"] = "S1",
        ["sourceRef"] = new JsonObject
        {
            ["owner"] = "S1", ["revision"] = revision, ["turnKey"] = turnKey,
            ["anchor"] = new JsonObject { ["messageId"] = message, ["swipeIndex"] = swipe },
        },
        ["atMinute"] = atMinute,
    };

    static JsonObject RemapObj(string? text) => JsonNode.Parse(text!)!.AsObject();

    [Fact]
    public void Remap_stored_state_handles_message_swipe_removal_drop_and_digest()
    {
        var raw = RawState();
        var maps = new Dictionary<string, string> { ["m1"] = "n1" };
        var swipes = new Dictionary<string, long> { ["m1:0"] = 3, ["m1:2"] = 4 };
        var remapped = SimCore.RemapSimStoredState(raw, maps, swipes)!;
        var obj = RemapObj(remapped);
        var receipt = obj["receipt"]!.AsObject();
        Assert.Equal(new[] { "e1", "e2", "e4", "e5", "e6" },
            receipt["events"]!.AsArray().Select(e => e!["eventId"]!.GetValue<string>()).ToArray());
        var e1 = receipt["events"]![0]!["sourceRef"]!;
        Assert.Equal("n1", e1["anchor"]!["messageId"]!.GetValue<string>());
        Assert.Equal(3, e1["anchor"]!["swipeIndex"]!.GetValue<double>());
        Assert.Equal("n1:3", e1["turnKey"]!.GetValue<string>());
        var e2 = receipt["events"]![1]!["sourceRef"]!;
        Assert.Equal("n1:4", e2["turnKey"]!.GetValue<string>());
        var e6 = receipt["events"]![4]!["sourceRef"]!;
        Assert.Equal("", e6["anchor"]!["messageId"]!.GetValue<string>());
        Assert.Equal(0, e6["anchor"]!["swipeIndex"]!.GetValue<double>());
        Assert.Equal("F1:2:ih:1d03e4ed", receipt["digest"]!.GetValue<string>());
        var recent = obj["recentReceipts"]!.AsArray();
        Assert.Equal(3, recent.Count);
        Assert.Equal("rc-1", recent[0]!["receiptId"]!.GetValue<string>());
        Assert.Equal("rc-2", recent[1]!["receiptId"]!.GetValue<string>());
        Assert.Empty(recent[1]!["events"]!.AsArray());
        Assert.StartsWith("undefined:undefined:undefined:", recent[1]!["digest"]!.GetValue<string>());
        Assert.Equal("junk", recent[2]!.GetValue<string>());
        Assert.Equal(1, obj["keep"]!.GetValue<int>());

        // swipeIndexMap alone (no messageIdMap) leaves anchors untouched but recomputes the digest.
        var swipeOnly = RemapObj(SimCore.RemapSimStoredState(raw, null, new Dictionary<string, long> { ["m1:0"] = 7 })!);
        Assert.Equal("F1:2:ih:a226b5f5", swipeOnly["receipt"]!["digest"]!.GetValue<string>());
        Assert.Equal("m1:0", swipeOnly["receipt"]!["events"]![0]!["sourceRef"]!["turnKey"]!.GetValue<string>());

        // Provided message map + empty swipe map drops anchored events whose swipe is unmapped.
        var strict = RemapObj(SimCore.RemapSimStoredState(raw, maps, new Dictionary<string, long>())!);
        Assert.Equal(new[] { "e4", "e5", "e6" },
            strict["receipt"]!["events"]!.AsArray().Select(e => e!["eventId"]!.GetValue<string>()).ToArray());
        Assert.Equal("F1:2:ih:4a5a68c2", strict["receipt"]!["digest"]!.GetValue<string>());

        var removed = RemapObj(SimCore.RemapSimStoredState(raw, null, null, new RemovedSwipe("m1", 0))!);
        Assert.Equal(new[] { "e2", "e3", "e4", "e5", "e6" },
            removed["receipt"]!["events"]!.AsArray().Select(e => e!["eventId"]!.GetValue<string>()).ToArray());
        Assert.Equal(1, removed["receipt"]!["events"]![0]!["sourceRef"]!["anchor"]!["swipeIndex"]!.GetValue<double>());
        Assert.Equal("m1:1", removed["receipt"]!["events"]![0]!["sourceRef"]!["turnKey"]!.GetValue<string>());
        Assert.Equal("F1:2:ih:a60aa159", removed["receipt"]!["digest"]!.GetValue<string>());

        var emptyMaps = RemapObj(SimCore.RemapSimStoredState(raw, null, null)!);
        Assert.Equal("F1:2:ih:a226b5f5", emptyMaps["receipt"]!["digest"]!.GetValue<string>());
        Assert.Null(SimCore.RemapSimStoredState("not json", new Dictionary<string, string>()));
        Assert.Null(SimCore.RemapSimStoredState("[]"));
        var nullReceipt = RemapObj(SimCore.RemapSimStoredState("{\"receipt\":null,\"recentReceipts\":[]}")!);
        Assert.True(nullReceipt.ContainsKey("receipt") && nullReceipt["receipt"] is null);
        Assert.Empty(nullReceipt["recentReceipts"]!.AsArray());
    }

    [Fact]
    public void Deterministic_rolls_and_engine_applied_block_match_golden()
    {
        var r1 = SimCore.SimRoll(new SimRollInput { Seed = 42, Serial = 3, Owner = "F1", Channel = "ch", Purpose = "check", Sides = 6 });
        Assert.Equal(("roll:3:F1:check:0", "ch", 3.0, 0.0, 6.0, 2.0, 1709983549.0),
            (r1["rollId"]!.GetValue<string>(), r1["channel"]!.GetValue<string>(), r1["serial"]!.GetValue<double>(), r1["index"]!.GetValue<double>(), r1["die"]!.GetValue<double>(), r1["value"]!.GetValue<double>(), r1["raw"]!.GetValue<double>()));
        Assert.False(r1.ContainsKey("seedVersion"));
        Assert.False(r1.ContainsKey("address"));

        var r2 = SimCore.SimRoll(new SimRollInput
        {
            Seed = 42, Serial = 3, Owner = "F1",
            ChannelFn = ctx => $"c-{JsJson.NumberToString(ctx.Seed)}-{JsJson.NumberToString(ctx.Index)}",
            Purpose = "check", Index = 2, Sides = 100,
        });
        Assert.Equal(("roll:3:F1:check:2", "c-42-2", 2.0, 100.0, 52.0, 3847763851.0),
            (r2["rollId"]!.GetValue<string>(), r2["channel"]!.GetValue<string>(), r2["index"]!.GetValue<double>(), r2["die"]!.GetValue<double>(), r2["value"]!.GetValue<double>(), r2["raw"]!.GetValue<double>()));

        var r3 = SimCore.SimRoll(new SimRollInput
        {
            Seed = 42, Serial = 3, Owner = "W2", Channel = "ch", Purpose = "decay",
            Address = new SimRollAddress("need", "hunger", new[] { JsonValue.Create("pc"), JsonValue.Create(12) }),
            Index = 1, Sides = 20, SeedVersion = 3,
        });
        Assert.Equal(("roll:need:hunger:pc:12:1", 8.0, 900015027.0, 3.0),
            (r3["rollId"]!.GetValue<string>(), r3["value"]!.GetValue<double>(), r3["raw"]!.GetValue<double>(), r3["seedVersion"]!.GetValue<double>()));
        Assert.Equal("need", r3["address"]!["domain"]!.GetValue<string>());
        Assert.Equal("hunger", r3["address"]!["part"]!.GetValue<string>());
        Assert.Equal(new[] { "pc", "12" }, r3["address"]!["keys"]!.AsArray().Select(k => k!.ToJsonString().Trim('"')).ToArray());

        var r4 = SimCore.SimRoll(new SimRollInput
        {
            Seed = 0, Serial = 0, Owner = "o", Channel = "c", Purpose = "p",
            Address = new SimRollAddress("d", "p", Array.Empty<JsonNode?>()), Sides = 1,
        });
        Assert.Equal(("roll:d:p::0", 1.0, 2420840509.0),
            (r4["rollId"]!.GetValue<string>(), r4["value"]!.GetValue<double>(), r4["raw"]!.GetValue<double>()));

        Assert.Equal("", SimCore.FormatEngineApplied(null));
        var simple = new JsonObject
        {
            ["serial"] = 7, ["appliedMinute"] = 2500,
            ["events"] = new JsonArray(
                new JsonObject { ["kind"] = "a", ["data"] = new JsonObject { ["summary"] = "did" } },
                new JsonObject { ["kind"] = "sim.catchup_capped", ["data"] = new JsonObject { ["summary"] = "cap" } },
                new JsonObject { ["kind"] = "b" }),
        };
        Assert.Equal("ENGINE APPLIED serial=7 minute=2500\n- a did\n- b", SimCore.FormatEngineApplied(simple));

        var many = new JsonArray();
        for (var i = 0; i < 15; i++)
        {
            var ev = new JsonObject { ["kind"] = "e" + i };
            if (i % 3 == 0)
                ev["data"] = new JsonObject { ["summary"] = i == 0 ? 5 : i == 3 ? true : "txt" + i };
            many.Add(ev);
        }
        var full = SimCore.FormatEngineApplied(new JsonObject { ["serial"] = 7, ["appliedMinute"] = 0, ["events"] = many });
        Assert.Equal("ENGINE APPLIED serial=7 minute=0\n- e0 5\n- e1\n- e2\n- e3 true\n- e4\n- e5\n- e6 txt6\n- e7\n- e8\n- e9 txt9\n- e10\n- e11", full);
        var clipped = SimCore.FormatEngineApplied(new JsonObject
        {
            ["serial"] = 7, ["appliedMinute"] = 2500,
            ["events"] = JsonNode.Parse(many.ToJsonString()),
        }, 60);
        Assert.Equal("ENGINE APPLIED serial=7 minute=2500\n- e0 5\n- e1\n- e2\n- e3 t…", clipped);
        Assert.Equal("E", SimCore.FormatEngineApplied(new JsonObject
        {
            ["serial"] = 7, ["appliedMinute"] = 10,
            ["events"] = new JsonArray(new JsonObject { ["kind"] = "long", ["data"] = new JsonObject { ["summary"] = new string('x', 80) } }),
        }, 1));
        Assert.Equal("ENGINE APPLIED serial=7", SimCore.FormatEngineApplied(new JsonObject { ["serial"] = 7, ["events"] = new JsonArray() }, 500));
    }
}
