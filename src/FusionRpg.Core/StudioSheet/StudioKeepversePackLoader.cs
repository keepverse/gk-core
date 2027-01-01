using System.Text.Json;
using FusionRpg.Contracts;

namespace FusionRpg.Core.StudioSheet;

/// <summary>World-fill + loot pack loader (AE-5.1 split). It deliberately reads only
/// `content/world/fill.v1.json` and `content/loot/items.v1.json`; absolute character rules and
/// presets live in canonical `data/tuning/character-*.v1.json` and `FusionRpg.Core.Characters`.
/// A world/bag load succeeds with no `content/sheet/*` file present.</summary>
public static class StudioKeepversePackLoader
{
    public const string PackId = "keepverse";
    public const string ProfileId = "keepverse";

    public static StudioKeepversePack Load(string packRoot)
    {
        if (string.IsNullOrWhiteSpace(packRoot) || !Directory.Exists(packRoot))
            throw new StudioKeepversePackMissingException($"keepverse pack root is missing: {packRoot}");

        var world = Read(Path.Combine(packRoot, "content", "world", "fill.v1.json"));
        var loot = Read(Path.Combine(packRoot, "content", "loot", "items.v1.json"));
        RequireProfile(world, "world-fill");
        RequireProfile(loot, "loot");

        var biomes = world.GetProperty("biomes").EnumerateArray()
            .Select(row => new StudioKeepverseBiomeDef(
                row.GetProperty("id").GetString() ?? "",
                row.GetProperty("defaultDangerTier").GetString() ?? "",
                row.GetProperty("mapRef").GetString() ?? ""))
            .ToList();
        if (biomes.Count == 0 || biomes.Any(b => b.Id.Length == 0 || b.MapRef.Length == 0))
            throw new InvalidOperationException("keepverse pack world fill must list biomes with id and mapRef");

        var mapRefs = world.GetProperty("mapRefs").EnumerateArray()
            .Select(row => row.GetString() ?? "")
            .Where(value => value.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .ToList();
        var fallbackMapRef = world.GetProperty("fallbackMapRef").GetString() ?? "";
        if (fallbackMapRef.Length == 0 || !mapRefs.Contains(fallbackMapRef, StringComparer.Ordinal))
            throw new InvalidOperationException("keepverse pack fallbackMapRef must be one of mapRefs");

        var items = loot.GetProperty("items").EnumerateArray()
            .Select(row => new StudioKeepverseItemDef(
                row.GetProperty("id").GetString() ?? "",
                row.GetProperty("nameKey").GetString() ?? "",
                row.GetProperty("category").GetString() ?? "other"))
            .ToList();
        if (items.Count == 0 || items.Any(item => item.Id.Length == 0 || item.NameKey.Length == 0))
            throw new InvalidOperationException("keepverse pack loot must list items with id and nameKey");

        var artifactMap = new Dictionary<int, string>();
        if (loot.TryGetProperty("artifactMap", out var artifactRows))
        {
            foreach (var row in artifactRows.EnumerateArray())
                artifactMap[row.GetProperty("artId").GetInt32()] = row.GetProperty("itemId").GetString() ?? "";
        }

        var defaultMarked = loot.GetProperty("defaultMarkedItemId").GetString() ?? "";
        if (items.All(item => item.Id != defaultMarked))
            throw new InvalidOperationException("keepverse pack defaultMarkedItemId must name a loot item");
        if (artifactMap.Values.Any(itemId => items.All(item => item.Id != itemId)))
            throw new InvalidOperationException("keepverse pack artifactMap itemId must name a loot item");

        return new StudioKeepversePack(
            ProfileId: ProfileId,
            World: new StudioKeepverseWorldFill(
                world.GetProperty("defaultWorldName").GetString() ?? "Keepverse March",
                world.GetProperty("defaultDangerTier").GetString() ?? "low",
                fallbackMapRef,
                biomes,
                mapRefs),
            Loot: new StudioKeepverseLoot(items, artifactMap, defaultMarked));
    }

    public static string ResolvePackRoot(string? workspaceRoot = null)
    {
        var env = Environment.GetEnvironmentVariable("KEEPVERSE_STUDIO_PACK_ROOT");
        if (!string.IsNullOrWhiteSpace(env)) return env.Trim();

        var start = workspaceRoot ?? AppContext.BaseDirectory;
        var dir = new DirectoryInfo(start);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "gk-data", "packs", PackId);
            if (Directory.Exists(candidate)) return candidate;
            var nested = Path.Combine(dir.FullName, "packs", PackId);
            if (Directory.Exists(nested) && File.Exists(Path.Combine(nested, "content", "world", "fill.v1.json")))
                return nested;
            dir = dir.Parent;
        }

        throw new StudioKeepversePackMissingException(
            "keepverse pack was not found. Set KEEPVERSE_STUDIO_PACK_ROOT. The loader does not fall back to packs/sunpetal or PF2e.");
    }

    static JsonElement Read(string path)
    {
        if (!File.Exists(path))
            throw new StudioKeepversePackMissingException($"keepverse pack file is missing: {path}");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.Clone();
    }

    static void RequireProfile(JsonElement root, string name)
    {
        var profile = root.GetProperty("profileId").GetString();
        if (!string.Equals(profile, ProfileId, StringComparison.Ordinal))
            throw new InvalidOperationException($"keepverse pack {name} profileId must be keepverse");
    }
}
