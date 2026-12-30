using FusionRpg.Core.Battle;
using FusionRpg.Core.Battle.Legion;
using FusionRpg.Data.Seed;

namespace FusionRpg.Server;

/// <summary>
/// Legion vertical-slice surface (fantasy pack): list a pack's legion units and run a
/// headless auto-battle over HTTP. The endpoint owns IO only (find pack, read its
/// legion corpus); legality is `LegionUnitCatalog`, the battle is
/// `BattleEngine.LegionBattle` — no rule lives here.
/// </summary>
public static class LegionBattleEndpoints
{
    public sealed record StackRequest(string UnitId, long Count);
    public sealed record BattleRequest(
        IReadOnlyList<StackRequest>? Squad,
        IReadOnlyList<StackRequest>? Wave,
        ulong? Seed,
        string? Pack);

    static string ResolvePackId(string? requested) =>
        !string.IsNullOrWhiteSpace(requested) ? requested
        : !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("FUSIONRPG_PACK"))
            ? Environment.GetEnvironmentVariable("FUSIONRPG_PACK")!
            : "fantasy";

    static (LegionUnitCatalog? Catalog, string? Error) LoadCatalog(string? requestedPack)
    {
        var packId = ResolvePackId(requestedPack);
        var packRoot = SeedImportRunner.FindPackRoot(AppContext.BaseDirectory, packId);
        if (packRoot is null) return (null, $"pack '{packId}' not found (no pack.json)");
        var legion = Path.Combine(packRoot, "data", "seed", "legion");
        try
        {
            var catalog = LegionUnitCatalog.LoadText(
                File.ReadAllText(Path.Combine(legion, "units.v1.json")),
                File.ReadAllText(Path.Combine(legion, "actions.v1.json")),
                File.ReadAllText(Path.Combine(legion, "_registry", "ability-vocab.v1.json")),
                File.ReadAllText(Path.Combine(legion, "_tuning", "tier-bands.v1.json")));
            return (catalog, null);
        }
        catch (Exception ex) when (ex is IOException or LegionCatalogException or System.Text.Json.JsonException)
        {
            return (null, $"pack '{packId}' legion corpus rejected: {ex.Message}");
        }
    }

    public static void MapLegionBattle(this WebApplication app)
    {
        app.MapGet("/api/legion/units", (string? pack) =>
        {
            var (catalog, error) = LoadCatalog(pack);
            if (catalog is null) return Results.BadRequest(new { error });
            return Results.Ok(catalog.Units.Select(u => new
            {
                u.Id, u.Name, u.Tier, u.Role, u.Size, u.Flying, u.RetaliationCount,
                u.Band.Hp, u.Band.Attack, u.Band.Defense, u.Band.DamageMin, u.Band.DamageMax,
                u.Band.Speed, u.Band.Shots,
                Abilities = u.Abilities.Select(a => a.Id).ToArray(),
            }));
        });

        app.MapPost("/api/legion/battle", (BattleRequest req) =>
        {
            if (req.Squad is null || req.Wave is null)
                return Results.BadRequest(new { error = "squad and wave are required" });
            var (catalog, error) = LoadCatalog(req.Pack);
            if (catalog is null) return Results.BadRequest(new { error });
            try
            {
                var result = BattleEngine.LegionBattle.Play(
                    catalog,
                    req.Squad.Select(s => new BattleEngine.LegionStackChoice(s.UnitId, s.Count)).ToArray(),
                    req.Wave.Select(s => new BattleEngine.LegionStackChoice(s.UnitId, s.Count)).ToArray(),
                    req.Seed ?? 42);
                return Results.Ok(new
                {
                    result.VictorSide, result.Rounds, result.Log,
                    Actors = result.Actors.Select(a => new
                    {
                        a.Key, a.Side, a.UnitId, a.UnitsRemaining, a.HpRemaining, a.Survived,
                        Footprint = a.Footprint.Select(h => new { col = h.Col, row = h.Row }).ToArray(),
                    }),
                });
            }
            catch (Exception ex) when (ex is ArgumentException or LegionCatalogException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        });
    }
}
