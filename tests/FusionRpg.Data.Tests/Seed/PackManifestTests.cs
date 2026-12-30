using FusionRpg.Data.Seed;
using Xunit;

namespace FusionRpg.Data.Tests.Seed;

/// <summary>
/// Pack-generic loading contract (fantasy legion slice, Wave 2): a pack is found by
/// walking to its `pack.json`, and every corpus its manifest declares must exist —
/// a manifest naming a missing corpus is a broken pack, refused by name.
/// </summary>
public class PackManifestTests
{
    static string TempPack(string id, params string[] corpusFiles)
    {
        var root = Directory.CreateDirectory(Path.Combine(
            Path.GetTempPath(), "pack-manifest-tests", Guid.NewGuid().ToString("N"))).FullName;
        var corpora = string.Join(",", corpusFiles.Select(p =>
            $$"""{"path":"{{p}}","kind":"legion-unit","consumer":"test","validator":"test"}"""));
        File.WriteAllText(Path.Combine(root, "pack.json"),
            $$"""{"id":"{{id}}","version":1,"corpora":[{{corpora}}]}""");
        foreach (var rel in corpusFiles)
        {
            var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "{}");
        }
        return root;
    }

    [Fact]
    public void Load_reads_id_version_and_corpora()
    {
        var m = PackManifestLoader.LoadText(
            """{"id":"fantasy","version":3,"corpora":[{"path":"data/seed/legion/units.v1.json","kind":"legion-unit","consumer":"core","validator":"check"}]}""");
        Assert.Equal("fantasy", m.Id);
        Assert.Equal(3, m.Version);
        var c = Assert.Single(m.Corpora);
        Assert.Equal("data/seed/legion/units.v1.json", c.Path);
        Assert.Equal("legion-unit", c.Kind);
    }

    [Fact]
    public void Load_rejects_duplicate_corpus_paths()
    {
        var ex = Assert.Throws<PackManifestException>(() => PackManifestLoader.LoadText(
            """{"id":"x","version":1,"corpora":[{"path":"a.json"},{"path":"a.json"}]}"""));
        Assert.Contains("twice", ex.Message);
    }

    [Fact]
    public void RequireAll_names_missing_corpora()
    {
        var root = TempPack("fantasy", "data/seed/legion/units.v1.json");
        var m = PackManifestLoader.LoadText(File.ReadAllText(Path.Combine(root, "pack.json")));
        Assert.Single(PackManifestLoader.RequireAll(m, root));

        var broken = PackManifestLoader.LoadText(
            """{"id":"fantasy","version":1,"corpora":[{"path":"data/seed/legion/gone.v1.json"}]}""");
        var ex = Assert.Throws<PackManifestException>(() => PackManifestLoader.RequireAll(broken, root));
        Assert.Contains("gone.v1.json", ex.Message);
    }

    [Fact]
    public void FindPackRoot_locates_pack_by_manifest_and_misses_cleanly()
    {
        // Layout: <tmp>/ws/gk-data/packs/fantasy/{pack.json,data/seed/legion/units.v1.json}
        var ws = Directory.CreateDirectory(Path.Combine(
            Path.GetTempPath(), "pack-manifest-tests", Guid.NewGuid().ToString("N"), "ws")).FullName;
        var packRoot = Path.Combine(ws, "gk-data", "packs", "fantasy");
        Directory.CreateDirectory(Path.Combine(packRoot, "data", "seed", "legion"));
        File.WriteAllText(Path.Combine(packRoot, "pack.json"),
            """{"id":"fantasy","version":1,"corpora":[{"path":"data/seed/legion/units.v1.json"}]}""");
        File.WriteAllText(Path.Combine(packRoot, "data", "seed", "legion", "units.v1.json"), "{}");

        var fromInsidePack = SeedImportRunner.FindPackRoot(
            Path.Combine(packRoot, "data", "seed", "legion"), "fantasy");
        Assert.Equal(packRoot, fromInsidePack);
        Assert.Null(SeedImportRunner.FindPackRoot(ws, "no-such-pack-xyz"));
    }
}
