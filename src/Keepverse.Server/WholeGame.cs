using Keepverse.Band;
using Keepverse.Legion;
using Keepverse.Rpg;
using Keepverse.World;

namespace Keepverse.Server;

/// <summary>Every part of the game joined into one. Nobody else names them all, so what opens the whole game, a test too,
/// takes it from here.</summary>
public static class WholeGame
{
    /// <param name="content">The folder of the pack's records, with the land's in <c>world</c>.</param>
    public static Game In(string content, Func<ulong> newSeed)
    {
        var land = Path.Combine(content, "world");
        var (legion, altar, sets, band, world) = (new LegionPart(), new AltarPart(), new SetPart(), new BandPart(), WorldContent.Load(land));
        return new Game(RpgContent.Load(content, legion, altar, sets, band), newSeed, table => new LegionGamePart(legion, table), table => new AltarPart(altar, table), table => new SetPart(sets, table),
            LandPart.With(world), QuestPart.With(world, Path.Combine(land, "quests.json")), table => new BandGamePart(band, table));
    }
}
