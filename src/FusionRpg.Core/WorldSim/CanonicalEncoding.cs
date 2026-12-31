using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

/// <summary>Key-order-independent JSON encoding (snapshot server <c>lib/canonical-json.ts</c>, W8 T8.3-3b-2b-1).</summary>
public static class CanonicalEncoding
{
    public static string Stringify(JsonNode? value)
    {
        switch (value)
        {
            case null:
                return "null";
            case JsonArray array:
                {
                    var parts = array.Select(Stringify);
                    return "[" + string.Join(",", parts) + "]";
                }
            case JsonObject obj:
                {
                    var parts = obj
                        .OrderBy(pair => pair.Key, StringComparer.Ordinal)
                        .Select(pair => $"{JsJson.Stringify(JsonValue.Create(pair.Key))}:{Stringify(pair.Value)}");
                    return "{" + string.Join(",", parts) + "}";
                }
            default:
                return JsJson.Stringify(value);
        }
    }

    public static int ByteLength(JsonNode? value) => Encoding.UTF8.GetByteCount(Stringify(value));
}
