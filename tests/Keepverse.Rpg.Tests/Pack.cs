using Keepverse.Band;

namespace Keepverse.Rpg.Tests;

/// <summary>The real content of the game, for checks of the content itself. It says what bodies carry, so it needs the part that
/// knows what carrying is.</summary>
static class Pack
{
    public static readonly string Folder = Path.Combine(FusionRpg.TestSupport.KeepverseLayout.Find().Root, "gk-data", "packs", "fantasy", "data", "rpg");
    public static readonly BandPart Band = new();
    public static readonly RpgRules Rules = new(RpgContent.Load(Folder, Band));
    public static RpgContent Content => Rules.Content;

    /// <summary>One point in everything but these, as "might 4, vigor 3".</summary>
    public static IReadOnlyDictionary<string, int> Scores(string but = "")
    {
        var scores = Content.Attributes.All.ToDictionary(a => a.Id, _ => 1);
        foreach (var x in but.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(x => x.Split(' '))) scores[x[0]] = scores.ContainsKey(x[0]) ? int.Parse(x[1]) : throw new ArgumentException(x[0]);
        return scores;
    }

    /// <summary>The scores of a beginner who spent every point: those of a preset.</summary>
    public static IReadOnlyDictionary<string, int> Ram => Content.Presets["preset.ram"].Scores;

    /// <summary>Enough of everything to pay any price of the pack.</summary>
    public static IReadOnlyDictionary<string, int> Plenty => Content.Goods.All.ToDictionary(g => g.Id, _ => 99);

    /// <summary>The stack a preset of this people brings.</summary>
    public static IReadOnlyList<Stack> StacksOf(string species)
    {
        var stack = Content.Presets.All.FirstOrDefault(p => p.Species == species)?.Stack ?? Content.Tuning.StartStacks[0];
        return new[] { new Stack("stack-1", stack, Content.StartBodies(species, stack)) };
    }

    public static Item Item(string id, int level, params string[] affixes) => new(id + level, id, Rarity.Plain, level, affixes);
}
