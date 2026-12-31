using FusionRpg.Contracts;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>Wire-shape parity for the T5.2 content contracts (blueprint `content.ts`).</summary>
public class ContentContractsTests
{
    [Fact]
    public void DangerTier_wire_names_roundtrip_and_rank_orders()
    {
        var names = new[] { "trivial", "low", "moderate", "high", "severe", "extreme" };
        for (var i = 0; i < names.Length; i++)
        {
            var name = names[i];
            var tier = (DangerTier)i;
            Assert.Equal(name, DangerTiers.NameOf(tier));
            Assert.True(DangerTiers.TryParse(name, out var parsed));
            Assert.Equal(tier, parsed);
            Assert.Equal(i, DangerTiers.Rank(tier));
        }
        Assert.False(DangerTiers.TryParse("legendary", out _));
        Assert.False(DangerTiers.TryParse(null, out _));
        Assert.False(DangerTiers.TryParse("High", out _));
    }

    [Fact]
    public void WorldScale_wire_names_and_biome_counts_match_blueprint()
    {
        Assert.Equal("small", WorldScales.NameOf(WorldScale.Small));
        Assert.Equal("medium", WorldScales.NameOf(WorldScale.Medium));
        Assert.Equal("large", WorldScales.NameOf(WorldScale.Large));
        Assert.True(WorldScales.TryParse("large", out var scale));
        Assert.False(WorldScales.TryParse("huge", out _));

        // SCALE_BIOME_COUNT verbatim from world-resolution.ts.
        Assert.Equal(1, WorldScales.BiomeCount(WorldScale.Small));
        Assert.Equal(2, WorldScales.BiomeCount(WorldScale.Medium));
        Assert.Equal(3, WorldScales.BiomeCount(WorldScale.Large));
    }
}
