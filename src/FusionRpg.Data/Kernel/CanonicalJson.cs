using System.Text.Json.Nodes;

namespace FusionRpg.Data.Kernel;

/// <summary>Compatibility shim: the canonical implementation now lives in FusionRpg.Contracts.</summary>
public static class CanonicalJson
{
    public static string Serialize(JsonNode? value) => Contracts.CanonicalJson.Serialize(value);
    public static string ComputeIntentHash(JsonNode? value) => Contracts.CanonicalJson.ComputeIntentHash(value);
    public static JsonNode? ToSerializableCopy(JsonNode? node) => Contracts.CanonicalJson.ToSerializableCopy(node);
    public static readonly System.Text.Json.JsonSerializerOptions Relaxed = Contracts.CanonicalJson.Relaxed;
}
