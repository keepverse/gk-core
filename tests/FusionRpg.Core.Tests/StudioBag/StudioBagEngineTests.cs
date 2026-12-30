using FusionRpg.Contracts;
using FusionRpg.Core.StudioBag;
using FusionRpg.Core.StudioSheet;
using Xunit;

namespace FusionRpg.Core.Tests.StudioBag;

public class StudioBagEngineTests
{
    static StudioKeepversePack Pack()
    {
        var root = Path.Combine(AppContext.BaseDirectory, "StudioSheet", "fixtures", "keepverse");
        if (!Directory.Exists(root))
            root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "StudioSheet", "fixtures", "keepverse"));
        return StudioKeepversePackLoader.Load(root);
    }

    [Fact]
    public void EmptyBag_startsAtRevisionOne()
    {
        var bag = StudioBagEngine.Empty("session-a", "pc-1");
        Assert.Equal(1, bag.Revision);
        Assert.Empty(bag.Items);
    }

    [Fact]
    public void AddThenRemove_updatesQuantityAndRevision()
    {
        var pack = Pack();
        var added = StudioBagEngine.Add(
            StudioBagEngine.Empty("session-a", "pc-1"),
            new StudioBagMutateRequestDto { ItemId = "keepverse.item.waystone-shard", Quantity = 2, ExpectedRevision = 1 },
            pack);
        Assert.True(added.Accepted);
        Assert.Equal(2, added.Revision);
        var next = new StudioBagState
        {
            SessionId = "session-a",
            ActorId = "pc-1",
            Revision = added.Revision,
            Items = [new StudioBagItem { ItemId = "keepverse.item.waystone-shard", Quantity = 2 }],
        };
        var removed = StudioBagEngine.Remove(
            next,
            new StudioBagMutateRequestDto { ItemId = "keepverse.item.waystone-shard", Quantity = 1, ExpectedRevision = 2 },
            pack);
        Assert.True(removed.Accepted);
        Assert.Equal(1, removed.Bag!.Items.Single().Quantity);
    }

    [Fact]
    public void UnknownItem_refuses()
    {
        var receipt = StudioBagEngine.Add(
            StudioBagEngine.Empty("session-a", "pc-1"),
            new StudioBagMutateRequestDto { ItemId = "pf2e.sword", Quantity = 1 },
            Pack());
        Assert.False(receipt.Accepted);
        Assert.Equal("unknown_item", receipt.Refusal!.Code);
    }
}
