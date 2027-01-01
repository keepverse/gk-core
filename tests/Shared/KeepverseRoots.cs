// The three roots a test resolves a path from: content, core, workspace.
// Resolver contract: tasks/keepverse-split-plan.md "Resolver contract". Same rules as
// gk-forge/tools/seedsmith/seedsmith/workspace_roots.py and scripts/lib/KeepverseRoots.ps1: the KEEPVERSE_*_ROOT env
// override wins; otherwise walk up from the test binary to the first legacy repo (FusionRpg.slnx next to
// gk-data/packs/sunpetal/data/seed/) or Keepverse workspace (gk-core/ next to gk-data/). Nothing found throws.
//
// Compiled into every *.Tests project by Directory.Build.props (linked, not copied).

#nullable enable

using System;
using System.IO;
using System.Runtime.CompilerServices;

namespace FusionRpg.TestSupport;

internal static class KeepverseLayout
{
    // The full corpus engine tests read; the same value as KeepverseRoots.CorpusPack.
    internal const string CorpusPack = "sunpetal";

    internal static (bool Legacy, string Root) Find(string? start = null)
    {
        var d = new DirectoryInfo(start ?? AppContext.BaseDirectory);
        while (d != null)
        {
            // Two markers, not one - the same rule as src/FusionRpg.Core/Workspace/KeepverseRoots.cs
            // and the three Python copies, because this is a fourth copy of the same contract and it is
            // the one most tests actually call. A split repository satisfies the one-marker probe BY
            // ITSELF: gk-forge owns its own FusionRpg.slnx and its own
            // data/seed/creatures/{_generated,_registry}, because the split left a repository's
            // generator inputs where the generator is. Walking up from a test binary under gk-forge
            // stopped at gk-forge and reported Legacy=true.
            //
            // The two C# fixtures that plant a legacy layout - KeepverseRootsTests.LegacyLayout and
            // SeedImportRunnerFindUpTests.LegacyLayout - ALREADY create data/tuning beside data/seed,
            // so neither needed changing. That is worth stating: they were right and the probe was
            // wrong, which is the opposite of the usual fixture-drift story.
            if (File.Exists(Path.Combine(d.FullName, "FusionRpg.slnx")) &&
                Directory.Exists(Path.Combine(d.FullName, "data", "seed")) &&
                Directory.Exists(Path.Combine(d.FullName, "data", "tuning")))
                return (true, d.FullName);
            if (Directory.Exists(Path.Combine(d.FullName, "gk-core")) &&
                Directory.Exists(Path.Combine(d.FullName, "gk-data")))
                return (false, d.FullName);
            d = d.Parent;
        }
        throw new DirectoryNotFoundException($"No legacy repo or Keepverse workspace above '{start ?? AppContext.BaseDirectory}'.");
    }

    internal static string? Env(string name) =>
        Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
}

/// <summary>A server booted inside a test runs on the corpus the tests read, not on the packs a player
/// gets by default.</summary>
internal static class TestHostPacks
{
    [ModuleInitializer]
    internal static void Select()
    {
        if (KeepverseLayout.Env("KEEPVERSE_PACKS") is null)
            Environment.SetEnvironmentVariable("KEEPVERSE_PACKS", KeepverseLayout.CorpusPack);
    }
}

/// <summary>Root that repo-relative content paths (gk-data/packs/sunpetal/data/seed, gk-data/packs/sunpetal/data/generated, content) resolve from.</summary>
internal static class ContentRoot
{
    internal static string Path => Resolve();

    internal static string Resolve(string? start = null)
    {
        if (KeepverseLayout.Env("KEEPVERSE_CONTENT_ROOT") is { } env) return env;
        var (legacy, root) = KeepverseLayout.Find(start);
        if (legacy) return root;
        var pack = System.IO.Path.Combine(root, "gk-data", "packs", KeepverseLayout.Env("KEEPVERSE_PACK") ?? KeepverseLayout.CorpusPack);
        if (!Directory.Exists(pack)) throw new DirectoryNotFoundException($"Content pack '{pack}' does not exist.");
        return pack;
    }
}

/// <summary>Root of the engine repo: src/, tests/, gk-core/data/tuning/.</summary>
internal static class CoreRoot
{
    internal static string Path => Resolve();

    internal static string Resolve(string? start = null)
    {
        if (KeepverseLayout.Env("KEEPVERSE_CORE_ROOT") is { } env) return env;
        var (legacy, root) = KeepverseLayout.Find(start);
        return legacy ? root : System.IO.Path.Combine(root, "gk-core");
    }
}

/// <summary>Root holding docs/ and tasks/.</summary>
internal static class WorkspaceRoot
{
    internal static string Path => Resolve();

    internal static string Resolve(string? start = null) =>
        KeepverseLayout.Env("KEEPVERSE_WORKSPACE_ROOT") ?? KeepverseLayout.Find(start).Root;
}
