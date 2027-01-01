using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

/// <summary>
/// W10 T10.3a parity with snapshot carried-money and checkpoint carried-money
/// pure helpers. Golden vectors from snapshot TS under Node 25.
/// </summary>
public class CarriedMoneyTests
{
    static readonly string VnExpected = "[true,true,true,true,true,true,true,true,false,false,false,false,false,false,false,false]";
    static readonly string VnMetaExpected = "[true,true,false,true,true,false,true,true]";
    static readonly string ReadUnitsExpected = "[[],[],[],[],[\"12 đồng\",\"Xu\",\"Đồng xu\",\"đồng\"],[]]";
    static readonly string CarryExpected = "[{\"a\":1,\"gameCarriedMoney\":[\"đồng\"]},{\"a\":1},{\"a\":1,\"gameCarriedMoney\":null}]";
    static readonly string AttachExpected = "[null,{\"a\":1},{\"a\":1},{\"entries\":[1],\"__forkCarriedMoney\":{\"version\":1,\"value\":[\"đồng\"]}},{\"__forkCarriedMoney\":{\"version\":1,\"value\":null}},null]";
    static readonly string RestoreExpected = "[{},{},{},{},{\"gameCarriedMoney\":[\"đồng\"]},{\"gameCarriedMoney\":null},{},{},{}]";
    static JsonNode? J(string json) => JsonNode.Parse(json);
    static JsonObject O(string json) => JsonNode.Parse(json)!.AsObject();
    static JsonNode? Cl(JsonNode? n) => n is null ? null : JsonNode.Parse(n.ToJsonString());
    static bool Matches(string expected, JsonNode? actual) => JsonNode.Parse(expected)!.ToJsonString() == actual!.ToJsonString();
    static string Ser(JsonNode? n) => n is null ? "null" : n.ToJsonString();

    [Fact]
    public void Carried_money_and_checkpoint_sidecar_match_golden()
    {
        var langs = new JsonNode?[] { "vi", "VI", "vi-VN", " Vietnamese ", "viet", "tiếng Việt", "Tieng Viet", "vietnamese", "en", "en-US", "fr", "", "  ", null, 3, true };
        var vn = new JsonArray(langs.Select(v => (JsonNode?)JsonValue.Create(CarriedMoneyCore.IsVietnameseGameMeta(new JsonObject { ["gameLanguage"] = v }))).ToArray());
        Assert.True(Matches(VnExpected, vn), "vn: " + Ser(vn));

        var vnMetaJson = JsonNode.Parse("[{\"gameSetupConfig\":{\"language\":\"vi-VN\"},\"gameLanguage\":\"en\"},{\"gameSetupConfig\":null,\"gameLanguage\":\"vi\"},{\"gameSetupConfig\":{\"language\":\"en\"},\"language\":\"vi\"},{\"language\":\"tiếng Việt\"},{\"gameSetupConfig\":{\"language\":\"vi\"},\"gameLanguage\":\"en\"},{\"gameSetupConfig\":{\"language\":\"en\"},\"gameLanguage\":\"vi\"},{\"gameSetupConfig\":\"bad\",\"gameLanguage\":\"vietnamese\"},{\"gameSetupConfig\":{\"language\":null},\"gameLanguage\":\"vi\"}]").AsArray();
        var vnMeta = new JsonArray(vnMetaJson.OfType<JsonObject>().Select(m => (JsonNode?)JsonValue.Create(CarriedMoneyCore.IsVietnameseGameMeta(m))).ToArray());
        Assert.True(Matches(VnMetaExpected, vnMeta), "vnMeta: " + Ser(vnMeta));

        var readUnitsInputs = new JsonNode?[]
        {
            null, J("null"), new JsonObject(), O("{\"gameCarriedMoney\":\"x\"}"),
            O("{\"gameCarriedMoney\":[\" 12 đồng \",\"Xu\",\"xu\",\"\",\"  \",3,null,\"XU\",\"Đồng xu\",\"đồng\"]}"),
            O("{\"gameCarriedMoney\":[]}"),
        };
        var readUnits = new JsonArray(readUnitsInputs.Select(m => (JsonNode?)CarriedMoneyCore.ReadCarriedMoneyUnits(m as JsonObject)).ToArray());
        Assert.True(Matches(ReadUnitsExpected, readUnits), "readUnits: " + Ser(readUnits));

        var carry = new JsonArray(
            CarriedMoneyCore.CarryForkSessionMetadata(O("{\"gameCarriedMoney\":[\"đồng\"],\"keep\":1}"), O("{\"a\":1}")),
            CarriedMoneyCore.CarryForkSessionMetadata(O("{\"keep\":1}"), O("{\"a\":1}")),
            CarriedMoneyCore.CarryForkSessionMetadata(O("{\"gameCarriedMoney\":null}"), O("{\"a\":1}")));
        Assert.True(Matches(CarryExpected, carry), "carry: " + Ser(carry));

        var attach = new JsonArray(
            CarriedMoneyCore.AttachCheckpointCarriedMoney(null, null),
            CarriedMoneyCore.AttachCheckpointCarriedMoney(O("{\"a\":1}"), null),
            CarriedMoneyCore.AttachCheckpointCarriedMoney(O("{\"a\":1}"), new JsonObject()),
            CarriedMoneyCore.AttachCheckpointCarriedMoney(O("{\"entries\":[1]}"), O("{\"gameCarriedMoney\":[\"đồng\"]}")),
            CarriedMoneyCore.AttachCheckpointCarriedMoney(new JsonObject(), O("{\"gameCarriedMoney\":null}")),
            CarriedMoneyCore.AttachCheckpointCarriedMoney(null, O("{\"gameCarriedMoney\":[]}")));
        Assert.True(Matches(AttachExpected, attach), "attach: " + Ser(attach));

        var restore = new JsonArray(
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(null, O("{\"x\":1}")),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(null, O("{\"x\":1}")),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(new JsonObject(), O("{\"x\":1}")),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(O("{\"__forkCarriedMoney\":null}"), new JsonObject()),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(O("{\"__forkCarriedMoney\":{\"version\":1,\"value\":[\"đồng\"]}}"), new JsonObject()),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(O("{\"__forkCarriedMoney\":{\"version\":1,\"value\":null}}"), new JsonObject()),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(O("{\"__forkCarriedMoney\":{\"version\":2,\"value\":[\"x\"]}}"), new JsonObject()),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(O("{\"__forkCarriedMoney\":{\"version\":\"1\",\"value\":[\"x\"]}}"), new JsonObject()),
            CarriedMoneyCore.CheckpointCarriedMoneyRestorePatch(O("{\"__forkCarriedMoney\":[]}"), new JsonObject()));
        Assert.True(Matches(RestoreExpected, restore), "restore: " + Ser(restore));
    }
}
