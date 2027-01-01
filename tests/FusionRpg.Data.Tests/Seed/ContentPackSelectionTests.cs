using FusionRpg.Data.Seed;
using Xunit;

namespace FusionRpg.Data.Tests.Seed;

/// <summary>A host runs on a list of packs: each is read through its manifest, several become one content
/// tree, the first owns the save, and two packs that disagree refuse the boot by name.</summary>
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

    void Ship(string id, string rel, string json)
    {
        var full = Path.Combine(_exe, "packs", id, rel.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, json);
    }

    ContentPackSelection Resolve(params string?[] lists) =>
        ContentPackSelection.Resolve(_exe, Path.Combine(_exe, "composed"), lists);

    static string Read(ContentPackSelection packs, string rel) =>
        File.ReadAllText(Path.Combine(packs.Root, rel.Replace('/', Path.DirectorySeparatorChar)));

    [Theory]
    [InlineData(null)]
    [InlineData(" , ")]
    public void No_choice_loads_the_default_list_which_is_fantasy_alone(string? requested)
    {
        var root = Pack("fantasy", Required);

        var packs = Resolve(requested);

        Assert.Equal(new[] { "fantasy" }, packs.Ids);
        Assert.Equal(root, packs.Root);
    }

    [Fact]
    public void One_pack_is_read_from_its_own_directory_and_declares_only_its_manifest()
    {
        var root = Pack("slice-pack", Required.Append("data/seed/items/gems"),
            Required.Append("data/seed/items/gems/a.json"));

        var packs = Resolve(null, "slice-pack", "ignored");

        Assert.Equal(root, packs.Root);
        Assert.True(packs.Declares("data/seed/items"));
        Assert.True(packs.Declares("data/seed/items/gems/a.json"));
        Assert.False(packs.Declares("data/seed/item"));
        Assert.False(packs.Declares("data/seed/dungeon"));
    }

    [Fact]
    public void Several_packs_are_one_tree_and_the_first_owns_the_save()
    {
        Pack("base", Required.Append("data/seed/items/gems"), Required.Append("data/seed/items/gems/a.json"));
        Pack("extra", Required.Append("data/seed/items/gems").Append("data/seed/dungeon"),
            Required.Append("data/seed/items/gems/b.json").Append("data/seed/dungeon/d.json")
                .Append("data/seed/items/gems/_runs/scratch.json"));
        Ship("base", Required[0], """{"names":"base"}""");
        Ship("extra", Required[0], """{"names":"extra"}""");

        var packs = Resolve("base, extra");

        Assert.Equal(new[] { "base", "extra" }, packs.Ids);
        Assert.Equal("base", packs.Primary.Id);
        Assert.True(packs.Declares("data/seed/dungeon"));
        Assert.Equal("{}", Read(packs, "data/seed/items/gems/a.json"));
        Assert.Equal("{}", Read(packs, "data/seed/items/gems/b.json"));
        Assert.Contains("base", Read(packs, Required[0]));
        Assert.False(Directory.Exists(Path.Combine(packs.Root, "data", "seed", "items", "gems", "_runs")));
        Assert.Equal(packs.Root, Resolve("base+extra").Root); // unchanged packs are not built again
    }

    [Fact]
    public void An_added_pack_needs_no_save_registries_of_its_own()
    {
        Pack("base", Required);
        Pack("extra", new[] { "data/seed/dungeon/d.json" });

        Assert.True(Resolve("base,extra").Declares("data/seed/dungeon"));
    }

    [Fact]
    public void The_same_file_from_two_packs_is_merged_by_row_id()
    {
        const string units = "data/seed/legion/units.v1.json";
        Pack("base", Required.Append(units));
        Pack("extra", new[] { units });
        Ship("base", units, """{"_meta":{"by":"base"},"kind":"u","entries":[{"id":"base.a"}],"bands":{"1":{"hp":5}}}""");
        Ship("extra", units, """{"_meta":{"by":"extra"},"kind":"u","entries":[{"id":"extra.a"}],"bands":{"1":{"hp":5},"2":{"hp":9}}}""");

        using var doc = System.Text.Json.JsonDocument.Parse(Read(Resolve("base,extra"), units));

        Assert.Equal(new[] { "base.a", "extra.a" },
            doc.RootElement.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("id").GetString()));
        Assert.Equal(9, doc.RootElement.GetProperty("bands").GetProperty("2").GetProperty("hp").GetInt32());
        Assert.Equal("base", doc.RootElement.GetProperty("_meta").GetProperty("by").GetString());
    }

    [Theory]
    [InlineData("a.json", """{"entries":[{"id":"gem.x","v":1}]}""", "a.json", """{"entries":[{"id":"gem.x","v":2}]}""", "gem.x")]
    [InlineData("a.json", """{"bands":{"1":5}}""", "a.json", """{"bands":{"1":6}}""", "bands.1")]
    [InlineData("a.json", """{"entries":[{"id":"gem.x"}]}""", "b.json", """{"entries":[{"id":"gem.x"}]}""", "gem.x")]
    public void Two_packs_that_disagree_refuse_the_boot_and_leave_nothing_half_built(
        string firstFile, string first, string secondFile, string second, string named)
    {
        const string gems = "data/seed/items/gems/";
        Pack("base", Required.Append(gems + firstFile));
        Pack("extra", new[] { gems + secondFile });
        Ship("base", gems + firstFile, first);
        Ship("extra", gems + secondFile, second);

        var ex = Assert.Throws<PackManifestException>(() => Resolve("base,extra"));

        Assert.Contains("'base' and 'extra'", ex.Message);
        Assert.Contains(named, ex.Message);
        Assert.Empty(Directory.GetDirectories(Path.Combine(_exe, "composed", "base+extra")));
    }

    [Fact]
    public void A_pack_listed_twice_is_refused_by_name()
    {
        Pack("base", Required);
        Assert.Contains("'base' is listed twice", Assert.Throws<PackManifestException>(() => Resolve("base,base")).Message);
    }

    [Fact]
    public void An_unknown_pack_is_refused_by_name()
    {
        Pack("base", Required);
        Assert.Contains("no-such-pack-xyz", Assert.Throws<PackManifestException>(() => Resolve("base,no-such-pack-xyz")).Message);
    }

    [Fact]
    public void A_declared_corpus_that_is_not_shipped_is_refused_by_name()
    {
        Pack("broken-pack", Required.Append("data/seed/dungeon"), Required);
        Assert.Contains("data/seed/dungeon", Assert.Throws<PackManifestException>(() => Resolve("broken-pack")).Message);
    }

    [Fact]
    public void A_first_pack_without_what_every_save_needs_is_refused_by_name()
    {
        Pack("nameless-pack", Required.Skip(1));
        Assert.Contains("data/seed/narrative/_registry", Assert.Throws<PackManifestException>(() => Resolve("nameless-pack")).Message);
    }
}
