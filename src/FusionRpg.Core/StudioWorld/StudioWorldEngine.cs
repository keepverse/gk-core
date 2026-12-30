using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using FusionRpg.Contracts;
using FusionRpg.Core.StudioSheet;

namespace FusionRpg.Core.StudioWorld;

public static class StudioWorldEngine
{
    static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public static StudioWorldReceiptDto Register(
        string sessionId,
        StudioWorldRegisterRequestDto request,
        StudioKeepversePack pack,
        StudioWorldState? existing) =>
        Fill(sessionId, request, pack, existing).Receipt;

    public static (StudioWorldReceiptDto Receipt, StudioWorldState? State) Fill(
        string sessionId,
        StudioWorldRegisterRequestDto request,
        StudioKeepversePack pack,
        StudioWorldState? existing)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
            return (Refuse("invalid_session", "sessionId is required"), null);
        if (request is null)
            return (Refuse("invalid_request", "world body is required"), null);
        if (request.Nodes is null || request.Nodes.Count == 0)
            return (Refuse("nodes_required", "world nodes are required"), null);

        var nodes = new List<StudioWorldNodeDto>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in request.Nodes)
        {
            var id = (node.Id ?? "").Trim();
            if (id.Length == 0) return (Refuse("invalid_node", "every node needs an id"), null);
            if (!ids.Add(id)) return (Refuse("duplicate_node", $"duplicate node '{id}'"), null);
            nodes.Add(node);
        }

        var starting = (request.StartingNodeId ?? "").Trim();
        if (starting.Length == 0 || !ids.Contains(starting))
            return (Refuse("unknown_start", "startingNodeId must name a node"), null);

        var source = string.IsNullOrWhiteSpace(request.Source)
            ? StudioWorldBagContract.SourceMarinara
            : request.Source.Trim();
        if (!string.Equals(source, StudioWorldBagContract.SourceMarinara, StringComparison.Ordinal))
            return (Refuse("invalid_source", "source must be marinara"), null);

        var seedRef = string.IsNullOrWhiteSpace(request.SeedRef)
            ? $"{sessionId.Trim()}:{request.SourceRevision}"
            : request.SeedRef.Trim();
        var name = string.IsNullOrWhiteSpace(request.Name) ? pack.World.DefaultWorldName : request.Name.Trim();
        var worldMapId = string.IsNullOrWhiteSpace(request.WorldMapId)
            ? $"world:{sessionId.Trim()}"
            : request.WorldMapId.Trim();
        var authoredDigest = Digest(sessionId.Trim(), worldMapId, starting, source, request.SourceRevision, seedRef, request.Nodes);

        if (existing is not null
            && existing.SourceRevision == request.SourceRevision
            && string.Equals(existing.SeedRef, seedRef, StringComparison.Ordinal)
            && string.Equals(existing.AuthoredDigest, authoredDigest, StringComparison.Ordinal))
        {
            return (Accept(existing), existing);
        }

        var filled = new List<StudioWorldNodeDto>();
        foreach (var node in nodes)
        {
            var fill = FillNode(node, seedRef, pack);
            if (fill.Refusal is not null) return (Refuse(fill.Refusal.Code, fill.Refusal.Message), null);
            filled.Add(fill.Node!);
        }

        var state = new StudioWorldState
        {
            SessionId = sessionId.Trim(),
            WorldMapId = worldMapId,
            Name = name,
            StartingNodeId = starting,
            Source = source,
            SourceRevision = request.SourceRevision,
            SeedRef = seedRef,
            Revision = existing is null ? 1 : existing.Revision + 1,
            AuthoredDigest = authoredDigest,
            Nodes = filled,
        };
        return (Accept(state), state);
    }

    public static StudioWorldStateDto Project(StudioWorldState state) =>
        new()
        {
            ProfileId = StudioWorldBagContract.ProfileId,
            SessionId = state.SessionId,
            WorldMapId = state.WorldMapId,
            Name = state.Name,
            StartingNodeId = state.StartingNodeId,
            Source = state.Source,
            SourceRevision = state.SourceRevision,
            SeedRef = state.SeedRef,
            Revision = state.Revision,
            Nodes = state.Nodes,
        };

    static (StudioWorldNodeDto? Node, StudioWorldBagRefusalDto? Refusal) FillNode(
        StudioWorldNodeDto authored,
        string seedRef,
        StudioKeepversePack pack)
    {
        var autoFilled = new List<StudioWorldAutoFilledDto>();
        var biomeId = authored.Biome?.Trim();
        StudioKeepverseBiomeDef biome;
        if (string.IsNullOrWhiteSpace(biomeId))
        {
            biome = pack.World.Biomes[PickIndex(seedRef, $"biome:{authored.Id}", pack.World.Biomes.Count)];
            biomeId = biome.Id;
            autoFilled.Add(new StudioWorldAutoFilledDto { Path = $"nodes.{authored.Id}.biome", Strategy = "seeded-choice" });
        }
        else
        {
            var match = pack.World.Biomes.FirstOrDefault(row => string.Equals(row.Id, biomeId, StringComparison.Ordinal));
            if (match is null)
                return (null, new StudioWorldBagRefusalDto { Code = "unknown_biome", Message = $"unknown biome '{biomeId}'" });
            biome = match;
        }

        var danger = authored.DangerTier?.Trim();
        if (string.IsNullOrWhiteSpace(danger))
        {
            danger = string.IsNullOrWhiteSpace(biome.DefaultDangerTier) ? pack.World.DefaultDangerTier : biome.DefaultDangerTier;
            autoFilled.Add(new StudioWorldAutoFilledDto { Path = $"nodes.{authored.Id}.dangerTier", Strategy = "content-default" });
        }

        var mapRef = authored.MapRef?.Trim();
        if (string.IsNullOrWhiteSpace(mapRef))
        {
            mapRef = string.IsNullOrWhiteSpace(biome.MapRef) ? pack.World.FallbackMapRef : biome.MapRef;
            autoFilled.Add(new StudioWorldAutoFilledDto { Path = $"nodes.{authored.Id}.mapRef", Strategy = "content-default" });
        }
        else if (!pack.World.MapRefs.Contains(mapRef, StringComparer.Ordinal))
        {
            return (null, new StudioWorldBagRefusalDto { Code = "unknown_map_ref", Message = $"unknown mapRef '{mapRef}'" });
        }

        var name = authored.Name?.Trim();
        if (string.IsNullOrWhiteSpace(name))
        {
            name = authored.Id;
            autoFilled.Add(new StudioWorldAutoFilledDto { Path = $"nodes.{authored.Id}.name", Strategy = "rules-default" });
        }

        return (new StudioWorldNodeDto
        {
            Id = authored.Id.Trim(),
            Name = name,
            Kind = string.IsNullOrWhiteSpace(authored.Kind) ? null : authored.Kind.Trim(),
            ParentId = string.IsNullOrWhiteSpace(authored.ParentId) ? null : authored.ParentId.Trim(),
            Links = authored.Links,
            Biome = biomeId,
            DangerTier = danger,
            MapRef = mapRef,
            AutoFilled = autoFilled,
        }, null);
    }

    static int PickIndex(string seed, string path, int count)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(seed + "\n" + path));
        var value = BitConverter.ToUInt32(bytes, 0);
        return (int)(value % (uint)count);
    }

    static string Digest(
        string sessionId,
        string worldMapId,
        string startingNodeId,
        string source,
        int sourceRevision,
        string seedRef,
        IReadOnlyList<StudioWorldNodeDto> nodes)
    {
        var payload = JsonSerializer.Serialize(new
        {
            sessionId,
            worldMapId,
            startingNodeId,
            source,
            sourceRevision,
            seedRef,
            nodes = nodes.Select(node => new
            {
                id = node.Id,
                name = node.Name,
                kind = node.Kind,
                parentId = node.ParentId,
                links = node.Links,
                biome = node.Biome,
                dangerTier = node.DangerTier,
                mapRef = node.MapRef,
            }),
        }, Json);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(payload)));
    }

    static StudioWorldReceiptDto Accept(StudioWorldState state) =>
        new()
        {
            Accepted = true,
            Revision = state.Revision,
            World = Project(state),
        };

    static StudioWorldReceiptDto Refuse(string code, string message) =>
        new()
        {
            Accepted = false,
            Refusal = new StudioWorldBagRefusalDto { Code = code, Message = message },
        };
}
