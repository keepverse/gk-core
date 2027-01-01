using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Characters;

/// <summary>
/// Carried money/checkpoint sidecar pure helpers from snapshot
/// <c>ext/carried-money.ts</c> and <c>ext/checkpoint-carried-money.ts</c>
/// (W10 T10.3a). Kit item projection (worldKitItems) waits on W13 world-kit model.
/// </summary>
public static class CarriedMoneyCore
{
    public const string CarriedMoneyKey = "gameCarriedMoney";
    public const string SidecarField = "__forkCarriedMoney";

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static JsonObject CarryForkSessionMetadata(JsonObject meta, JsonObject next)
    {
        var output = CloneObj(next);
        if (!meta.ContainsKey(CarriedMoneyKey)) return output;
        output[CarriedMoneyKey] = Clone(meta[CarriedMoneyKey]);
        return output;
    }

    public static JsonArray ReadCarriedMoneyUnits(JsonObject? meta)
    {
        var output = new JsonArray();
        if (meta is null || !meta.ContainsKey(CarriedMoneyKey) || meta[CarriedMoneyKey] is not JsonArray raw) return output;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var value in raw)
        {
            var text = Str(value);
            if (text is null) continue;
            var label = text.Trim();
            var key = label.ToLowerInvariant();
            if (label.Length == 0 || !seen.Add(key)) continue;
            output.Add(label);
        }
        return output;
    }

    public static bool IsVietnameseGameLanguage(JsonNode? language)
    {
        var value = Str(language);
        if (value is null) return false;
        value = value.Trim().ToLowerInvariant();
        if (value.Length == 0) return false;
        if (value == "vi" || value.StartsWith("vi-", StringComparison.Ordinal) || value == "vietnamese" || value == "viet")
            return true;
        var plain = value.Normalize(System.Text.NormalizationForm.FormD);
        plain = Regex.Replace(plain, "[\u0300-\u036f]", "");
        return plain.Contains("tieng viet", StringComparison.Ordinal) || plain.Contains("vietnamese", StringComparison.Ordinal);
    }

    public static bool IsVietnameseGameMeta(JsonObject meta)
    {
        var setup = meta["gameSetupConfig"] as JsonObject;
        JsonNode? language = null;
        if (setup is not null && setup.ContainsKey("language") && setup["language"] is not null) language = setup["language"];
        else if (meta.ContainsKey("gameLanguage") && meta["gameLanguage"] is not null) language = meta["gameLanguage"];
        else if (meta.ContainsKey("language")) language = meta["language"];
        return IsVietnameseGameLanguage(language);
    }

    public static JsonObject? AttachCheckpointCarriedMoney(JsonObject? captured, JsonObject? metadata)
    {
        var capturedOut = captured is null ? null : CloneObj(captured);
        if (capturedOut is null || metadata is null || !metadata.ContainsKey(CarriedMoneyKey)) return capturedOut;
        capturedOut[SidecarField] = new JsonObject
        {
            ["version"] = 1,
            ["value"] = Clone(metadata[CarriedMoneyKey]),
        };
        return capturedOut;
    }

    public static JsonObject CheckpointCarriedMoneyRestorePatch(JsonObject? captured, JsonObject current)
    {
        var patch = new JsonObject();
        if (captured is null || captured[SidecarField] is not JsonObject sidecar) return patch;
        var version = sidecar.ContainsKey("version") ? sidecar["version"] : null;
        if (version is not JsonValue vv || !vv.TryGetValue<int>(out var ver) || ver != 1)
        {
            if (version is not JsonValue dv || !(dv.TryGetValue<double>(out var d) && d == 1)) return patch;
        }
        patch[CarriedMoneyKey] = Clone(sidecar.ContainsKey("value") ? sidecar["value"] : null);
        return patch;
    }
}
