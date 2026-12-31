using System.Text.Json.Nodes;
using FusionRpg.Data.Kernel;
using Xunit;

namespace FusionRpg.Data.Tests.Kernel;

/// <summary>
/// Parity with blueprint `canonical.test.ts`. Two blueprint behaviours are
/// platform deviations by construction (recorded in the W2 inventory §3):
/// JS `toJSON` hooks and shared/cyclic references cannot be expressed in a
/// `JsonNode` tree, so they are not re-tested here; key sorting, number
/// normalization, and hash stability are asserted exactly.
/// </summary>
public class CanonicalJsonTests
{
    static JsonNode? Parse(string json) => JsonNode.Parse(json);

    [Fact]
    public void CanonicalJson_sorts_keys_and_produces_stable_hashes()
    {
        Assert.Equal("{\"a\":2,\"b\":1}", CanonicalJson.Serialize(Parse("{\"b\":1,\"a\":2}")));
        Assert.Equal("[null,1]", CanonicalJson.Serialize(Parse("[null,1]")));
        Assert.Equal(
            CanonicalJson.ComputeIntentHash(Parse("{\"b\":1,\"a\":2}")),
            CanonicalJson.ComputeIntentHash(Parse("{\"a\":2,\"b\":1}")));
    }

    [Fact]
    public void CanonicalJson_sorts_nested_objects_and_normalizes_numbers()
    {
        Assert.Equal(
            "{\"outer\":{\"a\":[1.5,true,null],\"z\":2}}",
            CanonicalJson.Serialize(Parse("{\"outer\":{\"z\":2,\"a\":[1.50,true,null]}}")));
        Assert.Equal("1.5", CanonicalJson.Serialize(Parse("1.50")));
        Assert.Equal("{\"s\":\"a+b<c>&\\\"q\\\"\"}",
            CanonicalJson.Serialize(Parse("{\"s\":\"a+b<c>&\\\"q\\\"\"}")));
    }

    [Fact]
    public void CanonicalJson_maps_non_finite_numbers_to_null()
    {
        var node = new JsonObject { ["x"] = JsonValue.Create(double.NaN) };
        Assert.Equal("{\"x\":null}", CanonicalJson.Serialize(node));
        var inf = new JsonObject { ["x"] = JsonValue.Create(double.PositiveInfinity) };
        Assert.Equal("{\"x\":null}", CanonicalJson.Serialize(inf));
    }

    [Fact]
    public void ComputeIntentHash_is_sha256_hex_of_canonical_form()
    {
        // SHA-256 of "{}" canonical form is a fixed, independently known value.
        Assert.Equal(
            "44136fa355b3678a1146ad16f7e8649e94fb4fc21fe77e8310c060f61caaff8a",
            CanonicalJson.ComputeIntentHash(Parse("{}")));
        Assert.NotEqual(
            CanonicalJson.ComputeIntentHash(Parse("{\"at\":0}")),
            CanonicalJson.ComputeIntentHash(Parse("{\"at\":99999}")));
    }
}
