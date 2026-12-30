using System.Runtime.CompilerServices;
using FusionRpg.Core.Aura;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Core.Tests.Aura;

internal static class AuraContentTestBootstrap
{
    [ModuleInitializer]
    public static void Init() =>
        AuraContentCatalog.Configure(AuraContentLoader.Parse(
            File.ReadAllText(Path.Combine(KeepverseRoots.Core(), "data", "tuning", "aura-content.v1.json"))));
}
