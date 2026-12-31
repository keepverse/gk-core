using System.Text.Json.Nodes;

namespace FusionRpg.Core.Checkpoint;

/// <summary>JS <c>parseJsonRecord</c>: object passes through, JSON-text object parses, anything else is empty.</summary>
public static class JsonRecord
{
    public static JsonObject Parse(JsonNode? value)
    {
        if (value is JsonObject obj) return obj;
        if (value is JsonValue v && v.TryGetValue<string>(out var text))
        {
            try
            {
                if (JsonNode.Parse(text) is JsonObject parsed) return parsed;
            }
            catch
            {
                // invalid stored JSON becomes empty
            }
        }
        return new JsonObject();
    }

    public static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    public static JsonObject CloneObject(JsonObject obj) => JsonNode.Parse(obj.ToJsonString())!.AsObject();
}
