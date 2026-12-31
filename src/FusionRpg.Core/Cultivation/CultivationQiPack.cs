using System.Globalization;
using System.Text.Json.Nodes;

namespace FusionRpg.Core.Cultivation;

/// <summary>
/// Qi track fixture loader (blueprint `data/qi.ts` + `data/qi-pack.json`):
/// 131 stages partitioned into 30 realms, five qi primary channels, one
/// absorb activity. The JSON is an embedded resource extracted verbatim from
/// Studio cultivation-engine; do not hand-edit (regenerate there).
/// </summary>
public static class CultivationQiPack
{
    const string ResourceName = "FusionRpg.Core.Cultivation.Data.qi-pack.json";
    static readonly Lazy<string> JsonText = new(LoadText);

    static string LoadText()
    {
        var assembly = typeof(CultivationQiPack).Assembly;
        var stream = assembly.GetManifestResourceStream(ResourceName);
        if (stream is null)
        {
            var name = assembly.GetManifestResourceNames().FirstOrDefault(n => n.EndsWith("qi-pack.json", StringComparison.Ordinal));
            if (name is not null) stream = assembly.GetManifestResourceStream(name);
        }
        if (stream is null) throw new InvalidOperationException($"Missing embedded resource {ResourceName}");
        using (stream)
        using (var reader = new StreamReader(stream))
        {
            return reader.ReadToEnd();
        }
    }

    /// <summary>Fresh parsed instance of the qi track definition.</summary>
    public static TrackDef QiTrack() => Parse(JsonNode.Parse(JsonText.Value)!.AsObject());

    static TrackDef Parse(JsonObject root)
    {
        var track = root["track"]!.AsObject();
        var channels = new List<ChannelDef>();
        foreach (var node in track["channels"]!.AsArray())
        {
            var channel = node!.AsObject();
            channels.Add(new ChannelDef(Str(channel, "name"), Num(channel["powerPoint"])));
        }
        var magnitudes = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var (name, node) in track["magnitudes"]!.AsObject()) magnitudes[name] = Num(node);

        var activities = new List<ActivityDef>();
        foreach (var node in track["activities"]!.AsArray())
        {
            var activity = node!.AsObject();
            var costIds = activity["costItemIds"] is JsonArray ids
                ? ids.Select(id => id!.GetValue<string>()).ToArray()
                : null;
            ActivityRisk? risk = null;
            if (activity["risk"] is JsonObject riskObj)
                risk = new ActivityRisk(Num(riskObj["failChance"]), Num(riskObj["labourLossPct"]));
            activities.Add(new ActivityDef(
                Str(activity, "id"),
                Str(activity, "trackId"),
                Num(activity["yieldLabour"]),
                Num(activity["timeCost"]),
                Gates(activity["requires"]),
                costIds,
                risk));
        }

        var realms = new List<RealmDef>();
        foreach (var node in root["realms"]!.AsArray())
        {
            var realm = node!.AsObject();
            var stageIds = realm["stageIds"]!.AsArray().Select(s => s!.GetValue<string>()).ToArray();
            realms.Add(new RealmDef(
                Str(realm, "id"),
                Str(realm, "labelKey"),
                (int)Num(realm["order"]),
                stageIds,
                realm["artThemeKey"]?.GetValue<string>()));
        }

        var stages = new List<StageDef>();
        foreach (var node in root["stages"]!.AsArray())
        {
            var stage = node!.AsObject();
            var grant = new Dictionary<string, GrantBand>(StringComparer.Ordinal);
            foreach (var (channel, bandNode) in stage["grant"]!.AsObject())
            {
                var band = bandNode!.AsObject();
                grant[channel] = new GrantBand(Num(band["min"]), Num(band["max"]));
            }
            var perfect = new Dictionary<string, double>(StringComparer.Ordinal);
            foreach (var (channel, value) in stage["perfect"]!.AsObject()) perfect[channel] = Num(value);
            var breakthrough = stage["breakthrough"]!.AsObject();
            stages.Add(new StageDef(
                Str(stage, "id"),
                Str(stage, "labelKey"),
                Str(stage, "realmId"),
                Num(stage["fromStep"]),
                Num(stage["toStep"]),
                Num(stage["labour"]),
                grant,
                perfect,
                Gates(stage["requires"]),
                new BreakthroughDef(Num(breakthrough["chance"]), Num(breakthrough["failureLabourLossPct"]))));
        }

        return new TrackDef(
            Str(track, "id"),
            Str(track, "labelKey"),
            channels,
            magnitudes,
            realms,
            stages,
            activities);
    }

    static IReadOnlyList<CultivationGate> Gates(JsonNode? node)
    {
        if (node is not JsonArray array) return Array.Empty<CultivationGate>();
        var gates = new List<CultivationGate>();
        foreach (var item in array)
        {
            var gate = item!.AsObject();
            var kind = Str(gate, "kind");
            var amount = Num(gate["amount"]);
            gates.Add(kind switch
            {
                "channel" => new ChannelGate(Str(gate, "channel"), amount),
                "channelPower" => new ChannelPowerGate(Str(gate, "channel"), amount),
                "trackStep" => new TrackStepGate(Str(gate, "trackId"), amount),
                "tag" => new TagGate(Str(gate, "tag"), amount),
                _ => throw new InvalidOperationException($"Unknown gate kind \"{kind}\" in qi pack"),
            });
        }
        return gates;
    }

    static string Str(JsonObject obj, string field) =>
        obj[field]?.GetValue<string>() ?? throw new InvalidOperationException($"qi pack missing string field {field}");

    static double Num(JsonNode? node) =>
        double.Parse(node?.ToJsonString() ?? throw new InvalidOperationException("qi pack missing number"),
            NumberStyles.Float, CultureInfo.InvariantCulture);
}
