using FusionRpg.Core.Workspace;

namespace FusionRpg.Data.Seed;

/// <summary>One pack of the list this host runs on, read through its own <c>pack.json</c>.</summary>
public sealed record LoadedContentPack(string Id, string Root, PackManifest Manifest)
{
    /// <summary>True when the pack ships <paramref name="corpus"/>: the manifest names it, a directory
    /// above it, or something inside it.</summary>
    public bool Declares(string corpus) =>
        Manifest.Corpora.Any(c => PackPaths.Covers(c.Path, corpus) || PackPaths.Covers(corpus, c.Path));
}

/// <summary>
/// The content packs this host runs on, in order, and the one directory their content is read from.
///
/// <para><b>Every pack loads the same way</b>, through its manifest: only what a manifest declares
/// exists, a declared corpus that is missing refuses the boot, and a corpus no pack declares means the
/// feature is off.</para>
///
/// <para><b>Several packs are one content tree.</b> With one pack, <see cref="Root"/> is that pack's own
/// directory. With more, it is the tree <see cref="ContentPackComposer"/> built from all of them, so a
/// reader never has to know how many packs are loaded.</para>
///
/// <para><b>The first pack is the primary.</b> It alone supplies <see cref="PrimaryCorpora"/>, and the
/// save belongs to it, so appending a pack to the list keeps the save.</para>
/// </summary>
public sealed class ContentPackSelection
{
    /// <summary>What a save is created from: lead names, empires, commanders. They describe one save,
    /// not a collection, so they come from the primary pack only, and it must ship all of them.</summary>
    public static readonly IReadOnlyList<string> PrimaryCorpora = new[]
    {
        "data/seed/narrative/_registry",
        "data/seed/saves",
        "data/seed/commanders",
    };

    ContentPackSelection(IReadOnlyList<LoadedContentPack> packs, string root)
    {
        Packs = packs;
        Root = root;
    }

    public IReadOnlyList<LoadedContentPack> Packs { get; }

    public LoadedContentPack Primary => Packs[0];

    public IReadOnlyList<string> Ids => Packs.Select(p => p.Id).ToArray();

    /// <summary>The whole list as one readable name, for logs and refusals.</summary>
    public string Label => string.Join("+", Ids);

    /// <summary>The directory that holds <c>data/seed</c> and <c>data/generated</c> of every loaded pack.</summary>
    public string Root { get; }

    /// <summary>True when any loaded pack ships <paramref name="corpus"/>.</summary>
    public bool Declares(string corpus) => Packs.Any(p => p.Declares(corpus));

    /// <summary>The ids in a list separated by commas, semicolons or <c>+</c>, in order.</summary>
    public static IReadOnlyList<string> ParseList(string? list) =>
        (list ?? "").Split(new[] { ',', ';', '+' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>The first list that names a pack wins; none selects <see cref="KeepverseRoots.DefaultPacks"/>.</summary>
    /// <param name="exeDirectory">Where the search for <c>packs/&lt;id&gt;</c> starts.</param>
    /// <param name="composeDirectory">Where the combined tree of several packs is kept.</param>
    /// <exception cref="PackManifestException">A pack does not exist, is listed twice, does not ship a
    /// corpus it declares, conflicts with another pack, or the primary leaves out one of
    /// <see cref="PrimaryCorpora"/>.</exception>
    public static ContentPackSelection Resolve(
        string exeDirectory, string composeDirectory, params string?[] requestedLists)
    {
        var ids = requestedLists.Select(ParseList).FirstOrDefault(l => l.Count > 0) ?? KeepverseRoots.DefaultPacks;
        var repeated = ids.GroupBy(i => i, StringComparer.Ordinal).FirstOrDefault(g => g.Count() > 1);
        if (repeated is not null)
            throw new PackManifestException($"content pack '{repeated.Key}' is listed twice in '{string.Join(",", ids)}'");

        var packs = ids.Select(id => Load(exeDirectory, id)).ToArray();
        var absent = PrimaryCorpora.Where(c => !packs[0].Declares(c)).ToList();
        if (absent.Count > 0)
            throw new PackManifestException(
                $"content pack '{packs[0].Id}' is first in the list but does not declare "
                + $"{string.Join(", ", absent)} — every save needs them from the first pack");

        var root = packs.Length == 1 ? packs[0].Root : ContentPackComposer.Compose(packs, composeDirectory);
        return new ContentPackSelection(packs, root);
    }

    static LoadedContentPack Load(string exeDirectory, string id)
    {
        var root = SeedImportRunner.FindPackRoot(exeDirectory, id)
            ?? throw new PackManifestException(
                $"content pack '{id}' was selected but no 'packs/{id}/pack.json' exists above {exeDirectory}");
        var manifest = PackManifestLoader.LoadText(File.ReadAllText(Path.Combine(root, "pack.json")));
        if (!string.Equals(manifest.Id, id, StringComparison.Ordinal))
            throw new PackManifestException($"the manifest in {root} names pack '{manifest.Id}', not '{id}'");
        PackManifestLoader.RequireAll(manifest, root);
        return new LoadedContentPack(id, root, manifest);
    }
}

/// <summary>Slash-separated pack paths.</summary>
static class PackPaths
{
    public static bool Covers(string parent, string child) =>
        child.Equals(parent, StringComparison.Ordinal)
        || child.StartsWith(parent.TrimEnd('/') + "/", StringComparison.Ordinal);
}
