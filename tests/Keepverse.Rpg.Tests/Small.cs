namespace Keepverse.Rpg.Tests;

/// <summary>A tiny game of round numbers: everyone has 100 health and 10 power, and every rule has one record that
/// shows it. The rules under test are the code's, so the content is not the real one.</summary>
static class Small
{
    public static readonly string Folder = Path.Combine(AppContext.BaseDirectory, "Fixture");
    public static readonly RpgRules Rules = new(RpgContent.Load(Folder));

    public static Build Hero(string nodes = "", string weapon = "club", int red = 1, string species = "kin.plain") =>
        Build.Of(Rules.Content, "Hero", species, 1, new Dictionary<string, int> { ["red"] = red, ["blue"] = 1 },
            nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), new[] { Item(weapon) });

    public static Item Item(string id, int level = 1, params string[] affixes) => new(id, "item." + id, Rarity.Plain, level, affixes);

    public static Build Foe(string species, int bodies = 1) => Build.Stack(Rules.Content, "foe." + species, 1, bodies, Side.Enemy);

    /// <summary>The stack that marches with this hero.</summary>
    public static Build Troop(Build hero) => Build.Stack(Rules.Content, "foe.post", 1, 3, Side.Warband, hero);
}
