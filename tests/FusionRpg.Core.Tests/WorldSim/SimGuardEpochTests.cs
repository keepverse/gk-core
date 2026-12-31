using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-3b-2b-2a parity with snapshot <c>sim-compat.service.ts guardSimulationSettings</c>
/// and shared <c>ext/epoch.ts</c> WorldEpoch contracts plus <c>epoch.service.ts</c> pure
/// helpers (epochFromState, ledgerCursor, ledgerSinceFold). Golden vectors from snapshot TS
/// under Node 25. DB epoch/bond orchestration stays host/Data (D12).
/// </summary>
public class SimGuardEpochTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    static (string? Code, string? Field, string? Error, string Patch) Guard(
        string freshJson, string patchJson, bool @operator = false, bool openObligations = false)
    {
        var fresh = Obj(freshJson);
        var patch = Obj(patchJson);
        var result = SimCompat.GuardSimulationSettings(fresh, patch, @operator, () => openObligations);
        return (result?.Code, result?.Field, result?.Error, patch.ToJsonString());
    }

    const string S2 = "SIM2:{\"enabled\":true}";
    const string CheckpointError = "Finish pending actions and obligations or branch from the checkpoint before activation.";

    [Fact]
    public void Guard_view_only_rules_match_golden()
    {
        Assert.Equal(("view_only", "gameGrid"), Guard("{\"gameExtensions\":{\"GRID\":true}}", "{\"gameGrid\":[]}") is var g0 ? (g0.Code, g0.Field) : default);
        Assert.Equal(("view_only", "gameGridObserved"), Guard("{\"gameExtensions\":{\"GRID\":{\"enabled\":true}}}", "{\"gameGridObserved\":null}") is var g1 ? (g1.Code, g1.Field) : default);
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameGrid\":[]}"), Guard("{\"gameExtensions\":{\"GRID\":true}}", "{\"gameGrid\":[]}", true));
        Assert.Equal(("view_only", "gameDefeat"), Guard("{\"gameExtensions\":{\"DEFEAT\":true}}", "{\"gameDefeat\":{}}") is var g3 ? (g3.Code, g3.Field) : default);
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameSim\":{\"seed\":1}}"), Guard("{}", "{\"gameSim\":{\"seed\":1}}"));
        Assert.Equal(("view_only", "gameSim"), Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameSim\":{\"seed\":1}}") is var g5 ? (g5.Code, g5.Field) : default);
        Assert.Equal(("view_only", "gameLifecycleReceipt"), Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"P1\":true,\"SITUATION\":true,\"OPEN_WORLD\":true}}",
            "{\"gameDeath\":1,\"gameLifecycleReceipt\":{},\"gameSituation\":{},\"gameTransitStop\":{},\"gameSim\":{},\"gameAnswer\":{},\"gameRefusal\":{}}") is var g6 ? (g6.Code, g6.Field) : default);
        Assert.Equal("view_only", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameSituation\":{}}").Code);
        Assert.Equal("view_only", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameTransitStop\":{}}").Code);
        Assert.Equal("view_only", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameAnswer\":{}}").Code);
        Assert.Equal("view_only", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameRefusal\":{}}").Code);
        Assert.Equal("view_only", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameDead\":true}").Code);
        Assert.Equal(("view_only", "gameGrid"), Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"GRID\":true}}", "{\"gameGrid\":[]}") is var g11 ? (g11.Code, g11.Field) : default);
    }

    [Fact]
    public void Guard_versions_and_extension_mutation_match_golden()
    {
        Assert.Equal("unsupported_version", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameSim\":{\"version\":2}}", "{}").Code);
        Assert.Equal("unsupported_version", Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameEconomy\":{\"version\":2}}").Code);

        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"GRID\":true},\"gameSim\":{\"seed\":3,\"revision\":9,\"swipeRevision\":1}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameSim\":{\"seed\":3,\"revision\":9}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"GRID\":true}}"));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameSim\":{\"seed\":3},\"gameOverlays\":[]}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}"));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true,\"config\":{\"deep\":false}},\"MODE\":true,\"SANDBOX\":true},\"gameSim\":{\"seed\":3,\"swipeRevision\":5}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameSim\":{\"seed\":3,\"swipeRevision\":4},\"gameOverlays\":[{\"id\":\"o\"}],\"MODE\":{\"enabled\":true},\"SANDBOX\":true}",
                "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true,\"config\":{\"deep\":false}},\"MODE\":true,\"SANDBOX\":true}}"));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"A3\":{\"enabled\":false}}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"OPEN_WORLD\":true,\"A3\":true},\"gameEconomy\":{\"transfers\":[{\"status\":\"done\"}]}}",
                "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"A3\":{\"enabled\":false}}}"));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameSituation\":null,\"gameTransitStop\":null,\"gameDead\":0}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}"));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"GRID\":true},\"gameSim\":{\"seed\":3,\"swipeRevision\":1}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"gameSim\":{\"seed\":3}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"GRID\":true}}", true));
    }

    [Fact]
    public void Guard_checkpoint_required_switches_match_golden()
    {
        string? Ck(string fresh, string patch, bool open = false) => Guard(fresh, patch, false, open).Code;

        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":{\"enabled\":true}},\"gameSituation\":{\"kind\":\"x\"},\"gameOverlays\":[]}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":{\"enabled\":false}}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"DEFEAT\":true},\"gameDead\":true}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"OPEN_WORLD\":true,\"A3\":true},\"gameEconomy\":{\"transfers\":[{\"status\":\"done\"},{\"status\":\"in_transit\"}]}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"OPEN_WORLD\":{\"enabled\":false}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"OPEN_WORLD\":{\"enabled\":true},\"F1\":true},\"gameTransitStop\":{\"at\":1}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"OPEN_WORLD\":{\"enabled\":true}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":true},\"gameSim\":{\"seed\":3}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true}},\"S2\":{\"enabled\":false}}", true));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":false}},\"gameSim\":{\"seed\":3,\"swipeRevision\":1}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":true},\"gameSim\":{\"seed\":3}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":false}}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true,\"config\":{}},\"S2\":true},\"gameSim\":{\"seed\":3}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true,\"config\":{}}}}", true));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":true,\"SANDBOX\":true},\"gameSim\":{\"seed\":3},\"gameOverlays\":[{\"id\":\"o\"}]}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"SANDBOX\":true}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":true,\"SANDBOX\":true},\"gameSim\":{\"seed\":3},\"gameOverlays\":[{\"id\":\"o\"}]}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":true}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":true,\"SANDBOX\":true,\"F1\":true},\"gameSim\":{\"seed\":3},\"gameOverlays\":[{\"id\":\"o\"}]}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":true,\"SANDBOX\":true,\"F1\":{\"enabled\":false}}}"));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"SANDBOX\":true},\"gameSim\":{\"seed\":3,\"swipeRevision\":1}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":true,\"SANDBOX\":true},\"gameSim\":{\"seed\":3},\"gameOverlays\":[]}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"SANDBOX\":true}}"));
        Assert.Equal("checkpoint_required", Ck("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":true}},\"gameSim\":{\"seed\":3}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":true,\"config\":{\"deep\":false}}}}", true));
        Assert.Equal((null, (string?)null, (string?)null, "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":true,\"config\":{\"deep\":false}}},\"gameSim\":{\"seed\":3,\"swipeRevision\":1}}"),
            Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":true}},\"gameSim\":{\"seed\":3}}", "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"S2\":{\"enabled\":true,\"config\":{\"deep\":false}}}}"));

        var ck = Guard("{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":{\"enabled\":true}},\"gameSituation\":{\"kind\":\"x\"},\"gameOverlays\":[]}",
            "{\"gameExtensions\":{\"SIM2\":{\"enabled\":true},\"MODE\":{\"enabled\":false}}}");
        Assert.Equal(CheckpointError, ck.Error);
    }

    [Fact]
    public void World_epoch_creation_and_digest_match_golden()
    {
        Assert.Equal("experience:marinara-engine.epoch", EpochCore.EpochGameType);
        Assert.Equal((1.0, 2.0), (EpochCore.EpochSchemaVersion, EpochCore.SeedVersion));

        Assert.Equal(new double[] { 4, 4, 5, 5, 6, 4, 4, 4 }, new double[] { 0, 1439, 1440, 2000, 3440, -5, double.NaN, double.PositiveInfinity }
            .Select(m => EpochCore.WorldDay(5, 2000, m)).ToArray());
        Assert.Equal(new[] { 0.0, 2.0 }, new[] { EpochCore.WorldDay(0, double.NaN, 500), EpochCore.WorldDay(2, -10, 500) }.ToArray());

        var c1 = EpochCore.CreateWorldEpoch(3.2, 100.7, -42.9, Obj("{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}"), "r1");
        Assert.Equal((3.0, 101.0, 42.0, "r1", "epoch:1b93fd23:3c52022d"), (c1.FromDay, c1.FromMinute, c1.Seed, c1.ReceiptId, c1.Digest));
        Assert.Equal("{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}", c1.Compact.ToJsonString());

        var c2 = EpochCore.CreateWorldEpoch(-5, -10, 4294967295, Obj("{\"present\":{\"day\":0}}"), "r2");
        Assert.Equal((0.0, 0.0, 4294967295.0, "epoch:48acb4e3:12e54e76"), (c2.FromDay, c2.FromMinute, c2.Seed, c2.Digest));
        var c3 = EpochCore.CreateWorldEpoch(0, 0, 4294967303, new JsonObject(), "r3");
        Assert.Equal((7.0, "epoch:34fccc82:3ff9b36c"), (c3.Seed, c3.Digest));
        var c4 = EpochCore.CreateWorldEpoch(double.NaN, 10, double.PositiveInfinity, Obj("{\"present\":{\"day\":1}}"), "r4");
        Assert.True(double.IsNaN(c4.FromDay));
        Assert.Equal((10.0, 0.0, "epoch:be971f0:db568759"), (c4.FromMinute, c4.Seed, c4.Digest));

        Assert.Equal("epoch:1b93fd23:3c52022d", EpochCore.EpochDigest(3.2, 100.7, 42, Obj("{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}"), "r1"));
    }

    [Fact]
    public void World_epoch_reader_is_strict_match_golden()
    {
        var c1 = EpochCore.CreateWorldEpoch(3.2, 100.7, -42.9, Obj("{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}"), "r1");
        var c1Json = "{\"fromDay\":3,\"fromMinute\":101,\"seed\":42,\"compact\":{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]},\"receiptId\":\"r1\",\"digest\":\"epoch:1b93fd23:3c52022d\"}";

        Assert.Equal("missing", EpochCore.ReadWorldEpochNode(null).Code);
        Assert.Equal("missing", EpochCore.ReadWorldEpochJson(null).Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochNode(JsonValue.Create("")).Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochNode(JsonValue.Create("{bad")).Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochNode(new JsonArray()).Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochNode(JsonValue.Create("x")).Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochJson("{}").Code);

        var parsed = EpochCore.ReadWorldEpochJson(c1Json);
        Assert.True(parsed.Ok);
        Assert.Equal((3.0, 101.0, 42.0, "r1", "epoch:1b93fd23:3c52022d"), (parsed.Epoch!.FromDay, parsed.Epoch.FromMinute, parsed.Epoch.Seed, parsed.Epoch.ReceiptId, parsed.Epoch.Digest));
        Assert.Equal("{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}", parsed.Epoch.Compact.ToJsonString());
        Assert.Empty(parsed.Epoch.Extra!);

        var withExtra = EpochCore.ReadWorldEpochJson("{\"fromDay\":3,\"fromMinute\":101,\"seed\":42,\"compact\":{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]},\"receiptId\":\"r1\",\"digest\":\"epoch:1b93fd23:3c52022d\",\"extra\":1}");
        Assert.True(withExtra.Ok);
        Assert.Equal(1, withExtra.Epoch!.Extra!["extra"]!.GetValue<int>());

        // String node containing JSON is parsed once (snapshot behavior).
        var fromStringNode = EpochCore.ReadWorldEpochNode(JsonValue.Create(c1Json));
        Assert.True(fromStringNode.Ok);

        foreach (var mutation in new[]
        {
            "\"fromDay\":1.5", "\"fromMinute\":-1", "\"receiptId\":\"\"", "\"digest\":\"\"",
            "\"compact\":null", "\"compact\":[]", "\"compact\":{\"present\":null}", "\"compact\":{\"present\":\"x\"}",
        })
        {
            var json = c1Json
                .Replace("\"fromDay\":3", mutation.StartsWith("\"fromDay\"") ? mutation : "\"fromDay\":3")
                .Replace("\"fromMinute\":101", mutation.StartsWith("\"fromMinute\"") ? mutation : "\"fromMinute\":101")
                .Replace("\"receiptId\":\"r1\"", mutation.StartsWith("\"receiptId\"") ? mutation : "\"receiptId\":\"r1\"")
                .Replace("\"digest\":\"epoch:1b93fd23:3c52022d\"", mutation.StartsWith("\"digest\"") ? mutation : "\"digest\":\"epoch:1b93fd23:3c52022d\"")
                .Replace("\"compact\":{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}", mutation.StartsWith("\"compact\"") ? mutation : "\"compact\":{\"present\":{\"day\":3,\"foo\":\"x\"},\"ledger\":[]}");
            Assert.Equal("malformed", EpochCore.ReadWorldEpochJson(json).Code);
        }
        Assert.Equal("malformed", EpochCore.ReadWorldEpochJson("{\"fromDay\":-1,\"fromMinute\":101,\"seed\":42,\"compact\":{\"present\":{\"day\":3}},\"receiptId\":\"r1\",\"digest\":\"x\"}").Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochJson("{\"fromDay\":3,\"fromMinute\":101,\"seed\":-1,\"compact\":{\"present\":{\"day\":3}},\"receiptId\":\"r1\",\"digest\":\"x\"}").Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochJson("{\"fromDay\":3,\"fromMinute\":101,\"seed\":4294967296,\"compact\":{\"present\":{\"day\":3}},\"receiptId\":\"r1\",\"digest\":\"x\"}").Code);
        Assert.Equal("malformed", EpochCore.ReadWorldEpochJson("{\"fromDay\":3,\"fromMinute\":101,\"seed\":1.5,\"compact\":{\"present\":{\"day\":3}},\"receiptId\":\"r1\",\"digest\":\"x\"}").Code);
        Assert.Equal("digest_mismatch", EpochCore.ReadWorldEpochJson(c1Json.Replace("epoch:1b93fd23:3c52022d", "bad")).Code);
    }

    [Fact]
    public void Ledger_cursor_since_fold_and_epoch_from_state_match_golden()
    {
        var entries = ObjArr("[{\"id\":2,\"b\":{\"z\":1,\"a\":2}},{\"id\":1,\"arr\":[3,null]},{\"id\":3}]");
        var cursorAll = EpochCore.Cursor(entries);
        Assert.Equal((3.0, "473f734d6626ca98b74b1204ff5db692f5124ee5389b3ddff2e3d8f4b031784d"), (cursorAll.Count, cursorAll.Digest));
        var cursor0 = EpochCore.Cursor(new JsonArray());
        Assert.Equal((0.0, "4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945"), (cursor0.Count, cursor0.Digest));
        var two = new JsonArray { JsonNode.Parse("{\"id\":2,\"b\":{\"z\":1,\"a\":2}}"), JsonNode.Parse("{\"id\":1,\"arr\":[3,null]}") };
        var cursor2 = EpochCore.Cursor(two);
        Assert.Equal((2.0, "c64926ec5d5484f3a1a3aab27cc351ed49b4b600a0dc71c631e323373a019ed0"), (cursor2.Count, cursor2.Digest));

        var compactBase = Obj("{\"present\":{\"day\":5},\"ledger\":[1]}");
        WorldEpoch Mk(JsonNode compact) => new(5, 0, 1, compact, "r", "d");
        Assert.Equal(entries.ToJsonString(), EpochCore.LedgerSinceFold(null, entries).ToJsonString());
        Assert.Equal(entries.ToJsonString(), EpochCore.LedgerSinceFold(Mk(compactBase), entries).ToJsonString());

        var since2 = EpochCore.LedgerSinceFold(Mk(Obj("{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":{\"count\":2,\"digest\":\"c64926ec5d5484f3a1a3aab27cc351ed49b4b600a0dc71c631e323373a019ed0\"}}")), entries);
        Assert.Equal("[{\"from\":{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":{\"count\":2,\"digest\":\"c64926ec5d5484f3a1a3aab27cc351ed49b4b600a0dc71c631e323373a019ed0\"}}},{\"id\":3}]", since2.ToJsonString());

        var since0 = EpochCore.LedgerSinceFold(Mk(Obj("{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":{\"count\":0,\"digest\":\"4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945\"}}")), entries);
        Assert.Equal("[{\"from\":{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":{\"count\":0,\"digest\":\"4f53cda18c2baa0c0354bb5f9a3ecbe5ed12ab4d8e11ba873c2f11161202b945\"}}},{\"id\":2,\"b\":{\"z\":1,\"a\":2}},{\"id\":1,\"arr\":[3,null]},{\"id\":3}]", since0.ToJsonString());

        foreach (var badCursor in new[]
        {
            "{\"count\":-1,\"digest\":\"" + cursor0.Digest + "\"}",
            "{\"count\":1.5,\"digest\":\"" + cursor0.Digest + "\"}",
            "{\"count\":4,\"digest\":\"" + cursor2.Digest + "\"}",
            "{\"count\":2,\"digest\":\"bad\"}",
        })
        {
            var ex = Assert.Throws<GameRouteException>(() =>
                EpochCore.LedgerSinceFold(Mk(Obj("{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":" + badCursor + "}")), entries));
            Assert.Equal(409, ex.StatusCode);
            Assert.Equal("World sources changed. Restore the checkpoint before the skip.", ex.Message);
        }
        var sinceAll = EpochCore.LedgerSinceFold(Mk(Obj("{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":{\"count\":3,\"digest\":\"" + cursorAll.Digest + "\"}}")), entries);
        Assert.Equal("[{\"from\":{\"present\":{\"day\":5},\"ledger\":[1],\"skipCursor\":{\"count\":3,\"digest\":\"" + cursorAll.Digest + "\"}}}]", sinceAll.ToJsonString());

        Assert.Null(EpochCore.EpochFromState(Obj("{\"sim\":null}")));
        var e1 = EpochCore.EpochFromState(Obj("{\"sim\":{\"appliedMinute\":150,\"seed\":9,\"serial\":4}}"))!;
        Assert.Equal((0.0, 150.0, 9.0, "rc:epoch:4", "epoch:652adaff:12e54e76"), (e1.FromDay, e1.FromMinute, e1.Seed, e1.ReceiptId, e1.Digest));
        Assert.Equal("{\"present\":{\"day\":0}}", e1.Compact.ToJsonString());

        var e2 = EpochCore.EpochFromState(Obj("{\"sim\":{\"appliedMinute\":1440,\"seed\":9,\"serial\":4}}"), Obj("{\"present\":{\"day\":3.9,\"x\":1}}"))!;
        Assert.Equal((3.0, 1440.0, 9.0, "rc:epoch:4", "epoch:f4be2745:35e091cd"), (e2.FromDay, e2.FromMinute, e2.Seed, e2.ReceiptId, e2.Digest));
        Assert.Equal("{\"present\":{\"day\":3.9,\"x\":1}}", e2.Compact.ToJsonString());

        var e3 = EpochCore.EpochFromState(Obj("{\"sim\":{\"appliedMinute\":-20,\"seed\":-7.8,\"serial\":9}}"), Obj("{\"present\":{\"day\":\"x\"}}"))!;
        Assert.Equal((0.0, 0.0, 7.0, "rc:epoch:9", "epoch:d016477d:89f63bd3"), (e3.FromDay, e3.FromMinute, e3.Seed, e3.ReceiptId, e3.Digest));
    }

    static JsonArray ObjArr(string json) => JsonNode.Parse(json)!.AsArray();
}
