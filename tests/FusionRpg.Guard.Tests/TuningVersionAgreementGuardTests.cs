using System.Text.RegularExpressions;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Guard.Tests;

/// <summary>
/// Every reader of a tuning domain names the same version. When one reader stays behind after a publish,
/// the retune reaches some code paths and not others, and nothing fails.
/// </summary>
public class TuningVersionAgreementGuardTests
{
    static readonly string[] ReaderRoots =
    {
        Path.Combine(KeepverseRoots.Core(), "src"),
        Path.Combine(KeepverseRoots.Core(), "..", "gk-forge", "tools", "seedsmith", "seedsmith"),
    };

    [Theory]
    [InlineData("action-base")]
    [InlineData("action-rungs")]
    [InlineData("element-catalog")]
    public void All_readers_name_one_version(string domain)
    {
        var literal = new Regex($@"\b{Regex.Escape(domain)}\.v(\d+)\.json(?=[""'])");
        var versions = ReaderRoots.Where(Directory.Exists)
            .SelectMany(root => Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories))
            .Where(f => Path.GetExtension(f) is ".cs" or ".py")
            .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .SelectMany(File.ReadLines)
            .Where(line => !line.TrimStart().StartsWith("//") && !line.TrimStart().StartsWith('#'))
            .SelectMany(line => literal.Matches(line).Select(m => m.Groups[1].Value))
            .ToHashSet();

        Assert.True(versions.Count == 1, $"{domain} is read at versions: {string.Join(", ", versions)}");
    }
}
