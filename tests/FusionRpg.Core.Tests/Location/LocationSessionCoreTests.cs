using System.Text.Json.Nodes;
using FusionRpg.Core.Location;
using Xunit;

namespace FusionRpg.Core.Tests.Location;

public class LocationSessionCoreTests
{
    sealed class FixtureAdapter : ILocationReadPort, ILocationCommandPort
    {
        readonly JsonObject _golden;
        readonly Dictionary<string, JsonObject> _views = new(StringComparer.Ordinal);
        readonly Dictionary<string, JsonObject> _outcomes = new(StringComparer.Ordinal);
        int _revisionCounter;
        public int CallCount;
        bool _failNextRead;
        public bool FailNextSubmit;

        public FixtureAdapter()
        {
            var path = Path.Combine(AppContext.BaseDirectory, "Location", "location-fixtures-golden.json");
            _golden = (JsonObject)JsonNode.Parse(File.ReadAllText(path))!;
            foreach (var pair in (JsonObject)_golden["views"]!)
                _views[pair.Key] = (JsonObject)pair.Value!.DeepClone();
        }

        public void SimulateReadFailureOnce() => _failNextRead = true;
        static JsonNode? Clone(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
        static string Str(JsonNode? n)
    {
        if (n is not JsonValue v) return "";
        if (v.TryGetValue<string>(out var s)) return s;
        try { return System.Text.Json.JsonSerializer.Deserialize<string>(n.ToJsonString()) ?? ""; } catch { return ""; }
    }
        static JsonObject CloneObj(JsonNode n) => (JsonObject)JsonNode.Parse(n.ToJsonString())!;
        static JsonArray CloneArr(JsonNode n) => (JsonArray)JsonNode.Parse(n.ToJsonString())!;
        static int IntOf(JsonNode? n) => n is JsonValue v ? (v.TryGetValue<int>(out var i) ? i : (v.TryGetValue<double>(out var d) ? (int)d : 0)) : 0;

        public Task<JsonObject> ReadAsync(JsonObject reference)
        {
            CallCount++;
            if (_failNextRead)
            {
                _failNextRead = false;
                throw new LocationPortException("simulated read failure");
            }
            var kind = Str(reference["kind"]);
            if (!_views.TryGetValue(kind, out var view)) throw new LocationPortException($"No fixture for {kind}");
            var cloned = LocationContractCore.CloneView(view);
            cloned["ref"] = kind == "interior"
                ? new JsonObject { ["kind"] = "interior", ["id"] = Str(reference["id"]) is { Length: > 0 } id ? id : Str(view["ref"]!["id"]) }
                : CloneObj(view["ref"]!);
            return Task.FromResult(cloned);
        }

        static List<JsonObject> ManhattanPath(JsonObject from, JsonObject to)
        {
            var path = new List<JsonObject>();
            var x = IntOf(from["x"]); var y = IntOf(from["y"]);
            var tx = IntOf(to["x"]); var ty = IntOf(to["y"]);
            while (x != tx)
            {
                x += Math.Sign(tx - x);
                path.Add(new JsonObject { ["x"] = x, ["y"] = y });
            }
            while (y != ty)
            {
                y += Math.Sign(ty - y);
                path.Add(new JsonObject { ["x"] = x, ["y"] = y });
            }
            return path;
        }

        public Task<JsonObject> SubmitAsync(JsonObject reference, JsonObject command)
        {
            CallCount++;
            var requestId = Str(command["requestId"]);
            if (_outcomes.TryGetValue(requestId, out var priorNode))
            {
                var prior = CloneObj(priorNode);
                ((JsonObject)prior["receipt"]!)["replayed"] = true;
                if (prior["view"] is JsonObject pv) prior["view"] = LocationContractCore.CloneView(pv);
                return Task.FromResult(prior);
            }
            if (FailNextSubmit)
            {
                FailNextSubmit = false;
                throw new LocationPortException("network down");
            }
            var kind = Str(reference["kind"]);
            if (!_views.TryGetValue(kind, out var stored)) throw new LocationPortException($"No fixture for {kind}");
            var view = LocationContractCore.CloneView(stored);
            if (kind == "interior")
                view["ref"] = new JsonObject { ["kind"] = "interior", ["id"] = Str(reference["id"]) is { Length: > 0 } id ? id : Str(stored["ref"]!["id"]) };
            var envelope = LocationContractCore.ValidateCommandEnvelope(command);
            if (!(envelope["ok"] is JsonValue eok && eok.TryGetValue<bool>(out var eokb) && eokb))
                return Task.FromResult(LocationContractCore.RefusalOutcome(requestId, Str(envelope["code"]), "location.bad_command"));
            var allowed = LocationContractCore.ValidateCommandForView(view, envelope["value"]);
            if (!(allowed["ok"] is JsonValue aok && aok.TryGetValue<bool>(out var aokb) && aokb))
            {
                var refusal = LocationContractCore.RefusalOutcome(requestId, Str(allowed["code"]), "location.bad_command");
                _outcomes[requestId] = (JsonObject)refusal.DeepClone();
                return Task.FromResult(refusal);
            }
            var normalized = (JsonObject)allowed["value"]!;
            var party = ((JsonArray)view["actors"]!).OfType<JsonObject>().FirstOrDefault(a => a["isParty"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb);
            if (party is null)
                return Task.FromResult(LocationContractCore.RefusalOutcome(requestId, "invalid_view", "location.error.invalid"));
            var partyCell = (JsonObject)party["cell"]!;
            if (Str(normalized["type"]) == "leave")
            {
                if (kind != "dungeon")
                    return Task.FromResult(LocationContractCore.RefusalOutcome(requestId, "unsupported_command", "location.bad_command"));
                var exit = ((JsonArray)view["exits"]!).OfType<JsonObject>().FirstOrDefault(e => Str(e["kind"]) == "way-out");
                var exitCell = exit?["cell"] as JsonObject;
                if (exitCell is null || IntOf(partyCell["x"]) != IntOf(exitCell["x"]) || IntOf(partyCell["y"]) != IntOf(exitCell["y"]))
                    return Task.FromResult(LocationContractCore.RefusalOutcome(requestId, "not_at_exit", "location.refused.notAtExit"));
                var left = new JsonObject
                {
                    ["receipt"] = new JsonObject
                    {
                        ["requestId"] = requestId, ["accepted"] = true, ["replayed"] = false,
                        ["ownerReceiptId"] = $"fixture-{++_revisionCounter}",
                    },
                    ["view"] = null, ["exited"] = true,
                };
                _outcomes[requestId] = (JsonObject)left.DeepClone();
                return Task.FromResult(left);
            }
            var target = (JsonObject)normalized["target"]!;
            (int X, int Y) dest;
            if (Str(target["kind"]) == "spot")
            {
                var spot = ((JsonArray)view["spots"]!).OfType<JsonObject>().FirstOrDefault(s => Str(s["id"]) == Str(target["spotId"]));
                if (spot is null) return Task.FromResult(LocationContractCore.RefusalOutcome(requestId, "unknown_target", "location.bad_command"));
                var sc = (JsonObject)spot["cell"]!;
                dest = (IntOf(sc["x"]), IntOf(sc["y"]));
            }
            else dest = (IntOf(target["x"]), IntOf(target["y"]));
            if (IntOf(partyCell["x"]) == dest.X && IntOf(partyCell["y"]) == dest.Y)
            {
                var refusal = LocationContractCore.RefusalOutcome(requestId, "already_there", "location.refused.alreadyThere");
                _outcomes[requestId] = (JsonObject)refusal.DeepClone();
                return Task.FromResult(refusal);
            }
            var from = (JsonObject)partyCell.DeepClone();
            var destination = new JsonObject { ["x"] = dest.X, ["y"] = dest.Y };
            var path = ManhattanPath(partyCell, destination);
            party["cell"] = destination.DeepClone();
            if (path.Count > 1)
            {
                var prev = path[^2];
                party["facing"] = dest.Y > IntOf(prev["y"]) ? "s" : dest.Y < IntOf(prev["y"]) ? "n"
                    : dest.X > IntOf(prev["x"]) ? "e" : "w";
            }
            _revisionCounter++;
            view["revision"] = $"{kind}-fixture-v{_revisionCounter + 1}";
            if (view["hour"] is JsonValue hv && hv.TryGetValue<int>(out var hour))
                view["hour"] = (hour + 1) % 24;
            if (kind == "dungeon")
            {
                var exit = ((JsonArray)view["exits"]!).OfType<JsonObject>().FirstOrDefault(e => Str(e["kind"]) == "way-out");
                var ec = exit?["cell"] as JsonObject;
                var nowCell = (JsonObject)party["cell"]!;
                var atExit = ec is not null && IntOf(nowCell["x"]) == IntOf(ec["x"]) && IntOf(nowCell["y"]) == IntOf(ec["y"]);
                view["capabilities"] = atExit
                    ? new JsonArray("walk-cell", "leave")
                    : new JsonArray("walk-cell");
            }
            _views[kind] = LocationContractCore.CloneView(view);
            var outcome = new JsonObject
            {
                ["receipt"] = new JsonObject
                {
                    ["requestId"] = requestId, ["accepted"] = true, ["replayed"] = false, ["minutes"] = 1,
                    ["position"] = destination.DeepClone(), ["ownerReceiptId"] = $"fixture-{_revisionCounter}",
                },
                ["view"] = LocationContractCore.CloneView(view),
                ["transition"] = new JsonObject
                {
                    ["actorId"] = Str(party["id"]), ["from"] = from.DeepClone(),
                    ["path"] = new JsonArray(path.Select(p => (JsonNode?)p.DeepClone()).ToArray()),
                },
            };
            _outcomes[requestId] = (JsonObject)outcome.DeepClone();
            return Task.FromResult(outcome);
        }
    }

    static (FixtureAdapter Adapter, LocationSessionCore Session) WithFixture()
    {
        var adapter = new FixtureAdapter();
        var seq = 0;
        var session = new LocationSessionCore(adapter, adapter, () => $"req-{++seq}");
        return (adapter, session);
    }
    static JsonObject Ref(string kind) => new() { ["kind"] = kind, ["id"] = $"fixture-{kind}" };
    static string Str(JsonNode? n) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : "";
    static JsonObject? PartyView(LocationSessionCore session) =>
        ((JsonObject)session.GetSnapshot()["view"]!)["actors"]!.AsArray().OfType<JsonObject>()
        .FirstOrDefault(a => a["isParty"] is JsonValue pv && pv.TryGetValue<bool>(out var pb) && pb);

    [Fact]
    public async Task Town_opens_and_walks_spots_duplicate_cache_stale_and_read_error()
    {
        var (adapter, session) = WithFixture();
        Assert.True(await session.OpenAsync(Ref("town")));
        var snap = session.GetSnapshot();
        Assert.Equal("exploring", Str(snap["state"]));
        var view = (JsonObject)snap["view"]!;
        Assert.Contains("walk-spot", view["capabilities"]!.AsArray().Select(n => Str(n)));
        var cellCmd = LocationContractCore.CreateCommand(view, "req-cell", "walk", new JsonObject { ["kind"] = "cell", ["x"] = 6, ["y"] = 5 });
        Assert.False((bool)LocationContractCore.ValidateCommandForView(view, cellCmd)["ok"]!);
        var walk = LocationContractCore.CreateCommand(view, "req-walk", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "home-1" });
        var outcome = await session.SubmitAsync(walk);
        Assert.True((bool)outcome["receipt"]!["accepted"]!);
        var party = PartyView(session)!;
        Assert.Equal(3, (int)party["cell"]!["x"]!);
        Assert.Equal(4, (int)party["cell"]!["y"]!);
        Assert.NotEqual(Str(view["revision"]), Str(session.GetSnapshot()["view"]!["revision"]));

        // duplicate requestId replay returns cached outcome without owner call
        var (adapter2, session2) = WithFixture();
        await session2.OpenAsync(Ref("town"));
        var v2 = (JsonObject)session2.GetSnapshot()["view"]!;
        var dup = LocationContractCore.CreateCommand(v2, "req-dup", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall" });
        var first = await session2.SubmitAsync(dup);
        var calls = adapter2.CallCount;
        var second = await session2.SubmitAsync(dup);
        Assert.Equal(calls, adapter2.CallCount);
        Assert.True((bool)second["receipt"]!["accepted"]!);
        Assert.Equal(8, (int)PartyView(session2)!["cell"]!["x"]!);
        Assert.Equal(4, (int)PartyView(session2)!["cell"]!["y"]!);

        // stale baseRevision refuses, refreshes, keeps current cell
        var (_, session3) = WithFixture();
        await session3.OpenAsync(Ref("town"));
        var oldView = (JsonObject)session3.GetSnapshot()["view"]!;
        var stale = LocationContractCore.CreateCommand(oldView, "req-stale", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "inn" });
        await session3.SubmitAsync(LocationContractCore.CreateCommand(oldView, "req-move", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall" }));
        var beforeParty = (JsonObject)PartyView(session3)!["cell"]!.DeepClone();
        var result = await session3.SubmitAsync(stale);
        Assert.False((bool)result["receipt"]!["accepted"]!);
        Assert.Equal("stale_revision", Str(result["receipt"]!["code"]));
        Assert.Equal(beforeParty.ToJsonString(), PartyView(session3)!["cell"]!.ToJsonString());

        // read failure enters error, retry recovers
        var (adapter4, session4) = WithFixture();
        adapter4.SimulateReadFailureOnce();
        Assert.False(await session4.OpenAsync(Ref("town")));
        Assert.Equal("error", Str(session4.GetSnapshot()["state"]));
        Assert.Equal("read_failed", Str(session4.GetSnapshot()["issue"]!["code"]));
        Assert.True(await session4.OpenAsync(Ref("town")));
        Assert.Equal("exploring", Str(session4.GetSnapshot()["state"]));
    }

    [Fact]
    public async Task Interior_dungeon_busy_transport_invalid_command_and_invalid_view_behavior()
    {
        var (adapter, session) = WithFixture();
        await session.OpenAsync(Ref("interior"));
        var snap = session.GetSnapshot();
        Assert.Empty(snap["view"]!["capabilities"]!.AsArray());
        var calls = adapter.CallCount;
        var result = await session.SubmitAsync(LocationContractCore.CreateCommand((JsonObject)snap["view"]!, "req-interior", "leave"));
        Assert.Equal("unsupported_command", Str(result["receipt"]!["code"]));
        Assert.Equal(calls, adapter.CallCount);

        var (_, dungeon) = WithFixture();
        await dungeon.OpenAsync(Ref("dungeon"));
        var view = (JsonObject)dungeon.GetSnapshot()["view"]!;
        Assert.Equal(new[] { "walk-cell" }, view["capabilities"]!.AsArray().Select(n => Str(n)));
        var early = await dungeon.SubmitAsync(LocationContractCore.CreateCommand(view, "req-early-leave", "leave"));
        Assert.Equal("unsupported_command", Str(early["receipt"]!["code"]));
        var toExit = await dungeon.SubmitAsync(LocationContractCore.CreateCommand(view, "req-to-exit", "walk", new JsonObject { ["kind"] = "cell", ["x"] = 1, ["y"] = 1 }));
        Assert.True((bool)toExit["receipt"]!["accepted"]!);
        var moved = (JsonObject)dungeon.GetSnapshot()["view"]!;
        Assert.Equal(new[] { "walk-cell", "leave" }, moved["capabilities"]!.AsArray().Select(n => Str(n)));
        var left = await dungeon.SubmitAsync(LocationContractCore.CreateCommand(moved, "req-leave", "leave"));
        Assert.True((bool)left["receipt"]!["accepted"]!);
        Assert.True((bool)left["exited"]!);
        Assert.Equal("closed", Str(dungeon.GetSnapshot()["state"]));

        var (_, busySession) = WithFixture();
        await busySession.OpenAsync(Ref("town"));
        var viewB = (JsonObject)busySession.GetSnapshot()["view"]!;
        busySession.SetInteractive(false);
        var busy = await busySession.SubmitAsync(LocationContractCore.CreateCommand(viewB, "req-busy", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall" }));
        Assert.Equal("owner_busy", Str(busy["receipt"]!["code"]));
        busySession.SetInteractive(true);
        var ok = await busySession.SubmitAsync(LocationContractCore.CreateCommand(viewB, "req-ok", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall" }));
        Assert.True((bool)ok["receipt"]!["accepted"]!);

        // transport error keeps last good view, retry same requestId succeeds
        var adapterT = new FixtureAdapter();
        var seq = 0;
        var transport = new LocationSessionCore(adapterT, adapterT, () => $"req-{++seq}");
        await transport.OpenAsync(Ref("town"));
        var viewT = (JsonObject)transport.GetSnapshot()["view"]!;
        adapterT.FailNextSubmit = true;
        var cmd = LocationContractCore.CreateCommand(viewT, "req-retry", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall" });
        var failed = await transport.SubmitAsync(cmd);
        Assert.Equal("transport_error", Str(failed["receipt"]!["code"]));
        Assert.Equal("exploring", Str(transport.GetSnapshot()["state"]));
        Assert.True(JsonNode.DeepEquals(viewT, transport.GetSnapshot()["view"]));
        var retried = await transport.SubmitAsync(cmd);
        Assert.True((bool)retried["receipt"]!["accepted"]!);

        // unknown fields rejected
        var (_, extraSession) = WithFixture();
        await extraSession.OpenAsync(Ref("town"));
        var rawView = (JsonObject)extraSession.GetSnapshot()["view"]!;
        var extraTop = LocationContractCore.CreateCommand(rawView, "req-extra-top", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall" });
        extraTop["extra"] = true;
        Assert.Equal("invalid_command", Str((await extraSession.SubmitAsync(extraTop))["receipt"]!["code"]));
        var extraTarget = LocationContractCore.CreateCommand(rawView, "req-extra-target", "walk", new JsonObject { ["kind"] = "spot", ["spotId"] = "hall", ["extra"] = true });
        Assert.Equal("invalid_command", Str((await extraSession.SubmitAsync(extraTarget))["receipt"]!["code"]));

        // invalid view reported by port maps to invalid_view
        var adapterV = new FixtureAdapter { };
        var badRead = new BadViewReadPort(adapterV);
        var invalidSession = new LocationSessionCore(badRead, adapterV, () => "req-x");
        Assert.False(await invalidSession.OpenAsync(Ref("town")));
        Assert.Equal("error", Str(invalidSession.GetSnapshot()["state"]));
        Assert.Equal("invalid_view", Str(invalidSession.GetSnapshot()["issue"]!["code"]));
    }

    sealed class BadViewReadPort : ILocationReadPort
    {
        readonly FixtureAdapter _inner;
        public BadViewReadPort(FixtureAdapter inner) => _inner = inner;
        public async Task<JsonObject> ReadAsync(JsonObject reference)
        {
            var view = await _inner.ReadAsync(reference);
            ((JsonObject)view["grid"]!)["walkable"] = new JsonArray();
            return view;
        }
    }
}
