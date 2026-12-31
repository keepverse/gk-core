using FusionRpg.Core.WorldSim;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// Kernel-side registration for the simulation snapshot kind. The definition
/// itself lives here because FusionRpg.Core must not reference the kernel
/// (dependency direction Data -> Core); payload validation stays in Core.
/// </summary>
public static class SimulationKindRegistration
{
    public static KindDefinition SnapshotKindDefinition() => new(
        SimulationSnapshotKind.SnapshotKind,
        SimulationSnapshotKind.Owner,
        SimulationSnapshotKind.KindSchemaVersion,
        (data, _) => SimulationSnapshotKind.Validate(data));
}
