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
        var (legion, altar, band) = (new LegionPart(), new AltarPart(), new BandPart());
        return new Game(RpgContent.Load(content, legion, altar, band), newSeed, table => new LegionGamePart(legion, table), table => new AltarPart(altar, table),
            LandPart.With(WorldContent.Load(Path.Combine(content, "world"))), table => new BandGamePart(band, table));
    }
}
