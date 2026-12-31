using System.Reflection;
using System.Runtime.Loader;

namespace FusionRpg.Server.Bridges;

/// <summary>
/// Loads the bridges installed beside this server, if any. A bridge connects Keepverse to another
/// program and lives in its own repository; this server names none of them and runs the same with none
/// ("Keepverse vision", decisions/repo-tooling.md).
///
/// <para><b>The contract is ASP.NET Core's own.</b> A bridge is a directory <c>bridges/&lt;Name&gt;/</c>
/// holding <c>&lt;Name&gt;.dll</c>, and that assembly names its entry point with
/// <see cref="HostingStartupAttribute"/>. So a bridge needs no reference to this repository either.</para>
///
/// <para>A bridge that does not load is reported and skipped. An optional part must not be able to stop
/// the game from starting.</para>
/// </summary>
public static class OptionalBridges
{
    /// <summary><c>KEEPVERSE_BRIDGES</c>, else <c>bridges</c> beside the exe.</summary>
    public static string Directory() =>
        Environment.GetEnvironmentVariable("KEEPVERSE_BRIDGES") is { Length: > 0 } configured
            ? configured
            : Path.Combine(AppContext.BaseDirectory, "bridges");

    public static void LoadInto(IWebHostBuilder host, string directory, Action<string> log)
    {
        if (!System.IO.Directory.Exists(directory)) return;

        foreach (var bridge in System.IO.Directory.EnumerateDirectories(directory).OrderBy(d => d, StringComparer.Ordinal))
        {
            var name = Path.GetFileName(bridge);
            try
            {
                Start(AssemblyLoadContext.Default.LoadFromAssemblyPath(
                    Path.GetFullPath(Path.Combine(bridge, name + ".dll"))), host);
                log($"[bridge] {name} loaded");
            }
            catch (Exception ex)
            {
                log($"[bridge] {name} was NOT loaded, continuing without it: {ex.Message}");
            }
        }
    }

    public static void Start(Assembly bridge, IWebHostBuilder host)
    {
        var entryPoints = bridge.GetCustomAttributes<HostingStartupAttribute>().ToList();
        if (entryPoints.Count == 0)
            throw new InvalidOperationException("it declares no [assembly: HostingStartup]");
        foreach (var entryPoint in entryPoints)
            ((IHostingStartup)Activator.CreateInstance(entryPoint.HostingStartupType)!).Configure(host);
    }
}
