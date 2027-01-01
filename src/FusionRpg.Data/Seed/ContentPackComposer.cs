using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace FusionRpg.Data.Seed;

/// <summary>
/// Builds the one content tree a host reads when it runs on several packs.
///
/// <para><b>Nothing wins silently.</b> Files only one pack ships are taken as they are. A file several
/// packs ship is merged by <see cref="PackJsonMerger"/>, and an id two packs define differently refuses
/// the boot, naming both packs. The order of the list decides only who is primary.</para>
///
/// <para>The tree is named by what went into it, so an unchanged list is built once and reused, and two
/// servers started together cannot see each other's half-written files.</para>
/// </summary>
public static class ContentPackComposer
{
    /// <summary>Generator working folders. They sit inside declared corpora, no host reads them, and in
    /// the sunpetal pack they are most of its size. The server project leaves the same ones out.</summary>
    public static readonly IReadOnlySet<string> WorkingFolders =
        new HashSet<string>(StringComparer.Ordinal) { "_briefs", "_candidates", "_reports", "_rounds", "_runs" };

    sealed record Source(LoadedContentPack Pack, string FullPath);

    public static string Compose(IReadOnlyList<LoadedContentPack> packs, string composeDirectory)
    {
        var (files, directories) = Collect(packs);
        var label = string.Join("+", packs.Select(p => p.Id));
        var target = Path.Combine(composeDirectory, label, Fingerprint(packs, files));
        if (Directory.Exists(target)) return target;

        var building = target + ".building-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(building);
            foreach (var dir in directories) Directory.CreateDirectory(Full(building, dir));
            Write(files, building);
            try { Directory.Move(building, target); }
            catch (IOException) when (Directory.Exists(target)) { } // another server built the same tree first
        }
        finally
        {
            if (Directory.Exists(building)) Directory.Delete(building, recursive: true);
        }
        return target;
    }

    static (SortedDictionary<string, List<Source>> Files, SortedSet<string> Directories) Collect(
        IReadOnlyList<LoadedContentPack> packs)
    {
        var files = new SortedDictionary<string, List<Source>>(StringComparer.Ordinal);
        var directories = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var pack in packs)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal); // a manifest may declare a folder and a file in it
            foreach (var corpus in pack.Manifest.Corpora)
            {
                var full = Full(pack.Root, corpus.Path);
                if (Directory.Exists(full)) directories.Add(corpus.Path);
                foreach (var file in File.Exists(full)
                             ? new[] { full }
                             : Directory.EnumerateFiles(full, "*.json", SearchOption.AllDirectories))
                {
                    var rel = Path.GetRelativePath(pack.Root, file).Replace('\\', '/');
                    if (!seen.Add(rel) || rel.EndsWith(".ledger.json", StringComparison.Ordinal)
                        || rel.Split('/').Any(WorkingFolders.Contains)) continue;
                    if (pack != packs[0] && ContentPackSelection.PrimaryCorpora.Any(c => PackPaths.Covers(c, rel))) continue;
                    if (!files.TryGetValue(rel, out var sources)) files[rel] = sources = new List<Source>();
                    sources.Add(new Source(pack, file));
                }
            }
        }
        return (files, directories);
    }

    static void Write(SortedDictionary<string, List<Source>> files, string root)
    {
        // Ids are unique within a folder, whichever file holds them: that is how every directory reader
        // sees them, and some of those readers keep the last row without saying so.
        var owners = new Dictionary<(string Folder, string Id), (string Pack, string File)>();
        foreach (var (rel, sources) in files)
        {
            var folder = rel[..rel.LastIndexOf('/')];
            foreach (var source in sources)
                foreach (var id in EntryIds(rel, source))
                {
                    if (!owners.TryGetValue((folder, id), out var owner))
                        owners[(folder, id)] = (source.Pack.Id, rel);
                    else if (owner.Pack != source.Pack.Id && owner.File != rel)
                        throw new PackManifestException(
                            $"content packs '{owner.Pack}' and '{source.Pack.Id}' both define '{id}' "
                            + $"({owner.File} and {rel})");
                }

            var target = Full(root, rel);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (sources.Count == 1) File.Copy(sources[0].FullPath, target);
            else
                File.WriteAllText(target, PackJsonMerger.Merge(
                    rel, sources.Select(s => (s.Pack.Id, File.ReadAllText(s.FullPath))).ToArray()));
        }
    }

    static IEnumerable<string> EntryIds(string rel, Source source)
    {
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(source.FullPath), PackJsonMerger.ReadOptions);
            if (doc.RootElement.ValueKind != JsonValueKind.Object
                || !doc.RootElement.TryGetProperty("entries", out var rows)
                || rows.ValueKind != JsonValueKind.Array) return Array.Empty<string>();
            return rows.EnumerateArray()
                .Where(r => r.ValueKind == JsonValueKind.Object
                            && r.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String)
                .Select(r => r.GetProperty("id").GetString()!)
                .ToArray();
        }
        catch (JsonException ex)
        {
            throw new PackManifestException($"content pack '{source.Pack.Id}': {rel} is not valid JSON: {ex.Message}");
        }
    }

    static string Fingerprint(IReadOnlyList<LoadedContentPack> packs, SortedDictionary<string, List<Source>> files)
    {
        var text = new StringBuilder("v1\n");
        foreach (var pack in packs) text.Append(pack.Id).Append('@').Append(pack.Manifest.Version).Append('\n');
        foreach (var (rel, sources) in files)
            foreach (var source in sources)
            {
                var info = new FileInfo(source.FullPath);
                text.Append(rel).Append('|').Append(source.Pack.Id).Append('|').Append(info.Length)
                    .Append('|').Append(info.LastWriteTimeUtc.Ticks).Append('\n');
            }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16].ToLowerInvariant();
    }

    static string Full(string root, string rel) => Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
}

/// <summary>
/// Merges the same JSON file from several packs. Objects merge by key, and arrays of rows that carry an
/// <c>id</c> merge by id. Anything both packs state must be identical; otherwise the merge refuses,
/// because there is no right answer to pick. Notes and provenance (<c>_meta</c>, <c>comment</c>) describe
/// a file rather than the game, so the first pack's are kept.
/// </summary>
public static class PackJsonMerger
{
    internal static readonly JsonDocumentOptions ReadOptions =
        new() { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip };

    public static string Merge(string file, IReadOnlyList<(string Pack, string Json)> documents)
    {
        var merged = Parse(file, documents[0]);
        for (var i = 1; i < documents.Count; i++)
        {
            var packs = $"'{string.Join("', '", documents.Take(i).Select(d => d.Pack))}' and '{documents[i].Pack}'";
            merged = Combine(merged, Parse(file, documents[i]), "$",
                at => new PackManifestException($"content packs {packs} disagree on {file} at {at}"));
        }
        return merged?.ToJsonString(new JsonSerializerOptions { WriteIndented = true }) ?? "null";
    }

    static JsonNode? Parse(string file, (string Pack, string Json) document)
    {
        try { return JsonNode.Parse(document.Json, documentOptions: ReadOptions); }
        catch (JsonException ex)
        {
            throw new PackManifestException($"content pack '{document.Pack}': {file} is not valid JSON: {ex.Message}");
        }
    }

    static JsonNode? Combine(JsonNode? first, JsonNode? second, string at, Func<string, Exception> conflict)
    {
        if (JsonNode.DeepEquals(first, second)) return first;
        if (first is JsonObject a && second is JsonObject b)
        {
            foreach (var (key, value) in b)
            {
                if (!a.ContainsKey(key)) a[key] = value?.DeepClone();
                else if (!IsNote(key))
                {
                    var combined = Combine(a[key], value, $"{at}.{key}", conflict);
                    if (!ReferenceEquals(combined, a[key])) a[key] = combined;
                }
            }
            return a;
        }
        if (first is JsonArray rows && second is JsonArray more && rows.Concat(more).All(r => RowId(r) is not null))
        {
            var byId = rows.ToDictionary(r => RowId(r)!, StringComparer.Ordinal);
            foreach (var row in more)
            {
                var id = RowId(row)!;
                if (!byId.TryGetValue(id, out var existing)) rows.Add(row!.DeepClone());
                else if (!JsonNode.DeepEquals(existing, row)) throw conflict($"{at}[{id}]");
            }
            return rows;
        }
        throw conflict(at);
    }

    static bool IsNote(string key) => key.StartsWith('_') || key == "comment";

    static string? RowId(JsonNode? row) =>
        row is JsonObject o && o["id"] is JsonValue v && v.TryGetValue<string>(out var id) ? id : null;
}
