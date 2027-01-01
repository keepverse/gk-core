using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Guard.Tests;

/// <summary>
/// A player's Commander and UniqueCreature allocations are written only through the priced gate
/// (<c>RpgStore.TryReallocate</c>), so a free respec cannot come back by another path.
/// </summary>
public class AllocationWriterGuardTests
{
    static readonly string[] AllowedRelativePaths =
    {
        "src/FusionRpg.Data/Sqlite/RpgStore.AllocationRespec.cs",
        "src/FusionRpg.Data/Sqlite/RpgStore.Aptitudes.cs",
        "src/FusionRpg.Server/DerivedAuditActor.cs",
    };

    [Fact]
    public void No_file_outside_the_allowlist_writes_the_Commander_or_UniqueCreature_scope_directly()
    {
        var root = RepoRoot();
        var src = Path.Combine(root, "src");
        var offenders = new List<string>();

        foreach (var file in Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories))
        {
            if (IsBuildOutput(file)) continue;

            var rel = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (AllowedRelativePaths.Contains(rel, StringComparer.Ordinal)) continue;

            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                var line = lines[i];
                var writesAllocation = line.Contains("SaveAllocation(", StringComparison.Ordinal)
                    || line.Contains("SaveAllocationUnlocked(", StringComparison.Ordinal);
                if (!writesAllocation) continue;

                var namesGuardedScope = line.Contains("AllocationScope.Commander", StringComparison.Ordinal)
                    || line.Contains("AllocationScope.UniqueCreature", StringComparison.Ordinal);
                if (!namesGuardedScope) continue;

                offenders.Add($"{rel}:{i + 1}: {line.Trim()}");
            }
        }

        Assert.True(offenders.Count == 0,
            "outside the allowlist, no file may write the Commander/UniqueCreature allocation scope " +
            "directly -- go through RpgStore.TryReallocate(Unlocked) instead. Offenders:\n" +
            string.Join("\n", offenders));
    }

    static bool IsBuildOutput(string path)
    {
        var sep = Path.DirectorySeparatorChar;
        return path.Contains($"{sep}bin{sep}", StringComparison.Ordinal)
            || path.Contains($"{sep}obj{sep}", StringComparison.Ordinal);
    }

    static string RepoRoot()
    {
        return KeepverseRoots.Core();
    }
}
