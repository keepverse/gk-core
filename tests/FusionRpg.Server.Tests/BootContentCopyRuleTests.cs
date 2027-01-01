using System.Text.RegularExpressions;
using FusionRpg.Core.Workspace;
using FusionRpg.Data.Seed;
using Xunit;

namespace FusionRpg.Server.Tests;

/// <summary>
/// A published server has only what its build shipped, while a test host can walk up into the workspace
/// and find everything. So a boot read nothing ships passes every in-process test and fails, often
/// silently, on a player's machine. These tests join what the server reads to what ships it: a file
/// beside the exe needs a copy rule in the csproj, and pack content needs a manifest that declares it.
///
/// <para>They assert the contract, never a count or a list: adding content must not fail them.</para>
/// </summary>
public class BootContentCopyRuleTests
{
    static string ServerDir => Path.Combine(KeepverseRoots.Core(), "src", "FusionRpg.Server");
    static string ProgramSource() => File.ReadAllText(Path.Combine(ServerDir, "Program.cs"));
    static string CsprojSource() => File.ReadAllText(Path.Combine(ServerDir, "FusionRpg.Server.csproj"));

    static PackManifest CorpusManifest() =>
        PackManifestLoader.LoadText(File.ReadAllText(Path.Combine(KeepverseRoots.Content(), "pack.json")));

    /// <summary>Every <c>Path.Combine(root, "a", "b", ...)</c> literal under <paramref name="root"/>,
    /// wrapped calls included, as a slash path.</summary>
    static IReadOnlyList<string> Reads(string source, string root) =>
        Regex.Matches(source, @"Path\.Combine\(\s*" + Regex.Escape(root) + @"\s*(?<segments>(?:,\s*""[^""]*"")+)")
            .Select(call => string.Join('/', Regex.Matches(call.Groups["segments"].Value, @"""(?<s>[^""]*)""")
                .Select(m => m.Groups["s"].Value)))
            .Distinct(StringComparer.Ordinal)
            .ToList();

    /// <summary>The folder next to the exe each copy rule fills.</summary>
    static IReadOnlyList<string> CopiedFolders(string csproj) =>
        Regex.Matches(csproj, @"<Link>(?<l>[^<%]+)%").Select(m => m.Groups["l"].Value.Replace('\\', '/').TrimEnd('/')).ToList();

    static bool Covered(string path, IEnumerable<string> folders) =>
        folders.Any(f => path == f || path.StartsWith(f + "/", StringComparison.Ordinal));

    [Fact]
    public void Everything_read_beside_the_exe_has_a_copy_rule_and_is_really_there()
    {
        var reads = Reads(ProgramSource(), "AppContext.BaseDirectory")
            .Where(p => p.StartsWith("data/tuning", StringComparison.Ordinal) || p.StartsWith("content/", StringComparison.Ordinal))
            .ToList();
        Assert.NotEmpty(reads); // a pattern that stopped matching would otherwise pass vacuously

        var folders = CopiedFolders(CsprojSource());
        Assert.Empty(reads.Where(p => !Covered(p, folders)));
        Assert.Empty(reads.Where(p =>
        {
            var full = Path.Combine(AppContext.BaseDirectory, p.Replace('/', Path.DirectorySeparatorChar));
            return !File.Exists(full) && !Directory.Exists(full);
        }));
    }

    [Fact]
    public void No_server_code_reads_pack_content_beside_the_exe()
    {
        // Packs live under packs/<id> or in a composed tree, so such a read finds nothing and, where it is
        // guarded by Exists, says nothing.
        var offenders = Directory.EnumerateFiles(ServerDir, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar))
            .SelectMany(f => Reads(File.ReadAllText(f), "AppContext.BaseDirectory").Select(p => (File: Path.GetFileName(f), Path: p)))
            .Where(r => r.Path.StartsWith("data/seed", StringComparison.Ordinal) || r.Path.StartsWith("data/generated", StringComparison.Ordinal));
        Assert.Empty(offenders);
    }

    [Fact]
    public void Everything_read_from_the_packs_is_declared_by_the_full_corpus_manifest()
    {
        var reads = Reads(ProgramSource(), "contentPack.Root");
        Assert.NotEmpty(reads);

        var declared = CorpusManifest().Corpora.Select(c => c.Path).ToList();
        Assert.Empty(reads.Where(p => !Covered(p, declared)));
    }

    [Fact]
    public void Every_seed_folder_the_boot_import_sweeps_is_declared_by_the_full_corpus_manifest()
    {
        // An undeclared folder is left out of a composed tree, and the import would report success on a
        // partial one.
        var swept = SeedScanner.OwnedFolders.Select(f => "data/seed/" + f).ToList();
        Assert.NotEmpty(swept);

        var declared = CorpusManifest().Corpora.Select(c => c.Path).ToList();
        Assert.Empty(swept.Where(p => !Covered(p, declared)));
    }

    [Fact]
    public void The_build_ships_the_default_packs_and_leaves_out_the_same_folders_as_the_composer()
    {
        var csproj = CsprojSource();
        Assert.Contains($">{string.Join('+', KeepverseRoots.DefaultPacks)}</KeepversePacks>", csproj);
        foreach (var pack in KeepverseRoots.DefaultPacks)
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "packs", pack, "pack.json")), pack);

        var left = Regex.Matches(csproj, @"/\*\*/(?<d>_[a-z]+)/\*\*").Select(m => m.Groups["d"].Value);
        Assert.Equal(ContentPackComposer.WorkingFolders.Order(StringComparer.Ordinal), left.Order(StringComparer.Ordinal));
    }
}
