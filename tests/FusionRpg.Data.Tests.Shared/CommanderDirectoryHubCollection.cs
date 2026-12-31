using Xunit;

namespace FusionRpg.Data.Tests;

/// <summary>
/// Serializes every class that swaps the process-wide <c>CommanderDirectoryHub</c> in
/// setup/teardown (<c>CommanderSeatTests</c>, <c>ParentOfTests</c>, <c>CommanderRoleTests</c>,
/// <c>CreatureLawnDeployCommanderRefusalTests</c>). Without this they run in parallel
/// collections and one class's <c>Configure</c> lands inside another's assertions —
/// observed 2026-12-31 as `seat.notAtBase` vs `seat.notCommander` flakes after the
/// DataSlow split changed suite timing. Same shape as
/// <c>LawnAttritionTuningCollection</c>.
/// </summary>
[CollectionDefinition(Name)]
public sealed class CommanderDirectoryHubCollection
{
    public const string Name = "CommanderDirectoryHub";
}
