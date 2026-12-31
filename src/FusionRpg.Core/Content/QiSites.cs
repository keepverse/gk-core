using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Content;

/// <summary>Qi site kind definition (blueprint `QiSiteKindDef`).</summary>
public sealed record QiSiteKindDef(string Id, string LabelKey, IReadOnlyList<string>? TerrainTags = null, string? Band = null);

/// <summary>Hero tile facts (blueprint `HeroTileLike`).</summary>
public sealed record HeroTileLike(int X, string? ZoneId = null, int? Y = null, int? Z = null, int? Level = null);

/// <summary>Standing environment at a hero tile (blueprint `StandingEnvironment`).</summary>
public sealed record StandingEnvironment(
    IReadOnlyList<string> TerrainTags,
    IReadOnlyDictionary<string, double> SiteTags,
    string? FieldBand = null);

/// <summary>
/// Qi site taxonomy + standing-environment resolution (blueprint `qi-sites.ts`).
/// Kind ids are taxonomy data owned here; instances live in world-sim state.
/// Expiry uses turns under D1(a) (blueprint minutes collapse at this seam).
/// </summary>
public static class QiSites
{
    public static readonly IReadOnlyList<QiSiteKindDef> Kinds = new[]
    {
        new QiSiteKindDef("extremeyin_hollow", "cultivation.site.extremeyin_hollow", Band: "barren"),
        new QiSiteKindDef("fire_vein", "cultivation.site.fire_vein", TerrainTags: new[] { "volcanic" }),
        new QiSiteKindDef("spirit_spring", "cultivation.site.spirit_spring", TerrainTags: new[] { "water" }, Band: "blessed"),
        new QiSiteKindDef("meditation_grotto", "cultivation.site.meditation_grotto", TerrainTags: new[] { "mountain" }),
        new QiSiteKindDef("swamp_miasma", "cultivation.site.swamp_miasma", TerrainTags: new[] { "swamp" }),
        new QiSiteKindDef("desert_ruin", "cultivation.site.desert_ruin", TerrainTags: new[] { "desert" }),
    };

    public static QiSiteKindDef? KindById(string id) => Kinds.FirstOrDefault(k => k.Id == id);

    static bool SiteMatches(QiSiteInstance site, HeroTileLike? heroTile, int? nowTurn)
    {
        if (site.ExpiresAtTurn is not null && nowTurn is not null && nowTurn.Value >= site.ExpiresAtTurn.Value)
            return false;
        if (site.X is not null)
        {
            if (heroTile is null) return false;
            if (site.ZoneId is not null && heroTile.ZoneId is not null && site.ZoneId != heroTile.ZoneId) return false;
            if (site.Z is not null && heroTile.Z is not null && site.Z != heroTile.Z) return false;
            if (site.Level is not null && heroTile.Level is not null && site.Level != heroTile.Level) return false;
            var radius = site.Radius ?? 0;
            var dx = Math.Abs(heroTile.X - site.X.Value);
            var dy = Math.Abs((heroTile.Y ?? 0) - (site.Y ?? 0));
            return Math.Max(dx, dy) <= radius;
        }
        if (site.ZoneId is not null) return heroTile?.ZoneId == site.ZoneId;
        return false;
    }

    public static StandingEnvironment ResolveStandingEnvironment(
        IReadOnlyList<string>? terrainTags,
        string? fieldBand,
        IReadOnlyList<QiSiteInstance>? sites,
        HeroTileLike? heroTile,
        int? nowTurn)
    {
        var tags = terrainTags is null ? new List<string>() : new List<string>(terrainTags);
        var siteTags = new Dictionary<string, double>(StringComparer.Ordinal);
        var band = fieldBand;
        if (sites is not null)
        {
            foreach (var site in sites)
            {
                if (!SiteMatches(site, heroTile, nowTurn)) continue;
                siteTags[$"site:{site.KindId}"] = 1;
                siteTags[$"site-inst:{site.Id}"] = 1;
                var kind = KindById(site.KindId);
                if (kind is null) continue;
                if (kind.TerrainTags is not null)
                {
                    foreach (var tag in kind.TerrainTags)
                    {
                        if (!tags.Contains(tag)) tags.Add(tag);
                    }
                }
                if (kind.Band is not null) band = kind.Band;
            }
        }
        return new StandingEnvironment(tags, siteTags, band);
    }
}
