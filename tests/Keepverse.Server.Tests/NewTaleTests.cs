using System.Text.Json;
using Keepverse.Band;
using Keepverse.Rpg;
using Xunit;

namespace Keepverse.Server.Tests;

/// <summary>What a new tale begins with, in the game the server plays.</summary>
[Trait("Category", "ContentVerdict")]
public class NewTaleTests
{
    /// <summary>A new player has chosen nothing yet, so the food and water the game gives them may not cost anybody a thing.</summary>
    [Fact]
    public void Nobody_sets_out_under_a_heavy_pack()
    {
        var game = WholeGame.In(Path.Combine(AppContext.BaseDirectory, "content"), () => 1);
        var c = game.Rules.Content;
        var laden = new List<string>();
        foreach (var p in c.Presets.All)
            foreach (var stack in c.Tuning.StartStacks)
            {
                var run = game.Send(null, "hero.create", JsonSerializer.SerializeToElement(new { name = p.Name, species = p.Species, weapon = p.Weapon, stack, attributes = p.Scores })).Run!;
                var burden = (BurdenView)game.Read(run, "burden").Value!;
                Assert.True(burden.Stores.Food >= 3 && burden.Stores.Water >= 2, $"{p.Id} with {stack}: food {burden.Stores.Food}, water {burden.Stores.Water}");
                Assert.Empty(burden.Ground);
                laden.AddRange(burden.Line.Where(b => b.Level.Id != burden.Levels[0].Id).Select(b => $"{p.Id} with {stack}: {b.Name} {b.Share}%"));
            }
        Assert.Empty(laden);
    }
}
