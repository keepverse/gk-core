using FusionRpg.Contracts;
using FusionRpg.Core.StudioBag;
using FusionRpg.Core.StudioSheet;
using FusionRpg.Core.StudioWorld;
using Xunit;

namespace FusionRpg.Data.Tests;

// File-backed store (DataTestStore.CreateFileBacked): DiskSemantics by the substrate guard.
[Trait("Category", "DiskSemantics")]
public class StudioWorldBagStoreTests
{
    static StudioKeepversePack Pack()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var fixture = Path.Combine(dir.FullName, "tests", "FusionRpg.Core.Tests", "StudioSheet", "fixtures", "keepverse");
            if (Directory.Exists(fixture)) return StudioKeepversePackLoader.Load(fixture);
            dir = dir.Parent;
        }
        throw new InvalidOperationException("keepverse pack fixture root not found");
    }

    [Fact]
    public void WorldAndBag_surviveReopen()
    {
        using var store = DataTestStore.CreateFileBacked();
        var pack = Pack();
        var filled = StudioWorldEngine.Fill("session-a", new StudioWorldRegisterRequestDto
        {
            StartingNodeId = "home",
            SourceRevision = 1,
            Nodes = [new StudioWorldNodeDto { Id = "home", Name = "Home" }],
        }, pack, null);
        store.Store.SaveStudioWorld(filled.State!);
        store.Store.EnsureStudioBag("session-a", "pc-1");
        var added = StudioBagEngine.Add(
            store.Store.GetStudioBag("session-a", "pc-1")!,
            new StudioBagMutateRequestDto { ItemId = "keepverse.item.qi-vial", Quantity = 1 },
            pack);
        store.Store.SaveStudioBag(new StudioBagState
        {
            SessionId = "session-a",
            ActorId = "pc-1",
            Revision = added.Revision,
            Items = [new StudioBagItem { ItemId = "keepverse.item.qi-vial", Quantity = 1 }],
        });

        var reopened = store.Reopen();
        var world = reopened.GetStudioWorld("session-a");
        var bag = reopened.GetStudioBag("session-a", "pc-1");
        Assert.NotNull(world);
        Assert.Equal("Maps/All for One", world!.Nodes[0].MapRef);
        Assert.NotNull(bag);
        Assert.Equal(1, bag!.Items.Single().Quantity);
        Assert.Null(reopened.GetStudioWorld("session-b"));
        Assert.Null(reopened.GetStudioBag("session-b", "pc-1"));
    }
}
