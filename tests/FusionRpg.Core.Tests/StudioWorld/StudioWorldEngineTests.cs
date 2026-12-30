using FusionRpg.Contracts;
using FusionRpg.Core.StudioSheet;
using FusionRpg.Core.StudioWorld;
using Xunit;

namespace FusionRpg.Core.Tests.StudioWorld;

public class StudioWorldEngineTests
{
    static StudioKeepversePack Pack()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "StudioSheet", "fixtures", "keepverse");
        if (!Directory.Exists(root))
            root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "StudioSheet", "fixtures", "keepverse"));
        return StudioKeepversePackLoader.Load(root);
    }

    static StudioWorldRegisterRequestDto Request() => new()
    {
        StartingNodeId = "home",
        SourceRevision = 3,
        Nodes =
        [
            new StudioWorldNodeDto { Id = "home", Name = "Home" },
            new StudioWorldNodeDto { Id = "gate", Links = ["home"] },
        ],
    };

    [Fact]
    public void Fill_isDeterministic_andFillsMissingBiomeDangerAndMap()
    {
        var pack = Pack();
        var first = StudioWorldEngine.Register("session-a", Request(), pack, null);
        var second = StudioWorldEngine.Register("session-a", Request(), pack, null);
        Assert.True(first.Accepted);
        Assert.Equal(first.World!.Nodes[0].Biome, second.World!.Nodes[0].Biome);
        Assert.Equal("Maps/All for One", first.World.Nodes[0].MapRef);
        Assert.False(string.IsNullOrWhiteSpace(first.World.Nodes[1].Biome));
        Assert.Contains(first.World.Nodes[1].AutoFilled, row => row.Path.Contains("biome", StringComparison.Ordinal));
        Assert.Equal("gate", first.World.Nodes[1].Name);
    }

    [Fact]
    public void Register_sameAuthoredMap_isIdempotent()
    {
        var pack = Pack();
        var filled = StudioWorldEngine.Fill("session-a", Request(), pack, null);
        var again = StudioWorldEngine.Fill("session-a", Request(), pack, filled.State);
        Assert.True(again.Receipt.Accepted);
        Assert.Equal(1, again.State!.Revision);
    }

    [Fact]
    public void UnknownBiome_refuses()
    {
        var receipt = StudioWorldEngine.Register("session-a", new StudioWorldRegisterRequestDto
        {
            StartingNodeId = "home",
            Nodes = [new StudioWorldNodeDto { Id = "home", Biome = "lava" }],
        }, Pack(), null);
        Assert.False(receipt.Accepted);
        Assert.Equal("unknown_biome", receipt.Refusal!.Code);
    }
}
