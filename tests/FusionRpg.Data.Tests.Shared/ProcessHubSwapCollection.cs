using Xunit;

namespace FusionRpg.Data.Tests;

/// <summary>
/// One serialization group for every class that swaps a process-wide tuning/commander
/// hub mid-test or reads one another class may swap: <c>ProgressionTuningHub</c>
/// (<c>EmpireLevelTests</c>, <c>EmpireFreeRespecTests</c>, <c>UniqueActorStoreTests</c>),
/// <c>CommanderDirectoryHub</c> (<c>CommanderSeatTests</c>, <c>ParentOfTests</c>,
/// <c>CommanderRoleTests</c>, <c>CreatureLawnDeployCommanderRefusalTests</c>), and the
/// lawn-attrition hub (<c>LawnDeathCacheTests</c>, <c>LawnPermadeathGateTests</c>,
/// <c>CorpseCacheTests</c>). A test class may belong to only one xUnit collection, so
/// the former per-hub collections merge here: parallel swaps were observed 2026-12-31
/// as `seat.notAtBase` vs `seat.notCommander` flakes and a species-levelled empire
/// that never credited its empire level.
/// </summary>
[CollectionDefinition(Name)]
public sealed class ProcessHubSwapCollection
{
    public const string Name = "ProcessHubSwap";
}
