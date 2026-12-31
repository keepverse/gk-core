using FusionRpg.Data.Seed;

namespace FusionRpg.Server.ContentPacks;

/// <summary>
/// Answers for the features the selected pack does not ship. Their catalogs were never configured, so
/// without this a request would fail inside whichever catalog it touched first; with it the caller gets
/// one 404 that names the feature, the pack and the missing corpus.
/// </summary>
public static class PackFeatureGate
{
    /// <summary>One feature: the corpus it cannot work without, and the routes it owns.</summary>
    public sealed record Feature(string Id, string Corpus, params string[] Routes);

    public static readonly IReadOnlyList<Feature> Features = new Feature[]
    {
        new("creatures", "data/generated/creatures",
            "/api/creatures", "/api/fusion", "/api/contracts", "/api/patron", "/api/expeditions",
            "/api/species-build", "/api/zomboss", "/api/aptitudes/species"),
        new("dungeon", "data/seed/dungeon", "/api/delve", "/api/delve-battle"),
        new("items", "data/seed/items", "/api/items"),
        new("passive-tree", "data/generated/passive-tree", "/api/passive-tree"),
        new("structures", "data/seed/structures", "/api/world"),
    };

    public static IReadOnlyList<Feature> Missing(ContentPackSelection pack) =>
        Features.Where(f => !pack.Declares(f.Corpus)).ToList();

    public static void UsePackFeatureGate(this WebApplication app, ContentPackSelection pack)
    {
        var missing = Missing(pack);
        if (missing.Count == 0) return;

        app.Use(async (context, next) =>
        {
            var feature = missing.FirstOrDefault(f =>
                f.Routes.Any(r => context.Request.Path.StartsWithSegments(r, StringComparison.OrdinalIgnoreCase)));
            if (feature is null)
            {
                await next(context);
                return;
            }

            context.Response.StatusCode = StatusCodes.Status404NotFound;
            await context.Response.WriteAsJsonAsync(new
            {
                error = "feature-not-in-pack",
                feature = feature.Id,
                pack = pack.Id,
                needs = feature.Corpus,
            });
        });
    }
}
