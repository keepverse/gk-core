using FusionRpg.Core.Workspace;

namespace FusionRpg.Data.Seed;

/// <summary>
/// Which content pack this host runs on, and where its files are.
///
/// <para><b>Two modes.</b> The default pack (<see cref="KeepverseRoots.DefaultPack"/>) is copied next to
/// the exe by the server project, so its root is the exe directory and every corpus counts as declared:
/// a missing file fails exactly where it always did. Any other pack is read from its own directory
/// through its <c>pack.json</c>, and only what that manifest lists exists. Nothing is borrowed from
/// another pack: an undeclared corpus means the feature is off, and a declared one that is missing
/// refuses the boot.</para>
/// </summary>
public sealed class ContentPackSelection
{
    /// <summary>What every save needs before the store can open: lead names, empires, commanders.
    /// A pack may leave out any feature, but not these.</summary>
    public static readonly IReadOnlyList<string> RequiredCorpora = new[]
    {
        "data/seed/narrative/_registry",
        "data/seed/saves",
        "data/seed/commanders",
    };

    readonly PackManifest? _manifest;

    ContentPackSelection(string id, string root, PackManifest? manifest)
    {
        Id = id;
        Root = root;
        _manifest = manifest;
    }

    public string Id { get; }

    /// <summary>The directory that holds this pack's <c>data/seed</c> and <c>data/generated</c>.</summary>
    public string Root { get; }

    public bool IsDefault => _manifest is null;

    /// <summary>True when the pack ships <paramref name="corpus"/>: the manifest names it, a directory
    /// above it, or something inside it.</summary>
    public bool Declares(string corpus) =>
        _manifest is null || _manifest.Corpora.Any(c => Covers(c.Path, corpus) || Covers(corpus, c.Path));

    /// <summary>The first non-blank id wins; none, or the default id, selects the default pack.</summary>
    /// <exception cref="PackManifestException">The pack does not exist, does not ship a corpus it
    /// declares, or leaves out one of <see cref="RequiredCorpora"/>.</exception>
    public static ContentPackSelection Resolve(string exeDirectory, params string?[] requestedIds)
    {
        var id = requestedIds.FirstOrDefault(r => !string.IsNullOrWhiteSpace(r))?.Trim()
            ?? KeepverseRoots.DefaultPack;
        if (id == KeepverseRoots.DefaultPack) return new ContentPackSelection(id, exeDirectory, null);

        var root = SeedImportRunner.FindPackRoot(exeDirectory, id)
            ?? throw new PackManifestException(
                $"content pack '{id}' was selected but no 'packs/{id}/pack.json' exists above {exeDirectory}");
        var manifest = PackManifestLoader.LoadText(File.ReadAllText(Path.Combine(root, "pack.json")));
        PackManifestLoader.RequireAll(manifest, root);

        var selection = new ContentPackSelection(id, root, manifest);
        var absent = RequiredCorpora.Where(c => !selection.Declares(c)).ToList();
        if (absent.Count > 0)
            throw new PackManifestException(
                $"content pack '{id}' does not declare {string.Join(", ", absent)} — every save needs them");
        return selection;
    }

    static bool Covers(string parent, string child) =>
        child.Equals(parent, StringComparison.Ordinal)
        || child.StartsWith(parent.TrimEnd('/') + "/", StringComparison.Ordinal);
}
