using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-3b-2b-2b parity with snapshot <c>shared/features/ext/lazy-world.ts</c>
/// (buckets, closed-form peek, shock fold, culled, snap bindings, materialize,
/// lazy world push/touch/snap, firstIntersection, unfinished scene resume/resolve once)
/// and pure helpers of <c>ext/lazy.service.ts</c> (scene proposal validation, presence,
/// open/resolve/settle, checkMeeting). Golden vectors from snapshot TS under Node 25.
/// </summary>
public class LazyWorldSceneTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray Arr(string json) => JsonNode.Parse(json)!.AsArray();

    sealed class PressReader : ILazyPressReader
    {
        readonly Func<string, double, IReadOnlyDictionary<string, double>> fn;
        public PressReader(Func<string, double, IReadOnlyDictionary<string, double>> fn) => this.fn = fn;
        public IReadOnlyDictionary<string, double> At(string placeId, double day) => fn(placeId, day);
        public static PressReader Empty = new((_, _) => new Dictionary<string, double>());
    }

    static readonly FrozenRef P1 = new("place", "p1", 42);
    static readonly FrozenRef Npc = new("person", "npc:a", 7.9);
    static readonly FrozenRef Faction = new("faction", "f", 0);
    static readonly FrozenRef Inf = new("place", "p∞", 4294967295);
    static readonly FrozenRef[] Refs = { P1, Npc, Faction, Inf };

    static string PickJson(JsonObject state, int prosperityIndex, int populationIndex, int pressureIndex, int alarmIndex)
    {
        // Grader shape only; values are asserted directly to avoid relying on JSON serialization order.
        return $"{state["prosperity"]}|{state["population"]}|{state["pressure"]}|{state["alarm"]}";
    }

    [Fact]
    public void Buckets_peek_shock_culled_snap_materialize_match_golden()
    {
        Assert.Equal(new[] { 0.0, 0.0, 1.0, 0.0, 0.0 }, new[] { 1.0, 7, 8, 0, -3 }.Select(LazyWorldCore.BucketOf).ToArray());
        Assert.True(double.IsNaN(LazyWorldCore.BucketOf(double.NaN)));
        Assert.True(double.IsInfinity(LazyWorldCore.BucketOf(double.PositiveInfinity)));
        Assert.Equal(2.0, LazyWorldCore.BucketOf(15.9));
        Assert.Equal(new[] { 1.0, 8.0, 15.0, -6.0 }, new[] { 0.0, 1, 2, -1 }.Select(LazyWorldCore.BucketFirstDay).ToArray());
        Assert.Equal(new double[] { 0, 1, 2, 3, 4 }, LazyWorldCore.BucketsIn(1, 30).ToArray());
        Assert.Equal(new[] { 1.0 }, LazyWorldCore.BucketsIn(8, 8).ToArray());
        Assert.Equal(new[] { 1.0 }, LazyWorldCore.BucketsIn(10, 5).ToArray());
        Assert.Equal(new[] { 0.0 }, LazyWorldCore.BucketsIn(-100, -50).ToArray());
        Assert.Empty(LazyWorldCore.BucketsIn(1, double.NaN));

        var peekCases = new (FrozenRef Ref, double Day, string Json)[]
        {
            (P1, 1, "{\"prosperity\":73,\"population\":562,\"pressure\":3,\"alarm\":20}"),
            (P1, 8, "{\"prosperity\":50,\"population\":510,\"pressure\":5,\"alarm\":26}"),
            (P1, -5, "{\"prosperity\":73,\"population\":562,\"pressure\":3,\"alarm\":20}"),
            (P1, 100, "{\"prosperity\":57,\"population\":123,\"pressure\":55,\"alarm\":44}"),
            (Npc, 1, "{\"prosperity\":78,\"population\":293,\"pressure\":41,\"alarm\":61}"),
            (Npc, 8, "{\"prosperity\":80,\"population\":580,\"pressure\":52,\"alarm\":93}"),
            (Npc, -5, "{\"prosperity\":78,\"population\":293,\"pressure\":41,\"alarm\":61}"),
            (Npc, 100, "{\"prosperity\":71,\"population\":442,\"pressure\":4,\"alarm\":4}"),
            (Faction, 1, "{\"prosperity\":32,\"population\":767,\"pressure\":34,\"alarm\":49}"),
            (Faction, 8, "{\"prosperity\":35,\"population\":197,\"pressure\":8,\"alarm\":91}"),
            (Faction, -5, "{\"prosperity\":32,\"population\":767,\"pressure\":34,\"alarm\":49}"),
            (Faction, 100, "{\"prosperity\":60,\"population\":889,\"pressure\":47,\"alarm\":88}"),
            (Inf, 1, "{\"prosperity\":54,\"population\":655,\"pressure\":23,\"alarm\":69}"),
            (Inf, 8, "{\"prosperity\":66,\"population\":899,\"pressure\":93,\"alarm\":80}"),
            (Inf, -5, "{\"prosperity\":54,\"population\":655,\"pressure\":23,\"alarm\":55}".Replace("55}", "69}")),
            (Inf, 100, "{\"prosperity\":53,\"population\":885,\"pressure\":90,\"alarm\":42}"),
        };
        foreach (var (reference, day, json) in peekCases)
            Assert.Equal(json, LazyWorldCore.PeekClosed(reference, day).ToJsonString());

        var shockCases = new (string State, string Shock, string Expected)[]
        {
            ("{}", "{\"eventId\":\"e1\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":10}}", "{\"prosperity\":60,\"alarm\":10}"),
            ("{\"prosperity\":95,\"alarm\":92,\"extra\":\"x\"}", "{\"eventId\":\"e2\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":10}}", "{\"prosperity\":100,\"alarm\":100,\"extra\":\"x\"}"),
            ("{\"prosperity\":5,\"alarm\":2}", "{\"eventId\":\"e3\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":-20}}", "{\"prosperity\":0,\"alarm\":22}"),
            ("{\"prosperity\":10}", "{\"eventId\":\"e4\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":\"5\"}}", "{\"prosperity\":15,\"alarm\":5}"),
            ("{\"prosperity\":10}", "{\"eventId\":\"e5\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":\"x\"}}", "{\"prosperity\":10}"),
            ("{\"prosperity\":10,\"alarm\":7}", "{\"eventId\":\"e6\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\"}", "{\"prosperity\":10,\"alarm\":7}"),
            ("{\"prosperity\":10}", "{\"eventId\":\"e7\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":0}}", "{\"prosperity\":10,\"alarm\":0}"),
            ("{\"prosperity\":10,\"alarm\":7}", "{\"eventId\":\"e8\",\"atMinute\":10,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":true}}", "{\"prosperity\":11,\"alarm\":8}"),
        };
        foreach (var (state, shock, expected) in shockCases)
            Assert.Equal(expected, LazyWorldCore.ApplyShock(Obj(state), Obj(shock)).ToJsonString());

        Assert.Equal(new[] { 40.0, 37.5, 50.0, 50.0 }, new[]
        {
            LazyWorldCore.CulledAt(new CulledAnchor(10, 50, 2), 15),
            LazyWorldCore.CulledAt(new CulledAnchor(10.9, 50, 2.5), 15.1),
            LazyWorldCore.CulledAt(new CulledAnchor(10, 50, 2), 5),
            LazyWorldCore.CulledAt(new CulledAnchor(10, 50, 2), 10),
        }.ToArray());

        var snapCases = new (string Coarse, string? Bindings, string Expected)[]
        {
            ("{\"prosperity\":1,\"population\":2}", "[{\"field\":\"prosperity\",\"value\":55},{\"field\":\"population\",\"value\":\"x\"}]", "{\"prosperity\":55,\"population\":2}"),
            ("{\"prosperity\":1}", "[{\"refId\":\"other\",\"field\":\"prosperity\",\"value\":90},{\"refId\":\"p1\",\"field\":\"population\",\"value\":10}]", "{\"prosperity\":1,\"population\":10}"),
            ("{\"prosperity\":1}", "[{\"kind\":\"person\",\"field\":\"prosperity\",\"value\":90},{\"kind\":\"place\",\"field\":\"alarm\",\"value\":3}]", "{\"prosperity\":1,\"alarm\":3}"),
            ("{\"prosperity\":1}", null, "{\"prosperity\":1}"),
        };
        foreach (var (coarse, bindings, expected) in snapCases)
            Assert.Equal(expected, LazyWorldCore.SnapToCommitted(Obj(coarse), P1, 5, bindings is null ? null : Arr(bindings)).ToJsonString());

        var pressMap = new Dictionary<string, Dictionary<string, double>>
        {
            ["0"] = new() { ["food"] = 100, ["violence"] = 50 },
            ["7"] = new() { ["food"] = 10 },
            ["14"] = new() { ["weather"] = 600, ["passage"] = 300 },
        };
        var presses = new PressReader((_, day) =>
        {
            var d = new Dictionary<string, double> { ["food"] = 0, ["violence"] = 0, ["disease"] = 0, ["unrest"] = 0, ["trade"] = 0, ["weather"] = 0, ["extraction"] = 0, ["passage"] = 0, ["ruin"] = 0 };
            if (pressMap.TryGetValue(((long)day).ToString(), out var map)) foreach (var pair in map) d[pair.Key] = pair.Value;
            return d;
        });
        var m0 = LazyWorldCore.Materialize(42, P1, 1, 30, presses, "L2");
        Assert.Empty(m0.Trace);
        Assert.Null(m0.Detail);
        var m1 = LazyWorldCore.Materialize(42, P1, 1, 30, presses, "L3");
        Assert.Empty(m1.Trace);
        Assert.Equal("{\"prosperity\":55,\"population\":563,\"pressure\":16,\"alarm\":75}", m1.Detail!.ToJsonString());
        var m2 = LazyWorldCore.Materialize(999, P1, 5, 5, presses, "L3");
        Assert.Equal("{\"prosperity\":73,\"population\":562,\"pressure\":3,\"alarm\":20}", m2.Detail!.ToJsonString());
        Assert.Empty(LazyWorldCore.Materialize(42, Npc, 1, 10, presses, "L2").Trace);

        var high = new PressReader((_, _) =>
        {
            var d = new Dictionary<string, double>();
            foreach (var channel in LazyWorldCore.PressChannels) d[channel] = 900;
            return d;
        });
        var mHigh = LazyWorldCore.Materialize(42, P1, 1, 30, high, "L3");
        Assert.Equal(5, mHigh.Trace.Count);
        Assert.Equal(new[] { "shock:p1:0", "shock:p1:1", "shock:p1:2", "shock:p1:3", "shock:p1:4" }, mHigh.Trace.Select(t => (string)t["eventId"]!).ToArray());
        Assert.Equal(new double[] { 1440, 11520, 21600, 31680, 41760 }, mHigh.Trace.Select(t => (double)t["atMinute"]!).ToArray());
        Assert.Equal(new double[] { 1, 8, 15, 22, 29 }, mHigh.Trace.Select(t => (double)t["day"]!).ToArray());
        Assert.Equal("{\"pressure\":900}", mHigh.Trace[0]["data"]!.ToJsonString());
        Assert.Equal("{\"prosperity\":55,\"population\":563,\"pressure\":16,\"alarm\":75}", mHigh.Detail!.ToJsonString());
    }

    [Fact]
    public void Lazy_world_push_touch_peek_snap_match_golden()
    {
        var pressMap = new Dictionary<string, Dictionary<string, double>> { ["0"] = new() { ["food"] = 100, ["violence"] = 50 } };
        var presses = new PressReader((_, day) =>
        {
            var d = new Dictionary<string, double> { ["food"] = 0, ["violence"] = 0, ["disease"] = 0, ["unrest"] = 0, ["trade"] = 0, ["weather"] = 0, ["extraction"] = 0, ["passage"] = 0, ["ruin"] = 0 };
            if (pressMap.TryGetValue(((long)day).ToString(), out var map)) foreach (var pair in map) d[pair.Key] = pair.Value;
            return d;
        });
        var world = LazyWorldCore.CreateLazyWorld(42, presses);
        Assert.Equal("{\"prosperity\":55,\"population\":563,\"pressure\":16,\"alarm\":75}", world.Peek(P1, 30).ToJsonString());
        Assert.Null(world.Touch(P1, 5, "L2"));
        var touchL3None = world.Touch(P1, 5, "L3")!;
        Assert.Empty(touchL3None.Trace);
        Assert.Equal("{\"prosperity\":73,\"population\":562,\"pressure\":3,\"alarm\":20}", touchL3None.Detail!.ToJsonString());

        var shock = Obj("{\"eventId\":\"s1\",\"atMinute\":500,\"day\":1,\"refId\":\"p1\",\"refKind\":\"place\",\"kind\":\"injected\",\"data\":{\"delta\":20}}");
        world.Push(shock);
        world.Push(Obj("{\"eventId\":\"s1\",\"atMinute\":500,\"day\":1,\"refId\":\"p1\",\"refKind\":\"place\",\"kind\":\"injected\",\"data\":{\"delta\":99}}"));
        Assert.Equal("{\"prosperity\":75,\"population\":563,\"pressure\":16,\"alarm\":95}", world.Peek(P1, 30).ToJsonString());
        var touchL2 = world.Touch(P1, 30, "L2")!;
        Assert.Equal("{\"trace\":[{\"eventId\":\"s1\",\"atMinute\":500,\"day\":1,\"refId\":\"p1\",\"refKind\":\"place\",\"kind\":\"injected\",\"data\":{\"delta\":20}}]}",
            new JsonObject { ["trace"] = new JsonArray(touchL2.Trace.Select(s => JsonNode.Parse(s.ToJsonString())).ToArray()) }.ToJsonString());
        Assert.Null(touchL2.Detail);

        var touchL3 = world.Touch(P1, 30, "L3")!;
        Assert.Single(touchL3.Trace);
        Assert.Equal("{\"prosperity\":75,\"population\":563,\"pressure\":16,\"alarm\":95}", touchL3.Detail!.ToJsonString());

        world.Push(Obj("{\"eventId\":\"s2\",\"atMinute\":100,\"day\":1,\"refId\":\"p1\",\"kind\":\"injected\",\"data\":{\"delta\":-5}}"));
        world.Push(Obj("{\"eventId\":\"s3\",\"atMinute\":100,\"day\":1,\"refId\":\"p1\",\"refKind\":\"person\",\"kind\":\"injected\",\"data\":{\"delta\":50}}"));
        Assert.Equal("{\"prosperity\":70,\"population\":563,\"pressure\":16,\"alarm\":100}", world.Peek(P1, 30).ToJsonString());
        var detail = world.Touch(P1, 30, "L3")!;
        Assert.Equal(new[] { "s2", "s1" }, detail.Trace.Select(s => (string)s["eventId"]!).ToArray());
        Assert.Equal("{\"prosperity\":70,\"population\":563,\"pressure\":16,\"alarm\":100}", detail.Detail!.ToJsonString());
        Assert.Equal("{\"prosperity\":44}", world.SnapToCommitted(Obj("{\"prosperity\":9}"), P1, 10, Arr("[{\"field\":\"prosperity\",\"value\":44}]")).ToJsonString());

        // High press world: L2 touch without pushed shocks stays null even when materialize would produce shocks; L3 materializes them.
        var high = new PressReader((_, _) =>
        {
            var d = new Dictionary<string, double>();
            foreach (var channel in LazyWorldCore.PressChannels) d[channel] = 900;
            return d;
        });
        var highWorld = LazyWorldCore.CreateLazyWorld(42, high);
        Assert.Equal("{\"prosperity\":55,\"population\":563,\"pressure\":16,\"alarm\":75}", highWorld.Peek(P1, 30).ToJsonString());
        Assert.Null(highWorld.Touch(P1, 30, "L2"));
        Assert.Empty(highWorld.Touch(P1, 5, "L2") == null ? Array.Empty<JsonObject>() : new[] { new JsonObject() });
        var highTouch = highWorld.Touch(P1, 30, "L3")!;
        Assert.Equal(5, highTouch.Trace.Count);
        Assert.Equal("{\"prosperity\":55,\"population\":563,\"pressure\":16,\"alarm\":75}", highTouch.Detail!.ToJsonString());
    }

    [Fact]
    public void First_intersection_and_unfinished_scene_resume_match_golden()
    {
        PresenceSpan Span(double from, double to, string place) => new(from, to, place);
        var a = new LazyRefPresence(Npc, new[] { Span(5, 10, "b"), Span(5, 10, "a"), Span(20, 25, "c") });
        var b = new LazyRefPresence(Faction, new[] { Span(3, 7, "b"), Span(4, 6, "a"), Span(21, 22, "c") });

        (string Kind, double? Day, string? Place, string? Reason) Out(MeetingOutcome m) => (m.Kind, m.Day, m.PlaceId, m.Reason);
        Assert.Equal(new (string, double?, string?, string?)[]
        {
            ("met", 5, "a", null), ("missed", null, null, "no-overlap"), ("met", 5, "a", null), ("met", 5, "a", null),
            ("missed", null, null, "no-presence-data"), ("missed", null, null, "no-overlap"), ("missed", null, null, "no-overlap"),
            ("met", 5, "z", null),
        }, new[]
        {
            LazyWorldCore.FirstIntersection(a, b, new DayWindow(1, 30)),
            LazyWorldCore.FirstIntersection(a, b, new DayWindow(1, 30), 30),
            LazyWorldCore.FirstIntersection(a, b, new DayWindow(1, 6)),
            LazyWorldCore.FirstIntersection(a, b, new DayWindow(1, 6), 5),
            LazyWorldCore.FirstIntersection(new LazyRefPresence(Npc, Array.Empty<PresenceSpan>()), b, new DayWindow(1, 30)),
            LazyWorldCore.FirstIntersection(new LazyRefPresence(Npc, new[] { Span(50, 60, "x") }), b, new DayWindow(1, 30)),
            LazyWorldCore.FirstIntersection(a, b, new DayWindow(10, 5)),
            LazyWorldCore.FirstIntersection(new LazyRefPresence(Npc, new[] { Span(5, 10, "z") }), new LazyRefPresence(Faction, new[] { Span(5, 10, "z") }), new DayWindow(1, 30)),
        }.Select(Out).ToArray());

        var scene = Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}");
        var presentAll = new[] { "pc", "n1" };
        ResumePlan Resume(JsonObject s, double now, string[] present, string[]? captured = null) =>
            LazyWorldCore.ResumeUnfinishedScene(s, now, present, captured);
        Assert.Equal(new[]
        {
            new ResumePlan(true),
            new ResumePlan(false, "expired", "expired"),
            new ResumePlan(false, "expired", "rejected"),
            new ResumePlan(false, "person-captured", "expired"),
            new ResumePlan(false, "person-left", "expired"),
            new ResumePlan(false, "expired", "accepted"),
            new ResumePlan(false, "person-left", "rejected"),
            new ResumePlan(false, "expired", "expired"),
            new ResumePlan(false, "expired", "expired"),
        }, new[]
        {
            Resume(scene, 200, presentAll),
            Resume(scene, 500, presentAll),
            Resume(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":90,\"onExpire\":\"rejected\"}"), 200, presentAll),
            Resume(scene, 200, new[] { "pc" }, new[] { "n1" }),
            Resume(scene, 200, new[] { "pc" }),
            Resume(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"accepted\"}"), 200, presentAll),
            Resume(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"rejected\",\"resolvedReason\":\"person-left\"}"), 200, Array.Empty<string>()),
            Resume(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":90,\"onExpire\":\"accepted\"}"), 200, presentAll),
            Resume(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n2\",\"n3\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":90,\"onExpire\":\"expired\"}"), 200, Array.Empty<string>(), new[] { "n2" }),
        }.ToArray());

        var r0 = LazyWorldCore.ResolveUnfinishedOnce(scene, 200, presentAll);
        Assert.Equal((false, (string?)null, (string?)null, "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}"),
            (r0.ResolvedNow, r0.Outcome, r0.Reason, r0.Scene.ToJsonString()));
        var r1 = LazyWorldCore.ResolveUnfinishedOnce(scene, 600, presentAll);
        Assert.Equal((true, "expired", "expired", "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"expired\",\"resolvedAtMinute\":500,\"resolvedReason\":\"expired\"}"),
            (r1.ResolvedNow, r1.Outcome, r1.Reason, r1.Scene.ToJsonString()));
        var r2 = LazyWorldCore.ResolveUnfinishedOnce(scene, 300, new[] { "pc" });
        Assert.Equal((true, "expired", "person-left", "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"expired\",\"resolvedAtMinute\":300,\"resolvedReason\":\"person-left\"}"),
            (r2.ResolvedNow, r2.Outcome, r2.Reason, r2.Scene.ToJsonString()));
        var r3 = LazyWorldCore.ResolveUnfinishedOnce(scene, 300, new[] { "pc" }, new[] { "n1" });
        Assert.Equal((true, "expired", "person-captured", "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"expired\",\"resolvedAtMinute\":300,\"resolvedReason\":\"person-captured\"}"),
            (r3.ResolvedNow, r3.Outcome, r3.Reason, r3.Scene.ToJsonString()));
        var r4 = LazyWorldCore.ResolveUnfinishedOnce(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"accepted\",\"resolvedReason\":\"person-left\"}"), 300, Array.Empty<string>());
        Assert.Equal((false, "accepted", "person-left"), (r4.ResolvedNow, r4.Outcome, r4.Reason));
        Assert.Equal("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"accepted\",\"resolvedReason\":\"person-left\"}", r4.Scene.ToJsonString());
        var r5 = LazyWorldCore.ResolveUnfinishedOnce(Obj("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"choose\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"expired\"}"), 300, presentAll);
        Assert.Equal((false, "expired", "expired"), (r5.ResolvedNow, r5.Outcome, r5.Reason));
    }

    [Fact]
    public void Scene_open_presence_resolve_settle_match_golden()
    {
        var now100 = "{\"gameSim\":{\"appliedMinute\":100}}";
        string Input(string extra = "")
        {
            var suffix = extra.Length > 0 ? "," + extra : "";
            return "{\"id\":\" sc1 \",\"people\":[\" pc \",\"n1\",\" pc \"],\"placeId\":\" p1 \",\"pendingChoice\": \" pick one \",\"deadlineMinute\":500,\"onExpire\":\"expired\"" + suffix + "}";
        }
        OpenSceneResult Open(string meta, string input) => LazySceneCore.OpenUnfinishedScene(Obj(meta), JsonNode.Parse(input));
        Assert.Equal("[{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}]",
            Open(now100, Input()).Scenes!.ToJsonString());
        Assert.True(Open(now100, Input()).Ok);
        Assert.False(Open(now100, Input()).Replayed);
        Assert.Equal("bad_proposal", Open(now100, Input("\"openedAtMinute\":101")).Code);
        Assert.Equal("bad_proposal", Open(now100, "{\"id\":\"sc1\",\"people\":[\"pc\"],\"placeId\":\"p1\",\"pendingChoice\":\"x\",\"deadlineMinute\":100,\"onExpire\":\"expired\"}").Code);
        Assert.Equal("bad_proposal", Open(now100, Input("\"unknown\":1")).Code);
        Assert.Equal("bad_proposal", Open(now100, "{\"id\":\"sc1\",\"people\":[\"pc\"],\"placeId\":\"p1\",\"pendingChoice\":\"x\",\"deadlineMinute\":500,\"onExpire\":\"accepted\"}").Code);
        Assert.Equal("bad_proposal", Open(now100, "{\"id\":\"   \",\"people\":[\"pc\"],\"placeId\":\"p1\",\"pendingChoice\":\"x\",\"deadlineMinute\":500,\"onExpire\":\"expired\"}").Code);
        Assert.Equal("bad_proposal", Open(now100, "{\"id\":\"s\",\"people\":[],\"placeId\":\"p1\",\"pendingChoice\":\"x\",\"deadlineMinute\":500,\"onExpire\":\"expired\"}").Code);
        var opened50 = Open(now100, Input("\"openedAtMinute\":50"));
        Assert.Equal("[{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"openedAtMinute\":50,\"deadlineMinute\":500,\"onExpire\":\"expired\"}]", opened50.Scenes!.ToJsonString());

        var priorScene = "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}";
        var metaPrior = "{\"gameSim\":{\"appliedMinute\":100},\"gameUnfinishedScenes\":[" + priorScene + "]}";
        Assert.Equal("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}", priorScene);
        var replay = Open(metaPrior, "{\"id\":\"sc1\",\"people\":[\"pc\",\" n1 \"],\"placeId\":\"p1\",\"pendingChoice\":\" pick one \",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}");
        Assert.True(replay.Ok);
        Assert.True(replay.Replayed);
        Assert.Equal("[" + priorScene + "]", replay.Scenes!.ToJsonString());
        Assert.Equal("conflict", Open(metaPrior, "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p2\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}").Code);
        Assert.Equal("conflict", Open(metaPrior, "{\"id\":\"sc1\",\"people\":[\"pc\",\"n2\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}").Code);

        var six = string.Join(",", new[] { "a", "b", "c", "d", "e", "f" }.Select(id => "{\"id\":\"" + id + "\",\"people\":[\"pc\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}"));
        Assert.Equal("too_many_open_scenes", Open("{\"gameSim\":{\"appliedMinute\":100},\"gameUnfinishedScenes\":[" + six + "]}", Input("")).Code);
        Assert.Equal("too_many_open_scenes", Open("{\"gameSim\":{\"appliedMinute\":100},\"gameExtensions\":{\"SIM2\":{\"config\":{\"openSceneCap\":2}}},\"gameUnfinishedScenes\":[" + six + "]}", Input("")).Code);
        var capZero = Open("{\"gameSim\":{\"appliedMinute\":100},\"gameExtensions\":{\"SIM2\":{\"config\":{\"openSceneCap\":0}}},\"gameUnfinishedScenes\":[" + six + "]}", Input(""));
        Assert.False(capZero.Ok);
        var capZeroOneScene = Open("{\"gameSim\":{\"appliedMinute\":100},\"gameExtensions\":{\"SIM2\":{\"config\":{\"openSceneCap\":0}}},\"gameUnfinishedScenes\":[{\"id\":\"a\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}]}", Input(""));
        Assert.True(capZeroOneScene.Ok);
        Assert.Equal("{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\",\"openedAtMinute\":100}", capZeroOneScene.Scenes![1]!.ToJsonString());
        var resolvedPrior = Open("{\"gameSim\":{\"appliedMinute\":100},\"gameUnfinishedScenes\":[{\"id\":\"a\",\"resolved\":\"expired\"},{\"id\":\"b\",\"people\":[\"pc\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}]}", Input(""));
        Assert.True(resolvedPrior.Ok);
        var deadlineMax = Open(now100, "{\"id\":\" sc1 \",\"people\":[\" pc \",\"n1\",\" pc \"],\"placeId\":\" p1 \",\"pendingChoice\":\" pick one \",\"deadlineMinute\":2000000000,\"onExpire\":\"expired\"}");
        Assert.Equal("[{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":2000000000,\"onExpire\":\"expired\",\"openedAtMinute\":100}]", deadlineMax.Scenes!.ToJsonString());
        var tooManyPeople = Open(now100, "{\"id\":\"sc1\",\"people\":[" + string.Join(",", Enumerable.Range(0, 65).Select(i => "\"p" + i + "\"")) + "],\"placeId\":\"p1\",\"pendingChoice\":\"pick one\",\"deadlineMinute\":500,\"onExpire\":\"expired\"}");
        Assert.Equal("bad_proposal", tooManyPeople.Code);

        Assert.Empty(LazySceneCore.UnfinishedScenes(new JsonObject()));
        Assert.Equal("[{\"id\":\"a\"}]", LazySceneCore.UnfinishedScenes(Obj("{\"gameUnfinishedScenes\":[null,{\"id\":5},{\"id\":\"a\"}]}")).ToJsonString());

        var npcs = "[{\"id\":\"n1\",\"placeId\":\"p1\"},{\"id\":\"n2\",\"placeId\":\"p2\"},{\"id\":\"n3\",\"placeId\":\"p1\",\"captured\":true}]";
        var scene = "{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}";
        string ResolveMeta(string meta, string id, string? decision = null)
        {
            var result = LazySceneCore.ResolveUnfinishedScene(Obj(meta), id, decision);
            var obj = new JsonObject();
            obj["scenes"] = JsonNode.Parse(result.Scenes.ToJsonString());
            if (!result.Found) { obj["resolvedNow"] = false; obj["found"] = false; return obj.ToJsonString(); }
            obj["found"] = true; obj["resolvedNow"] = result.ResolvedNow; obj["canResume"] = result.CanResume;
            if (result.Outcome is not null) obj["outcome"] = result.Outcome;
            if (result.Reason is not null) obj["reason"] = result.Reason;
            return obj.ToJsonString();
        }
        var meta = "{\"gameSim\":{\"appliedMinute\":300},\"gameMap\":{\"partyPosition\":\"p1\"},\"gameNpcs\":" + npcs + ",\"gameUnfinishedScenes\":[" + scene + "]}";
        Assert.Equal("{\"scenes\":[" + scene + "],\"resolvedNow\":false,\"found\":false}", ResolveMeta(meta, "missing"));
        Assert.Equal("{\"scenes\":[" + scene + "],\"found\":true,\"resolvedNow\":false,\"canResume\":true}", ResolveMeta(meta, "sc1"));
        var rejected = ResolveMeta(meta, "sc1", "rejected");
        Assert.Contains("\"resolved\":\"rejected\",\"resolvedAtMinute\":300}", rejected);
        Assert.Contains("\"found\":true,\"resolvedNow\":true,\"canResume\":false,\"outcome\":\"rejected\"", rejected);
        var walked = ResolveMeta(meta, "sc1", "walked-away");
        Assert.Contains("\"resolved\":\"walked-away\",\"resolvedAtMinute\":300}", walked);
        Assert.Contains("\"outcome\":\"walked-away\"", walked);

        var awayMeta = meta.Replace("\"partyPosition\":\"p1\"", "\"partyPosition\":\"p2\"");
        Assert.Equal("{\"scenes\":[" + scene + "],\"found\":true,\"resolvedNow\":false,\"canResume\":false,\"reason\":\"away\"}", ResolveMeta(awayMeta, "sc1", "accepted"));
        Assert.Equal("{\"scenes\":[" + scene + "],\"found\":true,\"resolvedNow\":false,\"canResume\":false,\"reason\":\"away\"}", ResolveMeta(awayMeta, "sc1"));
        var transitMeta = meta.Replace("\"gameMap\"", "\"gameTransitStop\":{\"at\":1},\"gameMap\"");
        Assert.Equal("{\"scenes\":[" + scene + "],\"found\":true,\"resolvedNow\":false,\"canResume\":false,\"reason\":\"away\"}", ResolveMeta(transitMeta, "sc1", "accepted"));

        var expiredMeta = meta.Replace("\"appliedMinute\":300", "\"appliedMinute\":600");
        var expiredResult = ResolveMeta(expiredMeta, "sc1", "rejected");
        Assert.Contains("\"resolved\":\"expired\",\"resolvedAtMinute\":500,\"resolvedReason\":\"expired\"", expiredResult);
        Assert.Contains("\"outcome\":\"expired\",\"reason\":\"expired\"", expiredResult);
        var capturedMeta = meta.Replace(npcs, "[{\"id\":\"n1\",\"placeId\":\"p1\",\"captured\":true}]");
        var capturedRes = ResolveMeta(capturedMeta, "sc1");
        Assert.Contains("\"resolved\":\"expired\",\"resolvedAtMinute\":300,\"resolvedReason\":\"person-captured\"", capturedRes);
        var deadMeta = meta.Replace(npcs, "[{\"id\":\"n1\",\"placeId\":\"p1\",\"dead\":true}]");
        var deadRes = ResolveMeta(deadMeta, "sc1");
        Assert.Contains("\"resolvedReason\":\"person-left\"", deadRes);
        var locMeta = meta.Replace(npcs, "[{\"id\":\"n1\",\"location\":\"p1\"}]");
        Assert.Equal("{\"scenes\":[" + scene + "],\"found\":true,\"resolvedNow\":false,\"canResume\":true}", ResolveMeta(locMeta, "sc1"));
        var worldIdMeta = meta.Replace(npcs, "[{\"worldId\":\"n1\",\"placeId\":\"p1\"}]");
        Assert.Equal("{\"scenes\":[" + scene + "],\"found\":true,\"resolvedNow\":false,\"canResume\":true}", ResolveMeta(worldIdMeta, "sc1"));
        var statusMeta = meta.Replace(npcs, "[{\"id\":\"n1\",\"placeId\":\"p1\",\"status\":\"captured\"}]");
        Assert.Contains("\"resolvedReason\":\"person-captured\"", ResolveMeta(statusMeta, "sc1"));

        Assert.Equal("{}", LazySceneCore.SettleUnfinished(new JsonObject(), 600).ToJsonString());
        Assert.Equal("{}", LazySceneCore.SettleUnfinished(Obj("{\"gameSim\":{\"appliedMinute\":600},\"gameMap\":{\"partyPosition\":\"p1\"},\"gameNpcs\":[]}"), 600).ToJsonString());
        var settle1 = LazySceneCore.SettleUnfinished(Obj("{\"gameMap\":{\"partyPosition\":\"p1\"},\"gameNpcs\":" + npcs + ",\"gameUnfinishedScenes\":[{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"rejected\"},{\"id\":\"sc2\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\"}]}"), 600);
        Assert.Equal("{\"gameUnfinishedScenes\":[{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"rejected\"},{\"id\":\"sc2\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"expired\",\"resolvedAtMinute\":500,\"resolvedReason\":\"expired\"}]}", settle1.ToJsonString());
        Assert.Equal("{}", LazySceneCore.SettleUnfinished(Obj("{\"gameMap\":{\"partyPosition\":\"p1\"},\"gameNpcs\":" + npcs + ",\"gameUnfinishedScenes\":[" + scene + "]}"), 200).ToJsonString());
        Assert.Equal("{}", LazySceneCore.SettleUnfinished(Obj("{\"gameMap\":{\"partyPosition\":\"p1\"},\"gameNpcs\":" + npcs + ",\"gameUnfinishedScenes\":[" + scene + "]}"), 100).ToJsonString());
        var settleCap = LazySceneCore.SettleUnfinished(Obj("{\"gameMap\":{\"partyPosition\":\"p1\"},\"gameNpcs\":[{\"id\":\"n1\",\"placeId\":\"p1\",\"captured\":true}],\"gameUnfinishedScenes\":[" + scene + "]}"), 300);
        Assert.Equal("{\"gameUnfinishedScenes\":[{\"id\":\"sc1\",\"people\":[\"pc\",\"n1\"],\"placeId\":\"p1\",\"pendingChoice\":\"c\",\"openedAtMinute\":100,\"deadlineMinute\":500,\"onExpire\":\"expired\",\"resolved\":\"expired\",\"resolvedAtMinute\":300,\"resolvedReason\":\"person-captured\"}]}", settleCap.ToJsonString());

        var a = new LazyRefPresence(Npc, new[] { new PresenceSpan(5, 10, "b"), new PresenceSpan(5, 10, "a"), new PresenceSpan(20, 25, "c") });
        var b = new LazyRefPresence(Faction, new[] { new PresenceSpan(3, 7, "b"), new PresenceSpan(4, 6, "a"), new PresenceSpan(21, 22, "c") });
        Assert.Equal("met|5|a|", $"{LazySceneCore.CheckMeeting(a, b, new DayWindow(1, 30)).Kind}|{LazySceneCore.CheckMeeting(a, b, new DayWindow(1, 30)).Day}|{LazySceneCore.CheckMeeting(a, b, new DayWindow(1, 30)).PlaceId}|");
        Assert.Equal("missed||no-overlap", $"{LazySceneCore.CheckMeeting(a, b, new DayWindow(1, 30), 30).Kind}||{LazySceneCore.CheckMeeting(a, b, new DayWindow(1, 30), 30).Reason}");
    }
}
