using Xunit;

namespace Keepverse.Server.Tests;

/// <summary>Tales begun before a part kept what it keeps today go on, and every page of them opens. The game is the one the server
/// plays, so a new part is in it without a word here.</summary>
[Trait("Category", "ContentVerdict")]
public class OldSaveTests
{
    static string Beside(params string[] path) => Path.Combine(path.Prepend(AppContext.BaseDirectory).ToArray());

    [Theory]
    [InlineData("v1-battle")]
    [InlineData("v2-battle")]
    [InlineData("v4-after-a-loss")]
    [InlineData("v5-battle")]
    [InlineData("v6-battle")]
    [InlineData("v7-battle")]
    public void Every_page_of_an_old_tale_opens(string save)
    {
        var game = WholeGame.In(Beside("content"), () => 1);
        var run = game.Load(File.ReadAllText(Beside("Saves", save + ".json")));
        foreach (var page in new[] { "camp", "contracts", "hero", "tree", "compendium", "legion", "altar", "people", "burden", "market", "hauls", "lands", "quests", "road" })
            Assert.NotNull(game.Read(run, page).Value);
        Assert.Equal(game.Save(run), game.Save(game.Load(game.Save(run))));
    }
}
