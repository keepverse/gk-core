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

    public static IReadOnlyDictionary<string, int> Scores(int might, int finesse, int wits, int vigour, int command) =>
        new Dictionary<string, int> { ["might"] = might, ["finesse"] = finesse, ["wits"] = wits, ["vigour"] = vigour, ["command"] = command };

    /// <summary>The stack a preset of this people brings.</summary>
    public static IReadOnlyList<Stack> StacksOf(string species)
    {
        var stack = Content.Presets.All.FirstOrDefault(p => p.Species == species)?.Stack ?? Content.Tuning.StartStacks[0];
        return new[] { new Stack("stack-1", stack, Content.StartBodies(species, stack)) };
    }

    public static Item Item(string id, int level, params string[] affixes) => new(id + level, id, Rarity.Plain, level, affixes);
}
