using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.4-2 parity with snapshot <c>shared/features/ext/warehouse.ts</c> and
/// <c>upkeep-schedule.ts</c> plus shared bag/coin helpers. Golden vectors from snapshot
/// TS under Node 25. Cycle memoization folded periods run on JSON accounts/inventory.
/// </summary>
public class WarehouseUpkeepTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonArray Arr(string json) => JsonNode.Parse(json)!.AsArray();

    static string TransferJson(TransferStackResult r)
    {
        if (!r.Ok) return new JsonObject { ["ok"] = false, ["code"] = r.Code }.ToJsonString();
        return new JsonObject
        {
            ["ok"] = true,
            ["stacks"] = JsonNode.Parse(r.Stacks!.ToJsonString()),
            ["record"] = JsonNode.Parse(r.Record!.ToJsonString()),
            ["alreadyApplied"] = r.AlreadyApplied,
        }.ToJsonString();
    }

    static string SettleJson(SettleTransferResult r)
    {
        if (!r.Ok) return new JsonObject { ["ok"] = false, ["code"] = r.Code }.ToJsonString();
        return new JsonObject
        {
            ["ok"] = true,
            ["records"] = JsonNode.Parse(r.Records!.ToJsonString()),
            ["record"] = JsonNode.Parse(r.Record!.ToJsonString()),
        }.ToJsonString();
    }

    static string FoldedJson(IReadOnlyList<PaidPeriodAccount> paid)
    {
        var array = new JsonArray();
        foreach (var entry in paid)
            array.Add(new JsonObject
            {
                ["id"] = entry.Account["id"] is null ? null : JsonNode.Parse(entry.Account["id"]!.ToJsonString()),
                ["paid"] = entry.Paid,
                ["fromParty"] = entry.FromParty,
            });
        return new JsonObject { ["ok"] = array }.ToJsonString();
    }

    static string RecJson(string extra = "")
    {
        var obj = Obj("{\"transferId\":\"t1\",\"fromHolder\":\"alice\",\"toHolder\":\"bob\",\"itemId\":\"coin:gp\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":2,\"atMinute\":100,\"status\":\"in_transit\"}");
        var clean = extra.TrimStart(',');
        if (clean.Length > 0)
            foreach (var pair in Obj("{" + clean + "}"))
                obj[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
        return obj.ToJsonString();
    }

    [Fact]
    public void Inventory_names_bag_keys_and_prefixes_match_snapshot()
    {
        Assert.Equal("warehouse:p1", WarehouseCore.WarehouseHolder("p1"));
        Assert.Equal("transfer:t 1", WarehouseCore.TransferHolder("t 1"));
        Assert.Equal(("warehouse:", "transfer:"), (WarehouseCore.WarehousePrefix, WarehouseCore.TransferHolderPrefix));
        Assert.Equal(new[]
        {
            "", "alice smith", "alice smith", "jose", "jose", "æon straße", "", "multiple spaces",
        }, new[] { "", "  Alice  Smith ", "ALICE-smith", "José", "JOSE\u0301", "Æon Straße", "!!!", "  multiple   spaces " }
            .Select(InventoryCore.GameInventoryBagKey).ToArray());
        var family = Arr("[{\"item\":\"coin:gp\",\"name\":\"Gold\",\"value\":10},{\"item\":\"coin:sp\",\"name\":\"Silver\",\"value\":1}]");
        var stacks = Arr("[{\"id\":\"s1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3,\"holder\":\"Alice\"},{\"id\":\"s2\",\"name\":\"Silver\",\"item\":\"coin:sp\",\"quantity\":10,\"holder\":\" alice \"},{\"id\":\"s3\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":2}]");
        Assert.Equal(40, InventoryCore.GameInventoryCoinWorth(stacks, "Alice", family));
        Assert.Equal(20, InventoryCore.GameInventoryCoinWorth(stacks, null, family));
        Assert.Equal(0, InventoryCore.GameInventoryCoinWorth(stacks, "Bob", family));
    }

    [Fact]
    public void Warehouse_transfer_duplicate_settle_ownership_match_golden()
    {
        var baseStacks = "[{\"id\":\"s0\",\"name\":\"Other\",\"item\":\"item:x\",\"quantity\":1},{\"id\":\"s1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":5,\"holder\":\"alice\",\"extra\":1},{\"id\":\"s2\",\"name\":\"Silver\",\"item\":\"coin:sp\",\"quantity\":4,\"holder\":\"alice\"}]";
        string Tr(string inputExtra, string stacksJson = "BASE")
        {
            var body = Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100}");
            if (inputExtra.Length > 0)
                foreach (var pair in Obj("{" + inputExtra + "}"))
                    body[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
            return TransferJson(WarehouseCore.TransferStack(Arr(stacksJson == "BASE" ? baseStacks : stacksJson), body));
        }
        string Body(string fields) => TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{" + fields + "}")));
        Assert.Equal("{\"ok\":false,\"code\":\"bad_quantity\"}", Body("\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":0,\"transferId\":\"t1\",\"atMinute\":100"));
        Assert.Equal("{\"ok\":false,\"code\":\"bad_quantity\"}", Body("\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":-1,\"transferId\":\"t1\",\"atMinute\":100"));
        Assert.Equal("{\"ok\":false,\"code\":\"bad_quantity\"}", Body("\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":1.5,\"transferId\":\"t1\",\"atMinute\":100"));
        Assert.Equal("{\"ok\":false,\"code\":\"bad_quantity\"}", Body("\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":\"2\",\"transferId\":\"t1\",\"atMinute\":100"));
        Assert.Equal("{\"ok\":false,\"code\":\"bad_quantity\"}", Body("\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":9007199254740992,\"transferId\":\"t1\",\"atMinute\":100"));
        Assert.Equal("{\"ok\":false,\"code\":\"unknown_stack\"}", Tr("\"stackId\":\"no\""));
        Assert.Equal("{\"ok\":false,\"code\":\"insufficient_quantity\"}", Tr("\"stackId\":\"s2\",\"quantity\":5"));
        Assert.Equal("{\"ok\":false,\"code\":\"unknown_stack\"}", Tr("", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":1,\"holder\":\"transfer:x\"}]"));
        Assert.Equal("{\"ok\":false,\"code\":\"unknown_stack\"}", Tr("", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":1},{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":1}]"));
        Assert.Equal("{\"ok\":false,\"code\":\"unknown_stack\"}", Tr("", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":0},{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":0}]"));

        Assert.Equal("{\"ok\":true,\"stacks\":[{\"id\":\"s0\",\"name\":\"Other\",\"item\":\"item:x\",\"quantity\":1},{\"id\":\"s2\",\"name\":\"Silver\",\"item\":\"coin:sp\",\"quantity\":4,\"holder\":\"alice\"},{\"id\":\"s1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3,\"holder\":\"alice\",\"extra\":1},{\"id\":\"s1:t:t1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":2,\"holder\":\"transfer:t1\",\"extra\":1}],\"record\":{\"transferId\":\"t1\",\"fromHolder\":\"alice\",\"toHolder\":\"bob\",\"itemId\":\"coin:gp\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1:t:t1\",\"initialStatus\":\"in_transit\",\"quantity\":2,\"atMinute\":100,\"status\":\"in_transit\"},\"alreadyApplied\":false}", Tr(""));
        Assert.Equal("{\"ok\":true,\"stacks\":[{\"id\":\"s0\",\"name\":\"Other\",\"item\":\"item:x\",\"quantity\":1},{\"id\":\"s2\",\"name\":\"Silver\",\"item\":\"coin:sp\",\"quantity\":4,\"holder\":\"alice\"},{\"id\":\"s1\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":5,\"holder\":\"bob\",\"extra\":1}],\"record\":{\"transferId\":\"t1\",\"fromHolder\":\"alice\",\"toHolder\":\"bob\",\"itemId\":\"coin:gp\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"delivered\",\"quantity\":5,\"atMinute\":100,\"status\":\"delivered\"},\"alreadyApplied\":false}",
            Tr("\"status\":\"delivered\",\"quantity\":5"));
        Assert.Equal("{\"ok\":true,\"stacks\":[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":3},{\"id\":\"s1:t:t1\",\"name\":\"Gold\",\"quantity\":2,\"holder\":\"transfer:t1\"}],\"record\":{\"transferId\":\"t1\",\"toHolder\":\"bob\",\"itemId\":\"s1\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1:t:t1\",\"initialStatus\":\"in_transit\",\"quantity\":2,\"atMinute\":100,\"status\":\"in_transit\"},\"alreadyApplied\":false}",
            Tr("", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":5}]"));
        Assert.Equal("{\"ok\":true,\"stacks\":[{\"id\":\"s2\",\"name\":\"x\",\"quantity\":1},{\"id\":\"s1\",\"name\":\"Bread\",\"quantity\":1},{\"id\":\"s1:t:t1\",\"name\":\"Bread\",\"quantity\":2,\"holder\":\"transfer:t1\"}],\"record\":{\"transferId\":\"t1\",\"toHolder\":\"bob\",\"itemId\":\"s1\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1:t:t1\",\"initialStatus\":\"in_transit\",\"quantity\":2,\"atMinute\":100,\"status\":\"in_transit\"},\"alreadyApplied\":false}",
            Tr("", "[{\"id\":\"s1\",\"name\":\"Bread\",\"quantity\":3},{\"id\":\"s2\",\"name\":\"x\",\"quantity\":1}]"));
        Assert.Equal("{\"ok\":true,\"stacks\":[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":2,\"holder\":\"transfer:t1\"}],\"record\":{\"transferId\":\"t1\",\"fromHolder\":\"alice\",\"toHolder\":\"bob\",\"itemId\":\"s1\",\"sourceStackId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":2,\"atMinute\":100,\"status\":\"in_transit\"},\"alreadyApplied\":false}",
            Tr("", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":2,\"holder\":\"alice\"}]"));
        Assert.Equal("{\"ok\":false,\"code\":\"duplicate_transfer\"}", Tr("", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":4},{\"id\":\"s1:t:t1\",\"name\":\"Gold\",\"quantity\":1}]"));
        Assert.Equal("{\"ok\":false,\"code\":\"insufficient_quantity\"}", Tr("\"quantity\":2", "[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":1}]"));
        Assert.Equal("{\"ok\":false,\"code\":\"duplicate_transfer\"}", Tr("\"status\":\"lost\""));

        var dupResults = new[]
        {
            TransferJson(WarehouseCore.TransferStack(Arr("[{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":5,\"holder\":\"alice\"},{\"id\":\"s1\",\"name\":\"Gold\",\"quantity\":1}]"), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson() + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"causeRef\":\"c\",\"records\":[" + RecJson() + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"causeRef\":\"c\",\"records\":[" + RecJson(",\"causeRef\":\"c\"") + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson(",\"causeRef\":\"c\"") + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson(",\"routeId\":\"r\"") + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"carol\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson() + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":3,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson() + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson(",\"sourceStackId\":\"other\",\"itemId\":\"s1\"") + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[{\"transferId\":\"t1\",\"fromHolder\":\"alice\",\"toHolder\":\"bob\",\"itemId\":\"s1\",\"cargoStackId\":\"s1\",\"initialStatus\":\"in_transit\",\"quantity\":2,\"atMinute\":100,\"status\":\"in_transit\"}]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson(",\"initialStatus\":\"delivered\",\"status\":\"delivered\"") + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr(baseStacks), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"status\":\"delivered\",\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson(",\"initialStatus\":\"in_transit\"") + "]}"))),
            TransferJson(WarehouseCore.TransferStack(Arr("[{\"id\":\"s9\",\"name\":\"Other\",\"quantity\":1}]"), Obj("{\"stackId\":\"s1\",\"toHolder\":\"bob\",\"quantity\":2,\"transferId\":\"t1\",\"atMinute\":100,\"records\":[" + RecJson() + "]}"))),
        };
        Assert.True(dupResults[0].Contains("\"alreadyApplied\":true"));
        Assert.Equal("{\"ok\":false,\"code\":\"duplicate_transfer\"}", dupResults[1]);
        Assert.True(dupResults[2].Contains("\"causeRef\":\"c\""));
        Assert.True(dupResults[3].Contains("\"causeRef\":\"c\""));
        for (var i = 4; i <= 7; i++) Assert.Equal("{\"ok\":false,\"code\":\"duplicate_transfer\"}", dupResults[i]);
        Assert.True(dupResults[8].Contains("\"alreadyApplied\":true"));
        Assert.Equal("{\"ok\":false,\"code\":\"duplicate_transfer\"}", dupResults[9]);
        Assert.Equal("{\"ok\":false,\"code\":\"duplicate_transfer\"}", dupResults[10]);
        Assert.True(dupResults[11].Contains("\"alreadyApplied\":true"));

        string SettleJsonResult(string records, string id, string status) => SettleJson(WarehouseCore.SettleTransfer(Arr(records), id, status));
        Assert.Equal("{\"ok\":false,\"code\":\"unknown_transfer\"}", SettleJsonResult("[" + RecJson() + "]", "no", "delivered"));
        var settle1 = SettleJsonResult("[" + RecJson() + "," + RecJson().Replace("\"t1\"", "\"t2\"").Replace("\"status\":\"in_transit\"", "\"status\":\"delivered\"") + "]", "t1", "delivered");
        Assert.StartsWith("{\"ok\":true,\"records\":[", settle1);
        Assert.Contains("\"record\":{\"transferId\":\"t1\"", settle1);
        Assert.Equal("{\"ok\":false,\"code\":\"already_settled\"}", SettleJsonResult("[" + RecJson(",\"status\":\"delivered\",\"initialStatus\":\"delivered\"") + "]", "t1", "lost"));
        Assert.StartsWith("{\"ok\":true,", SettleJsonResult("[" + RecJson(",\"status\":\"delivered\"") + "]", "t1", "delivered"));
        Assert.Equal("{\"ok\":false,\"code\":\"already_settled\"}", SettleJsonResult("[" + RecJson().Replace("\"status\":\"in_transit\"", "\"status\":\"lost\"") + "]", "t1", "delivered"));

        var sumStacks = Arr("[{\"id\":\"a\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3,\"holder\":\"bag\"},{\"id\":\"b\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":2,\"holder\":\"train\"},{\"id\":\"c\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":4},{\"id\":\"d\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":0,\"holder\":\"buyer\"},{\"id\":\"e\",\"name\":\"Silver\",\"item\":\"coin:sp\",\"quantity\":9,\"holder\":\"bag\"},{\"id\":\"f\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":1,\"holder\":\"Pc\"},{\"id\":\"g\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":5,\"holder\":\"counter\"}]");
        Assert.Equal("{\"bag\":7,\"train\":2,\"counter\":5,\"buyer\":0}", WarehouseCore.OwnershipSummary(sumStacks, "Gold", Arr("[\"bag\",\"train\",\"counter\",\"buyer\"]")).ToJsonString());
        Assert.Equal("{\"train\":2,\"bag\":7}", WarehouseCore.OwnershipSummary(sumStacks, "Gold", Arr("[\"train\",\"bag\"]")).ToJsonString());
        Assert.Equal("{\"\":1,\"bag\":2}", WarehouseCore.OwnershipSummary(Arr("[{\"id\":\"x\",\"name\":\"Gold\",\"quantity\":2},{\"id\":\"y\",\"name\":\"Gold\",\"quantity\":1,\"holder\":\"\"}]"), "Gold", Arr("[\"\",\"bag\"]")).ToJsonString());
        Assert.Equal("{\"bag\":0}", WarehouseCore.OwnershipSummary(sumStacks, "gold", Arr("[\"bag\"]")).ToJsonString());
        Assert.Equal("{\"pc\":0,\"train\":2}", WarehouseCore.OwnershipSummary(sumStacks, "Gold", Arr("[\"pc\",\"train\",\"train\"]")).ToJsonString());
    }

    [Fact]
    public void Upkeep_due_windows_and_folded_periods_match_golden()
    {
        (double, double, double) Due(JsonObject account, double from, double to) { var r = UpkeepScheduleCore.DueWindow(account, from, to); return (r.First, r.Period, r.Count); }
        JsonObject Acc(string extra) => Obj("{\"periodMinutes\":1440,\"anchorMinute\":0," + (extra.Length > 0 ? extra : "\"x\":1") + "}");
        Assert.Equal((1440.0, 1440.0, 3.0), Due(Acc(""), 0, 1440 * 3));
        Assert.Equal((1440.0, 1440.0, 2.0), Due(Obj("{\"periodMinutes\":0,\"anchorMinute\":0}"), 0, 2880));
        Assert.Equal((31.0, 1.0, 470.0), Due(Obj("{\"periodMinutes\":-50,\"anchorMinute\":30}"), 10, 500));
        Assert.Equal((180.0, 90.0, 3.0), Due(Obj("{\"periodMinutes\":90.4,\"anchorMinute\":0.4}"), 100, 400));
        Assert.Equal((450.0, 100.0, 6.0), Due(Obj("{\"periodMinutes\":100,\"anchorMinute\":50,\"lastSettledMinute\":400}"), 0, 1000));
        Assert.Equal((450.0, 100.0, 1.0), Due(Obj("{\"periodMinutes\":100,\"anchorMinute\":50,\"lastSettledMinute\":0}"), 400, 500));
        Assert.Equal((150.0, 100.0, 0.0), Due(Obj("{\"periodMinutes\":100,\"anchorMinute\":50}"), 0, 40));
        Assert.Equal((200.0, 100.0, 0.0), Due(Obj("{\"periodMinutes\":100,\"anchorMinute\":0,\"lastSettledMinute\":null}"), 100, 150));
        Assert.Equal((100.0, 100.0, 0.0), Due(Obj("{\"periodMinutes\":100,\"anchorMinute\":0}"), -200, 50));

        JsonArray Fam() => Arr("[{\"item\":\"coin:gp\",\"name\":\"Gold\",\"value\":10},{\"item\":\"coin:sp\",\"name\":\"Silver\",\"value\":1}]");
        JsonObject Merge(string baseJson, string extra = "")
        {
            var obj = Obj(baseJson);
            if (extra.Length > 0)
                foreach (var pair in Obj("{" + extra + "}"))
                    obj[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
            return obj;
        }
        JsonObject Flow(string accountExtra = "", string flowExtra = "")
        {
            var account = Merge("{\"id\":\"a\",\"ownerId\":\"party\",\"kind\":\"rent\",\"currency\":\"gold\",\"family\":[{\"item\":\"coin:gp\",\"name\":\"Gold\",\"value\":10},{\"item\":\"coin:sp\",\"name\":\"Silver\",\"value\":1}],\"amountMinor\":100,\"periodMinutes\":100,\"anchorMinute\":0,\"payeeId\":\"npc\",\"autoPay\":true}", accountExtra);
            var flow = new JsonObject
            {
                ["account"] = JsonNode.Parse(account.ToJsonString()),
                ["family"] = Fam(),
                ["income"] = false,
            };
            if (flowExtra.Length > 0)
                foreach (var pair in Obj("{" + flowExtra + "}"))
                    flow[pair.Key] = pair.Value is null ? null : JsonNode.Parse(pair.Value.ToJsonString());
            return flow;
        }
        string Fp(params JsonObject[] flows) => FoldedJson(UpkeepScheduleCore.FoldedPaidPeriods(new JsonArray(flows.Select(f => (JsonNode)JsonNode.Parse(f.ToJsonString())).ToArray()), new JsonArray(), 0, 1000));
        string FpInv(string inventory, params JsonObject[] flows) => FoldedJson(UpkeepScheduleCore.FoldedPaidPeriods(new JsonArray(flows.Select(f => (JsonNode)JsonNode.Parse(f.ToJsonString())).ToArray()), Arr(inventory), 0, 1000));

        Assert.Equal("{\"ok\":[]}", Fp());
        Assert.Equal("{\"ok\":[]}", Fp(Flow("\"autoPay\":false")));
        Assert.Equal("{\"ok\":[]}", Fp(Flow("", "\"family\":[]")));
        Assert.Equal("{\"ok\":[]}", Fp(Flow("\"amountMinor\":0")));
        Assert.Equal("{\"ok\":[]}", Fp(Flow("\"amountMinor\":-50")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":10,\"fromParty\":0}]}", Fp(Flow("", "\"income\":true")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":0,\"fromParty\":0}]}", FpInv("[{\"id\":\"p\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":3}]", Flow("\"lastSettledMinute\":0")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":0,\"fromParty\":0}]}", FpInv("[{\"id\":\"p\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":1},{\"id\":\"a\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":2,\"holder\":\"ALICE\"}]", Flow("\"holder\":\"alice\",\"lastSettledMinute\":0")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":1,\"fromParty\":0},{\"id\":\"b\",\"paid\":0,\"fromParty\":0},{\"id\":\"c\",\"paid\":0,\"fromParty\":0}]}",
            FpInv("[{\"id\":\"p\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":7}]", Flow("\"amountMinor\":50,\"lastSettledMinute\":0"), Flow("\"id\":\"b\",\"periodMinutes\":150,\"amountMinor\":30,\"lastSettledMinute\":0"), Flow("\"id\":\"c\",\"periodMinutes\":200,\"amountMinor\":80,\"income\":true,\"lastSettledMinute\":0")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":0,\"fromParty\":0}]}", FpInv("[{\"id\":\"p\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":9}]", Flow("\"amountMinor\":1000000000000,\"periodMinutes\":1,\"lastSettledMinute\":0")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":4,\"fromParty\":0}]}", FpInv("[{\"id\":\"p\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":9}]", Flow("\"periodMinutes\":10,\"amountMinor\":20,\"lastSettledMinute\":0")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":0,\"fromParty\":0},{\"id\":\"b\",\"paid\":0,\"fromParty\":0}]}",
            FpInv("[{\"id\":\"b\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":1,\"holder\":\"bob\"},{\"id\":\"p\",\"name\":\"Gold\",\"item\":\"coin:gp\",\"quantity\":2}]",
                Flow("\"holder\":\"bob\",\"lastSettledMinute\":0"), Flow("\"id\":\"b\",\"ownerId\":\"party\",\"lastSettledMinute\":0")));
        Assert.Equal("{\"ok\":[{\"id\":\"a\",\"paid\":10,\"fromParty\":0}]}", FpInv("[{\"id\":\"sp\",\"name\":\"Silver\",\"item\":\"coin:sp\",\"quantity\":1500}]", Flow("\"lastSettledMinute\":0")));

        var bad = Flow("\"amountMinor\":10000000000000,\"periodMinutes\":1,\"lastSettledMinute\":0");
        var ex = Assert.Throws<GameRouteException>(() => UpkeepScheduleCore.FoldedPaidPeriods(new JsonArray(bad), new JsonArray(), 0, 1000));
        Assert.Equal(409, ex.StatusCode);
        Assert.Equal("Unsafe combined account balance", ex.Message);
    }
}
