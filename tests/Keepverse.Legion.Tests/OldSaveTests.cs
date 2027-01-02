using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>Tales begun before a part kept what it keeps today go on, and every page of them opens.</summary>
[Trait("Category", "ContentVerdict")]
public class OldSaveTests
{
    [Theory]
    [InlineData("v1-battle")]
    [InlineData("v2-battle")]
    [InlineData("v4-after-a-loss")]
    public void Every_page_of_an_old_tale_opens(string save)
    {
        var (legion, altar) = (new LegionPart(), new AltarPart());
        var game = new Game(RpgContent.Load(Pack.Folder, legion, altar), () => 1, t => new LegionGamePart(legion, t), t => new AltarPart(altar, t));
        var run = game.Load(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saves", save + ".json")));
        foreach (var page in new[] { "camp", "contracts", "hero", "tree", "compendium", "legion", "altar", "people" })
            Assert.NotNull(game.Read(run, page).Value);
        Assert.Equal(game.Save(run), game.Save(game.Load(game.Save(run))));
    }
}
