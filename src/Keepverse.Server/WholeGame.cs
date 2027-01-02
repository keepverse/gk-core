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
    /// <param name="more">Systems a tool adds to it; the game itself has none.</param>
    public static Game In(string content, Func<ulong> newSeed, params IActorPart[] more) => In(content, Path.Combine(content, "world"), newSeed, more);

    /// <param name="land">The folder of the land's records, where it lies elsewhere, as in the pack itself.</param>
    public static Game In(string content, string land, Func<ulong> newSeed, params IActorPart[] more)
    {
        var (legion, altar, wounds, pacts, patron, captures, fusion, outfits, companies, standard, sets, band) = (new LegionPart(), new AltarPart(), new WoundPart(), new PactPart(), new PatronPart(), new CapturePart(), new FusionPart(), new OutfitPart(), new CompanyPart(), new StandardPart(), new SetPart(), new BandPart());
        var world = WorldContent.Load(land);
        return new Game(RpgContent.Load(content, more.Concat(new IActorPart[] { legion, altar, wounds, pacts, patron, captures, fusion, outfits, companies, standard, sets, band }).ToArray()), newSeed, table => new LegionGamePart(legion, table), table => new AltarPart(altar, table),
            table => new RenownPart(table), table => new WoundPart(wounds, table), table => new PactPart(pacts, table), table => new PatronPart(patron, table), table => new CapturePart(captures, table), table => new FusionPart(fusion, table), table => new OutfitPart(outfits, table), table => new CompanyPart(companies, table), table => new StandardPart(standard, table), table => new SetPart(sets, table),
            LandPart.With(world), QuestPart.With(world, Path.Combine(land, "quests.json")), table => new BandGamePart(band, table), table => new RoadPart(band, table));
    }
}
