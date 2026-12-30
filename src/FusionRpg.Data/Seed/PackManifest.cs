using System.Text.Json;

namespace FusionRpg.Data.Seed;

/// <summary>One corpus a pack declares: where it lives, which kind it holds, who consumes it.</summary>
public sealed record PackCorpus(string Path, string Kind, string Consumer, string Validator);

/// <summary>A content pack's manifest (`pack.json` at the pack root) — the generic-loading contract.</summary>
public sealed record PackManifest(string Id, int Version, IReadOnlyList<PackCorpus> Corpora);

public sealed class PackManifestException : Exception
{
    public PackManifestException(string message) : base(message) { }
}

/// <summary>
/// Parses and resolves pack manifests. The simulator's pack-generic loading (fantasy
/// legion slice, Wave 2) reads corpora from here instead of hardcoded pack paths:
/// selecting a pack means loading its manifest and resolving every declared corpus
/// under the pack root. Fusion is pack #1 and the regression control — its manifest
/// lists exactly the corpora the server consumed through hardcoded includes.
/// </summary>
public static class PackManifestLoader
{
    public static PackManifest LoadText(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        var id = RequiredString(root, "id");
        var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetInt32()
            : throw new PackManifestException($"pack '{id}' manifest has no numeric 'version'");
        if (!root.TryGetProperty("corpora", out var corpora) || corpora.ValueKind != JsonValueKind.Array)
            throw new PackManifestException($"pack '{id}' manifest has no 'corpora' array");

        var list = new List<PackCorpus>();
        var seenPaths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in corpora.EnumerateArray())
        {
            var path = RequiredString(c, "path");
            if (!seenPaths.Add(path))
                throw new PackManifestException($"pack '{id}' manifest declares corpus '{path}' twice");
            list.Add(new PackCorpus(
                Path: path,
                Kind: OptionalString(c, "kind"),
                Consumer: OptionalString(c, "consumer"),
                Validator: OptionalString(c, "validator")));
        }
        if (list.Count == 0)
            throw new PackManifestException($"pack '{id}' manifest declares no corpora");
        return new PackManifest(id, version, list);
    }

    /// <summary>Full paths of corpora that exist under <paramref name="packRoot"/> (files or directories).</summary>
    public static IReadOnlyList<string> ResolveExisting(PackManifest manifest, string packRoot) =>
        manifest.Corpora
            .Select(c => Path.Combine(packRoot, c.Path.Replace('/', Path.DirectorySeparatorChar)))
            .Where(p => File.Exists(p) || Directory.Exists(p))
            .ToArray();

    /// <summary>Every declared corpus path; throws naming the missing ones — a pack that
    /// declares a corpus it does not ship is a broken pack, loudly, at load time.</summary>
    public static IReadOnlyList<string> RequireAll(PackManifest manifest, string packRoot)
    {
        var resolved = ResolveExisting(manifest, packRoot);
        if (resolved.Count != manifest.Corpora.Count)
        {
            var missing = manifest.Corpora
                .Select(c => c.Path)
                .Where(p => !File.Exists(Path.Combine(packRoot, p.Replace('/', Path.DirectorySeparatorChar)))
                            && !Directory.Exists(Path.Combine(packRoot, p.Replace('/', Path.DirectorySeparatorChar))));
            throw new PackManifestException(
                $"pack '{manifest.Id}' declares corpora that do not exist under {packRoot}: {string.Join(", ", missing)}");
        }
        return resolved;
    }

    static string RequiredString(JsonElement el, string field) =>
        el.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString()!
            : throw new PackManifestException($"pack manifest row is missing string field '{field}': {el}");

    static string OptionalString(JsonElement el, string field) =>
        el.TryGetProperty(field, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : "";
}
