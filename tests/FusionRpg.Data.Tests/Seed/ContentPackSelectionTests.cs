using FusionRpg.Data.Seed;
using Xunit;

namespace FusionRpg.Data.Tests.Seed;

/// <summary>One host runs on one pack: the default pack keeps its layout beside the exe, any other pack
/// is read only from its own directory, and what it does not declare is not there.</summary>
public sealed class ContentPackSelectionTests : IDisposable
{
    static readonly string[] Required =
    {
        "data/seed/narrative/_registry/names.en.v1.json",
        "data/seed/saves/_registry/new-save-empires.v1.json",
        "data/seed/commanders/_registry/default-commanders.v1.json",
    };

    readonly string _exe = Directory.CreateDirectory(Path.Combine(
        Path.GetTempPath(), "content-pack-selection", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_exe, recursive: true);

    string Pack(string id, IEnumerable<string> declared, IEnumerable<string>? shipped = null)
    {
        var root = Path.Combine(_exe, "packs", id);
        foreach (var rel in shipped ?? declared)
        {
            var full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, "{}");
        }
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "pack.json"),
            $$"""{"id":"{{id}}","version":1,"corpora":[{{string.Join(",", declared.Select(p => $$"""{"path":"{{p}}"}"""))}}]}""");
        return root;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("fusion")]
    public void No_choice_or_the_default_id_keeps_the_layout_beside_the_exe(string? requested)
    {
        var pack = ContentPackSelection.Resolve(_exe, requested);

        Assert.True(pack.IsDefault);
        Assert.Equal(_exe, pack.Root);
        Assert.True(pack.Declares("data/seed/dungeon"));
    }

    [Fact]
    public void Another_pack_is_read_from_its_own_directory_and_declares_only_its_manifest()
    {
        var root = Pack("slice-pack", Required.Append("data/seed/items/gems"),
            Required.Append("data/seed/items/gems/a.json"));

        var pack = ContentPackSelection.Resolve(_exe, null, "slice-pack", "ignored");

        Assert.False(pack.IsDefault);
        Assert.Equal(root, pack.Root);
        Assert.True(pack.Declares("data/seed/items"));
        Assert.True(pack.Declares("data/seed/items/gems/a.json"));
        Assert.False(pack.Declares("data/seed/item"));
        Assert.False(pack.Declares("data/seed/dungeon"));
    }

    [Fact]
    public void An_unknown_pack_is_refused_by_name()
    {
        var ex = Assert.Throws<PackManifestException>(() => ContentPackSelection.Resolve(_exe, "no-such-pack-xyz"));
        Assert.Contains("no-such-pack-xyz", ex.Message);
    }

    [Fact]
    public void A_declared_corpus_that_is_not_shipped_is_refused_by_name()
    {
        Pack("broken-pack", Required.Append("data/seed/dungeon"), Required);

        var ex = Assert.Throws<PackManifestException>(() => ContentPackSelection.Resolve(_exe, "broken-pack"));
        Assert.Contains("data/seed/dungeon", ex.Message);
    }

    [Fact]
    public void A_pack_without_the_corpora_every_save_needs_is_refused_by_name()
    {
        Pack("nameless-pack", Required.Skip(1));

        var ex = Assert.Throws<PackManifestException>(() => ContentPackSelection.Resolve(_exe, "nameless-pack"));
        Assert.Contains("data/seed/narrative/_registry", ex.Message);
    }
}
