using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-3b-2 parity with snapshot <c>shared/features/ext/sim.ts advanceSim</c> (tick
/// providers, proposals, replay, SIM2 budgets/legs/digest, receipts, capped events).
/// Golden vectors executed from snapshot TS under Node 25 (U3).
/// </summary>
public class AdvanceSimTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    static JsonObject BaseState(JsonObject? simOver = null)
    {
        var sim = new JsonObject
        {
            ["version"] = 1, ["seed"] = 42, ["seedSource"] = "world", ["serial"] = 2, ["revision"] = 4,
            ["appliedMinute"] = 1000, ["head"] = "h1", ["branchLife"] = 2, ["seedVersion"] = 1,
            ["rulesVersion"] = "rv", ["packDigest"] = "pd", ["recentRequests"] = new JsonArray(), ["recentReceipts"] = new JsonArray(),
        };
        if (simOver is not null)
        {
            foreach (var pair in simOver)
            {
                if (pair.Value is null) sim.Remove(pair.Key);
                else sim[pair.Key] = JsonNode.Parse(pair.Value.ToJsonString());
            }
        }
        return new JsonObject
        {
            ["placeId"] = "gate",
            ["survival"] = Obj("{\"needs\":[{\"id\":\"hunger\",\"value\":50}]}"),
            ["sim"] = sim,
        };
    }

    static AdvanceInput Input(Action<AdvanceInput>? tweak = null)
    {
        var input = new AdvanceInput
        {
            RequestId = " r1 ", IntentHash = " i1 ", ActionKey = "move", ExpectedRevision = 4, Cause = "turn",
            Minutes = 10, ExpectedHead = "h1", ActorId = "pc", TurnKey = "m5:2",
        };
        tweak?.Invoke(input);
        return input;
    }

    static double Num(JsonObject obj, string key) => obj[key]!.GetValue<double>();
    static string? Str(JsonObject obj, string key) => obj[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    class SchedProvider : ITickProvider
    {
        readonly double[] _times;
        readonly bool _strict;
        readonly Func<double, JsonObject, TickResult>? _tick;
        readonly double? _alwaysSame;
        public string Id { get; }
        public double Order { get; }
        public SchedProvider(string id, double order, double[] times, bool strict = false, Func<double, JsonObject, TickResult>? tick = null, double? alwaysSame = null)
        {
            Id = id; Order = order; _times = times; _strict = strict; _tick = tick; _alwaysSame = alwaysSame;
        }
        public double? NextBoundary(JsonObject state, double fromMinute, double toMinute)
        {
            if (_alwaysSame is double same && fromMinute >= same) return same;
            foreach (var t in _times)
                if ((_strict ? t > fromMinute : t >= fromMinute) && t <= toMinute) return t;
            return null;
        }
        public TickResult Tick(JsonObject state, double atMinute, TickContext ctx) =>
            _tick?.Invoke(atMinute, state) ?? new TickResult();
    }

    static SchedProvider SchedA() => new("a", 1, new double[] { 1010, 1020, 1030 }, false,
        (at, _) => new TickResult
        {
            Events = new[]
            {
                new RawEngineEvent { Kind = "a.ev", Owner = "A", AtMinute = at > 1010 ? at + 5 : at, Data = new JsonObject { ["summary"] = "A" + JsNum(at) } },
                new RawEngineEvent { Kind = "a.noAt", Owner = "A", Data = new JsonObject() },
            },
        });

    static SchedProvider SchedB() => new("b", 2, new double[] { 1010, 1030 }, false,
        (at, _) => new TickResult
        {
            State = new JsonObject { ["placeId"] = "pB", ["weather"] = new JsonObject { ["type"] = "rain" } },
            Events = new[] { new RawEngineEvent { Kind = "b.ev", Owner = "B", AtMinute = at, Data = new JsonObject { ["serial"] = 3, ["req"] = "r1" } } },
            Rolls = new[] { new JsonObject { ["rollId"] = "rb", ["value"] = at } },
        });

    static SchedProvider SchedC() => new("c", 3, new double[] { 1025 }, false,
        (_, _) => new TickResult { Events = new[] { new RawEngineEvent { Kind = "c.ev", Owner = "C" } } });

    static SchedProvider StrictA() => new("a", 1, new double[] { 1010, 1020, 1030 }, true,
        (at, _) => new TickResult
        {
            State = new JsonObject { ["placeId"] = "a" + JsNum(at) },
            Events = new[] { new RawEngineEvent { Kind = "a.ev", Owner = "A", AtMinute = at + 99, Data = new JsonObject { ["at"] = at, ["serial"] = 3 } } },
        });

    static SchedProvider StrictB() => new("b", 2, new double[] { 1010, 1020 }, true,
        (at, _) => new TickResult
        {
            State = new JsonObject { ["weather"] = new JsonObject { ["type"] = "rain", ["at"] = at } },
            Events = new[] { new RawEngineEvent { Kind = "b.ev", Owner = "B" } },
            Rolls = new[] { new JsonObject { ["rollId"] = "rb" + JsNum(at) } },
        });

    static SchedProvider StrictC() => new("c", 3, new double[] { 1010 }, true,
        (_, _) => new TickResult { Events = new[] { new RawEngineEvent { Kind = "c.ev", Owner = "C" } } });

    static string JsNum(double value) => JsJson.NumberToString(value);

    [Fact]
    public void Input_validation_stale_revision_head_catchup_and_simple_commit_match_golden()
    {
        foreach (var (tweak, message) in new (Action<AdvanceInput>, string)[]
        {
            (i => i.RequestId = "  ", "requestId/intentHash required"),
            (i => i.IntentHash = "", "requestId/intentHash required"),
            (i => i.Minutes = -1, "minutes must be >= 0"),
            (i => i.Minutes = double.NaN, "minutes must be >= 0"),
            (i => i.Cause = "bogus", "invalid cause"),
        })
        {
            var refused = AdvanceSim.Run(BaseState(), Input(tweak));
            Assert.False(refused.Ok);
            Assert.Equal(("bad_proposal", message), (refused.Code, refused.Message));
            Assert.Null(refused.Receipt);
            Assert.Null(refused.Sim);
        }

        var ok = AdvanceSim.Run(BaseState(), Input());
        Assert.True(ok.Ok);
        Assert.False(ok.Replayed);
        Assert.False(ok.Capped);
        Assert.Empty(ok.Refusals);
        var receipt = ok.Receipt!;
        Assert.Equal(
            ("rc:F1:3", "F1", "r1", "i1", "move", 3.0, 5.0, true, "turn", 1000.0, 1010.0, 1010.0, "F1:3:i1:74039c9b"),
            (Str(receipt, "receiptId"), Str(receipt, "owner"), Str(receipt, "requestId"), Str(receipt, "intentHash"),
                Str(receipt, "actionKey"), Num(receipt, "serial"), Num(receipt, "stateRevision"),
                receipt["accepted"]!.GetValue<bool>(), Str(receipt, "cause"), Num(receipt, "fromMinute"),
                Num(receipt, "toMinute"), Num(receipt, "appliedMinute"), Str(receipt, "digest")));
        Assert.Empty(receipt["events"]!.AsArray());
        Assert.Empty(receipt["rolls"]!.AsArray());
        Assert.False(receipt.ContainsKey("stateDigest"));
        Assert.Equal((3.0, 5.0, 1010.0), (Num(ok.Sim!, "serial"), Num(ok.Sim!, "revision"), Num(ok.Sim!, "appliedMinute")));
        var recent = ok.Sim!["recentRequests"]!.AsArray();
        var onlyReq = Assert.Single(recent);
        Assert.Equal("r1", onlyReq!["requestId"]!.GetValue<string>());
        Assert.Equal("rc:F1:3", onlyReq["receiptId"]!.GetValue<string>());
        Assert.Equal("m5:2", onlyReq["turnKey"]!.GetValue<string>());
        Assert.Equal("pc", onlyReq["actorId"]!.GetValue<string>());
        Assert.Equal(2, onlyReq["branchLife"]!.GetValue<double>());
        Assert.Null(onlyReq!["expectedRevision"]);
        Assert.Equal("gate", ok.State!["placeId"]!.GetValue<string>());
        Assert.Equal(1010, ok.State!["sim"]!["appliedMinute"]!.GetValue<double>());

        // Replay and conflicts.
        var stateAfter = BaseState();
        stateAfter["sim"] = JsonNode.Parse(ok.Sim!.ToJsonString());
        var replay = AdvanceSim.Run(stateAfter, Input());
        Assert.True(replay.Ok);
        Assert.True(replay.Replayed);
        Assert.Equal("F1:3:i1:74039c9b", Str(replay.Receipt!, "digest"));
        Assert.Single(replay.Receipts);
        Assert.Equal("conflict", AdvanceSim.Run(stateAfter, Input(i => i.IntentHash = "i2")).Code);
        Assert.Equal("conflict", AdvanceSim.Run(stateAfter, Input(i => i.ActorId = "bo")).Code);
        var next = AdvanceSim.Run(stateAfter, Input(i => { i.RequestId = "new"; i.ExpectedRevision = 5; i.ExpectedHead = null; }));
        Assert.True(next.Ok);
        Assert.False(next.Replayed);
        Assert.Equal(4.0, Num(next.Sim!, "serial"));
        Assert.Equal(6.0, Num(next.Sim!, "revision"));

        var staleHead = AdvanceSim.Run(BaseState(), Input(i => i.ExpectedHead = "old"));
        Assert.Equal(("stale_head", "quote head is stale", (double?)4), (staleHead.Code, staleHead.Message, staleHead.CurrentRevision));
        foreach (var expectedRevision in new double?[] { 3, null })
        {
            var stale = AdvanceSim.Run(BaseState(), Input(i => i.ExpectedRevision = expectedRevision));
            Assert.Equal(("stale_revision", (string?)null, (double?)4), (stale.Code, stale.Message, stale.CurrentRevision));
        }

        var capped = AdvanceSim.Run(BaseState(), Input(i => i.Minutes = 600000));
        Assert.Equal(("catchup_capped", "minutes 600000 exceeds 525600", (double?)525600), (capped.Code, capped.Message, capped.SuggestedMinutes));
        var customCap = AdvanceSim.Run(BaseState(), Input(i => i.Minutes = 20), null, new AdvanceSimOptions { MaxCatchupMinutes = 10 });
        Assert.Equal(("catchup_capped", "minutes 20 exceeds 10", (double?)10), (customCap.Code, customCap.Message, customCap.SuggestedMinutes));
    }

    [Fact]
    public void Providers_boundaries_ordering_state_patch_rolls_and_legacy_soft_cap_match_golden()
    {
        var result = AdvanceSim.Run(BaseState(), Input(i => { i.Minutes = 30; i.Cause = "turn"; }), new ITickProvider[] { SchedC(), SchedB(), SchedA() });
        Assert.True(result.Ok);
        Assert.False(result.Capped);
        var receipt = result.Receipt!;
        Assert.Equal(("rc:F1:3", 1000.0, 1030.0, 1030.0, "F1:3:i1:68d6a7bd"),
            (Str(receipt, "receiptId"), Num(receipt, "fromMinute"), Num(receipt, "toMinute"), Num(receipt, "appliedMinute"), Str(receipt, "digest")));
        var events = receipt["events"]!.AsArray();
        Assert.Equal(new[] { ("ev:3:A:a.ev:0", "a.ev", "A", 1010.0, "A1010"), ("ev:3:A:a.noAt:1", "a.noAt", "A", 1010.0, (string?)null), ("ev:3:B:b.ev:2", "b.ev", "B", 1010.0, (string?)null), ("ev:3:C:c.ev:3", "c.ev", "C", 1025.0, (string?)null) },
            events.Select(e => (e!["eventId"]!.GetValue<string>(), e["kind"]!.GetValue<string>(), e["owner"]!.GetValue<string>(), e["atMinute"]!.GetValue<double>(), e["data"]?["summary"]?.GetValue<string>())).ToArray());
        Assert.Equal("F1", events[0]!["sourceRef"]!["owner"]!.GetValue<string>());
        Assert.Equal(5, events[0]!["sourceRef"]!["revision"]!.GetValue<double>());
        Assert.Equal("m5:2", events[0]!["sourceRef"]!["turnKey"]!.GetValue<string>());
        Assert.Equal("m5", events[0]!["sourceRef"]!["anchor"]!["messageId"]!.GetValue<string>());
        Assert.Equal(2, events[0]!["sourceRef"]!["anchor"]!["swipeIndex"]!.GetValue<double>());
        Assert.Equal("{\"serial\":3,\"req\":\"r1\"}", events[2]!["data"]!.ToJsonString());
        var onlyRoll = Assert.Single(receipt["rolls"]!.AsArray());
        Assert.Equal("rb", onlyRoll!["rollId"]!.GetValue<string>());
        Assert.Equal(1010, onlyRoll["value"]!.GetValue<double>());
        Assert.Equal("pB", result.State!["placeId"]!.GetValue<string>());
        Assert.Equal("rain", result.State!["weather"]!["type"]!.GetValue<string>());
        Assert.Equal(1030, result.State!["sim"]!["appliedMinute"]!.GetValue<double>());

        var capped = AdvanceSim.Run(BaseState(), Input(i => i.Minutes = 30), new ITickProvider[] { SchedC(), SchedB(), SchedA() },
            new AdvanceSimOptions { MaxBoundarySteps = 2 });
        Assert.True(capped.Ok);
        Assert.True(capped.Capped);
        var cappedReceipt = capped.Receipt!;
        Assert.Equal("F1:3:i1:bfce22e4", Str(cappedReceipt, "digest"));
        Assert.Equal((1010.0, 1010.0), (Num(cappedReceipt, "toMinute"), Num(cappedReceipt, "appliedMinute")));
        Assert.Equal(1010, capped.Sim!["appliedMinute"]!.GetValue<double>());
        var cappedEvents = cappedReceipt["events"]!.AsArray();
        Assert.Equal(4, cappedEvents.Count);
        var cappedEvent = cappedEvents[3]!;
        Assert.Equal(("ev:3:F1:sim.catchup_capped:3", "sim.catchup_capped", "F1", 1010.0),
            (cappedEvent["eventId"]!.GetValue<string>(), cappedEvent["kind"]!.GetValue<string>(), cappedEvent["owner"]!.GetValue<string>(), cappedEvent["atMinute"]!.GetValue<double>()));
        Assert.Equal("{\"fromMinute\":1010,\"requestedToMinute\":1030,\"refusedAtMinute\":1025,\"steps\":2}", cappedEvent["data"]!.ToJsonString());
        Assert.Equal(4, capped.Events!.AsArray().Count);
    }

    [Fact]
    public void Sim2_budgets_stuck_provider_legs_children_digest_and_replay_match_golden()
    {
        var stuck = AdvanceSim.Run(BaseState(), Input(i => i.Minutes = 20), new ITickProvider[]
        {
            new SchedProvider("a", 1, new double[] { 1010 }, false, null, alwaysSame: 1010),
        }, new AdvanceSimOptions { Sim2 = true });
        Assert.Equal(("bad_proposal", "a did not advance past 1010"), (stuck.Code, stuck.Message));

        var budget2 = AdvanceSim.Run(BaseState(), Input(i => { i.Minutes = 30; i.Cause = "travel"; }), new ITickProvider[] { StrictA(), StrictB(), StrictC() }, new AdvanceSimOptions { Sim2 = true, TickBudget = 2 });
        Assert.Equal(("catchup_capped", "tick budget 2 would be exceeded at minute 1010 (requested 1030)", (double?)4, (double?)9),
            (budget2.Code, budget2.Message, budget2.CurrentRevision, budget2.SuggestedMinutes));
        var budget4 = AdvanceSim.Run(BaseState(), Input(i => { i.Minutes = 30; i.Cause = "travel"; }), new ITickProvider[] { StrictA(), StrictB(), StrictC() }, new AdvanceSimOptions { Sim2 = true, TickBudget = 4 });
        Assert.Equal(("catchup_capped", "tick budget 4 would be exceeded at minute 1020 (requested 1030)", (double?)4, (double?)19),
            (budget4.Code, budget4.Message, budget4.CurrentRevision, budget4.SuggestedMinutes));

        foreach (var (tweak, minutes) in new (Action<AdvanceInput>, double)[]
        {
            (i => i.Legs = new[] { new AdvanceLeg("x", 10) }, 30),
            (i => i.Legs = new[] { new AdvanceLeg("", 10) }, 10),
            (i => { }, 10.5),
        })
        {
            var bad = AdvanceSim.Run(BaseState(), Input(i =>
            {
                i.Minutes = minutes;
                tweak(i);
            }), null, new AdvanceSimOptions { Sim2 = true });
            Assert.Equal(("bad_proposal", "Travel legs must sum to the requested whole minutes"), (bad.Code, bad.Message));
        }

        var success = AdvanceSim.Run(BaseState(), Input(i =>
        {
            i.Minutes = 30; i.Cause = "travel"; i.ExpectedHead = null; i.ActorId = null; i.TurnKey = null;
            i.Legs = new[] { new AdvanceLeg("walk", 20), new AdvanceLeg("boat", 10) };
        }), new ITickProvider[] { StrictA(), StrictB(), StrictC() }, new AdvanceSimOptions { Sim2 = true, TickBudget = 10 });
        Assert.True(success.Ok);
        var receipt = success.Receipt!;
        Assert.Equal(("rc:F1:3", 1000.0, 1030.0, 1030.0, "sim2:986dc89d", 1.0, "rv", "pd", "F1:3:i1:e6fdd0b"),
            (Str(receipt, "receiptId"), Num(receipt, "fromMinute"), Num(receipt, "toMinute"), Num(receipt, "appliedMinute"),
                Str(receipt, "stateDigest"), Num(receipt, "seedVersion"), Str(receipt, "rulesVersion"), Str(receipt, "packDigest"), Str(receipt, "digest")));
        Assert.Equal(new[]
        {
            ("ev:3:A:a.ev:0", 1010.0), ("ev:3:B:b.ev:1", 1010.0), ("ev:3:C:c.ev:2", 1010.0),
            ("ev:3:A:a.ev:3", 1020.0), ("ev:3:B:b.ev:4", 1020.0), ("ev:3:A:a.ev:5", 1030.0),
        }, receipt["events"]!.AsArray().Select(e => (e!["eventId"]!.GetValue<string>(), e["atMinute"]!.GetValue<double>())).ToArray());
        Assert.Equal(new[] { "rb1010", "rb1020" }, receipt["rolls"]!.AsArray().Select(r => r!["rollId"]!.GetValue<string>()).ToArray());
        var children = receipt["children"]!.AsArray();
        Assert.Equal(2, children.Count);
        Assert.Equal(("rc:F1:3:leg:0:walk", "walk", 20.0, "rc:F1:3"),
            (children[0]!["receiptId"]!.GetValue<string>(), children[0]!["key"]!.GetValue<string>(), children[0]!["minutes"]!.GetValue<double>(), children[0]!["parentReceiptId"]!.GetValue<string>()));
        Assert.Equal("rc:F1:3:leg:1:boat", children[1]!["receiptId"]!.GetValue<string>());
        Assert.Equal("a1030", success.State!["placeId"]!.GetValue<string>());
        Assert.Equal(1020, success.State!["weather"]!["at"]!.GetValue<double>());
        var req = Assert.Single(success.Sim!["recentRequests"]!.AsArray());
        Assert.Equal(4, req!["expectedRevision"]!.GetValue<double>());
        Assert.Equal(2, req["branchLife"]!.GetValue<double>());

        var defaultSeed = AdvanceSim.Run(BaseState(new JsonObject
        {
            ["seedVersion"] = null, ["rulesVersion"] = "", ["packDigest"] = null,
        }), Input(i => { i.Cause = "travel"; i.ExpectedHead = null; i.ActorId = null; i.TurnKey = null; }), null, new AdvanceSimOptions { Sim2 = true });
        var defaultReceipt = defaultSeed.Receipt!;
        Assert.Equal(("sim2:b340c1d6", 2.0, "F1:3:i1:9dae7ac9"),
            (Str(defaultReceipt, "stateDigest"), Num(defaultReceipt, "seedVersion"), Str(defaultReceipt, "digest")));
        Assert.False(defaultReceipt.ContainsKey("rulesVersion"));
        Assert.False(defaultReceipt.ContainsKey("packDigest"));

        var withHead = AdvanceSim.Run(BaseState(new JsonObject { ["head"] = "h9" }), Input(i => { i.Cause = "travel"; i.ExpectedHead = "h9"; i.Minutes = 30; i.ActorId = null; i.TurnKey = null; }), null, new AdvanceSimOptions { Sim2 = true });
        Assert.True(withHead.Ok);
        Assert.Equal(("sim2:dd2cb826", "F1:3:i1:e92cd01b"), (Str(withHead.Receipt!, "stateDigest"), Str(withHead.Receipt!, "digest")));
        var staleHead = AdvanceSim.Run(BaseState(new JsonObject { ["head"] = "h9" }), Input(i => i.ExpectedHead = "h8"));
        Assert.Equal(("stale_head", "quote head is stale", (double?)4), (staleHead.Code, staleHead.Message, staleHead.CurrentRevision));

        // Replay tampered SIM2 receipt is refused only when a receipt with stateDigest is present.
        var sim2Simple = AdvanceSim.Run(BaseState(), Input(i => { i.Cause = "travel"; i.ExpectedHead = null; i.ActorId = null; i.TurnKey = null; }), null, new AdvanceSimOptions { Sim2 = true });
        var tampered = JsonNode.Parse(sim2Simple.Receipt!.ToJsonString())!.AsObject();
        tampered["digest"] = "tampered";
        var tamperedState = BaseState();
        var simCopy = JsonNode.Parse(sim2Simple.Sim!.ToJsonString())!.AsObject();
        simCopy["recentReceipts"] = new JsonArray(tampered);
        tamperedState["sim"] = simCopy;
        var tamperedResult = AdvanceSim.Run(tamperedState, Input(i => { i.Cause = "travel"; i.ExpectedHead = null; i.ActorId = null; i.TurnKey = null; }), null, new AdvanceSimOptions { Sim2 = true });
        Assert.Equal(("conflict", "Invalid simulation receipt"), (tamperedResult.Code, tamperedResult.Message));
        var replayState = BaseState();
        replayState["sim"] = JsonNode.Parse(sim2Simple.Sim!.ToJsonString());
        var replayed = AdvanceSim.Run(replayState, Input(i => { i.Cause = "travel"; i.ExpectedHead = null; i.ActorId = null; i.TurnKey = null; }), null, new AdvanceSimOptions { Sim2 = true });
        Assert.True(replayed.Ok);
        Assert.True(replayed.Replayed);
        Assert.Equal("F1:3:i1:b8d14378", Str(replayed.Receipt!, "digest"));
    }

    [Fact]
    public void Turn_key_source_refs_clock_visibility_filter_and_proposals_match_golden()
    {
        var expectedDigests = new[] { "367735bf", "d6ba3545", "3c6cf18c", "e4c2b64a" };
        var turnKeys = new[] { "m7:3", "m:", "m:x", "noseparator" };
        for (var i = 0; i < turnKeys.Length; i++)
        {
            var provider = new SchedProvider("x", 1, new double[] { 1010 }, false,
                (_, _) => new TickResult { Events = new[] { new RawEngineEvent { Kind = "k", Owner = "X" } } });
            var result = AdvanceSim.Run(BaseState(), Input(inp =>
            {
                inp.Cause = "travel"; inp.ExpectedHead = null; inp.ActorId = null; inp.TurnKey = turnKeys[i];
            }), new ITickProvider[] { provider });
            Assert.True(result.Ok);
            Assert.Equal($"F1:3:i1:{expectedDigests[i]}", Str(result.Receipt!, "digest"));
            var ev = Assert.Single(result.Receipt!["events"]!.AsArray())!;
            var sourceRef = ev["sourceRef"]!;
            Assert.Equal(turnKeys[i], sourceRef["turnKey"]!.GetValue<string>());
            if (i < 3)
            {
                var message = i == 0 ? "m7" : "m";
                var swipe = i == 0 ? 3 : 0;
                Assert.Equal(message, sourceRef["anchor"]!["messageId"]!.GetValue<string>());
                Assert.Equal(swipe, sourceRef["anchor"]!["swipeIndex"]!.GetValue<double>());
            }
            else
            {
                Assert.Null(sourceRef["anchor"]);
            }
        }

        var clockProvider = new SchedProvider("clock", 1, new double[] { 1010 }, false,
            (_, _) => new TickResult
            {
                Events = new[]
                {
                    new RawEngineEvent { Kind = "agenda.expired", Owner = "S3", Data = new JsonObject { ["visibility"] = "gm" } },
                    new RawEngineEvent { Kind = "agenda.expired", Owner = "S3", Data = new JsonObject { ["visibility"] = "public" } },
                    new RawEngineEvent { Kind = "thread.expired", Owner = "S3", Data = new JsonObject { ["visibility"] = "revealed" } },
                    new RawEngineEvent { Kind = "thread.expired", Owner = "S3", Data = new JsonObject { ["visibility"] = "gm" } },
                    new RawEngineEvent { Kind = "plain", Owner = "X" },
                },
            });
        var clock = AdvanceSim.Run(BaseState(), Input(), new ITickProvider[] { clockProvider });
        Assert.Equal("F1:3:i1:343e3913", Str(clock.Receipt!, "digest"));
        Assert.Equal(new[] { "ev:3:S3:agenda.expired:1", "ev:3:S3:thread.expired:2", "ev:3:X:plain:4" },
            clock.Receipt!["events"]!.AsArray().Select(e => e!["eventId"]!.GetValue<string>()).ToArray());
        Assert.Equal(new[] { "ev:3:S3:agenda.expired:0", "ev:3:S3:agenda.expired:1", "ev:3:S3:thread.expired:2", "ev:3:S3:thread.expired:3", "ev:3:X:plain:4" },
            clock.Events!.AsArray().Select(e => e!["eventId"]!.GetValue<string>()).ToArray());

        var calls = new List<(string Id, string Owner, double SerialNo, double At, double Serial, double Seed, string Place)>();
        ProposalResolution Resolve(Proposal proposal, JsonObject state, ProposalContext ctx)
        {
            calls.Add((proposal.Id, proposal.Owner, ctx.ProposalSerial, ctx.AtMinute, ctx.Serial, ctx.Seed, state["placeId"]!.GetValue<string>()));
            if (proposal.Id == "bad") return ProposalResolution.Refuse("nope", "x");
            var setPlace = proposal.Payload?["setPlace"] is JsonValue pv && pv.TryGetValue<string>(out var place) ? place : null;
            return ProposalResolution.Accept(
                setPlace is null ? null : new JsonObject { ["placeId"] = setPlace },
                new[] { new RawEngineEvent { Kind = "p.ev", Owner = proposal.Owner, AtMinute = ctx.AtMinute + 99, Data = new JsonObject { ["id"] = proposal.Id } } },
                new[] { new JsonObject { ["rollId"] = "pr-" + proposal.Id } });
        }
        var proposals = new[]
        {
            new Proposal { Id = "z", Owner = "B", Payload = Obj("{\"phase\":\"immediate\"}") },
            new Proposal { Id = "a", Owner = "A", TagIndex = 2, Payload = Obj("{\"setPlace\":\"fromA\"}") },
            new Proposal { Id = "b", Owner = "A", TagIndex = 1, Payload = new JsonObject() },
            new Proposal { Id = "bad", Owner = "A", TagIndex = 1, Payload = new JsonObject() },
            new Proposal { Id = "after2", Owner = "A", Payload = Obj("{\"phase\":\"after\",\"setPlace\":\"afterPlace\"}") },
            new Proposal { Id = "after1", Owner = "0", Payload = Obj("{\"phase\":\"after\"}") },
        };
        var proposalResult = AdvanceSim.Run(BaseState(), Input(i => { i.Minutes = 10; i.Proposals = proposals; }), null,
            new AdvanceSimOptions { ResolveProposal = Resolve });
        Assert.True(proposalResult.Ok);
        var onlyRefusal = Assert.Single(proposalResult.Refusals);
        Assert.Equal(new ProposalRefusal("bad", "A", "nope"), onlyRefusal);
        var receipt = proposalResult.Receipt!;
        Assert.Equal(("afterPlace", "F1:3:i1:8d863649"), (proposalResult.State!["placeId"]!.GetValue<string>(), Str(receipt, "digest")));
        Assert.Equal(new[] { "pr-b", "pr-a", "pr-z", "pr-after1", "pr-after2" },
            receipt["rolls"]!.AsArray().Select(r => r!["rollId"]!.GetValue<string>()).ToArray());
        var events = receipt["events"]!.AsArray();
        Assert.Equal(new[]
        {
            ("ev:3:A:p.ev:0", "A", 1000.0), ("ev:3:A:p.ev:1", "A", 1000.0), ("ev:3:B:p.ev:2", "B", 1000.0),
            ("ev:3:0:p.ev:3", "0", 1010.0), ("ev:3:A:p.ev:4", "A", 1010.0),
        }, events.Select(e => (e!["eventId"]!.GetValue<string>(), e["owner"]!.GetValue<string>(), e["atMinute"]!.GetValue<double>())).ToArray());
        Assert.Equal(new[]
        {
            ("b", "A", 1.0, 1000.0, 3.0, 42.0, "gate"),
            ("bad", "A", 2.0, 1000.0, 3.0, 42.0, "gate"),
            ("a", "A", 3.0, 1000.0, 3.0, 42.0, "gate"),
            ("z", "B", 4.0, 1000.0, 3.0, 42.0, "fromA"),
            ("after1", "0", 5.0, 1010.0, 3.0, 42.0, "fromA"),
            ("after2", "A", 6.0, 1010.0, 3.0, 42.0, "fromA"),
        }, calls.ToArray());
    }
}
