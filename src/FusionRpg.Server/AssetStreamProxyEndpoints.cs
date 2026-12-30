using System.Security.Cryptography;
using System.Text;

namespace FusionRpg.Server;

/// <summary>
/// Same-origin proxy for the asset-stream service contract (`/assets/{source}/...`,
/// ADR-0062 in the Studio tree): only the `vcmi` source is wired here, forwarded to
/// the live VCMI client's loopback HTTP API (`STORY_TELLER_ASSET_PORT`, default 8791).
/// The proxy owns no art and no decode — when VCMI is down the source answers 503
/// and boards fall back to their placeholders; when it is up, streamed .DEF frames
/// arrive byte-identical to the bridge's `/assets/vcmi/*` route.
///
/// Successful upstream responses are cached on disk in the *player's* data
/// directory (`FUSIONRPG_ASSET_CACHE`, else `$FUSIONRPG_DATA/asset-cache`, else
/// beside the executable): the bytes are the player's own game data decoded on
/// their machine, so caching them there is not distribution — the cache is never
/// committed or shipped. Once cached, frames keep serving even after VCMI exits.
/// `?nocache=1` bypasses the read (and refreshes the entry).
/// </summary>
public static class AssetStreamProxyEndpoints
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    static readonly object CacheWriteLock = new();

    public static string CacheRoot()
    {
        var explicitCache = Environment.GetEnvironmentVariable("FUSIONRPG_ASSET_CACHE");
        if (!string.IsNullOrWhiteSpace(explicitCache)) return explicitCache;
        var dataDir = Environment.GetEnvironmentVariable("FUSIONRPG_DATA");
        if (!string.IsNullOrWhiteSpace(dataDir)) return Path.Combine(dataDir, "asset-cache");
        return Path.Combine(AppContext.BaseDirectory, "asset-cache");
    }

    public static string CacheFileFor(string restPath)
    {
        var ext = restPath.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? ".png"
            : restPath.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? ".json"
            : ".bin";
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(restPath))).ToLowerInvariant();
        return Path.Combine(CacheRoot(), hash + ext);
    }

    static string ContentTypeFor(string path) =>
        path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? "image/png"
        : path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? "application/json; charset=utf-8"
        : "application/octet-stream";

    public static void MapAssetStreamProxy(this WebApplication app)
    {
        // Literal `vcmi` segment only: a wildcard {source} here would shadow the
        // web bundle's own wwwroot/assets/* files (observed live: every JS/CSS
        // request answered 400 and the page never booted).
        app.MapGet("/assets/vcmi/{**rest}", async (string rest, HttpContext ctx) =>
        {
            var source = "vcmi";
            var restPath = "/" + rest;
            var noCache = ctx.Request.Query["nocache"].ToString() == "1";
            var cacheFile = CacheFileFor(restPath);

            if (!noCache && File.Exists(cacheFile))
            {
                ctx.Response.Headers["X-Asset-Cache"] = "hit";
                ctx.Response.ContentType = ContentTypeFor(restPath);
                await ctx.Response.Body.WriteAsync(await File.ReadAllBytesAsync(cacheFile, ctx.RequestAborted), ctx.RequestAborted);
                return Results.Empty;
            }

            var port = 8791;
            if (int.TryParse(Environment.GetEnvironmentVariable("STORY_TELLER_ASSET_PORT"), out var envPort) && envPort > 0)
                port = envPort;
            var target = $"http://127.0.0.1:{port}{restPath}" + ctx.Request.QueryString.Value;
            try
            {
                using var upstream = await Http.GetAsync(target, ctx.RequestAborted);
                var bytes = await upstream.Content.ReadAsByteArrayAsync(ctx.RequestAborted);
                if (upstream.IsSuccessStatusCode)
                {
                    lock (CacheWriteLock)
                    {
                        Directory.CreateDirectory(CacheRoot());
                        var tmp = cacheFile + ".tmp";
                        File.WriteAllBytes(tmp, bytes);
                        File.Move(tmp, cacheFile, overwrite: true);
                    }
                    ctx.Response.Headers["X-Asset-Cache"] = "miss";
                }
                ctx.Response.StatusCode = (int)upstream.StatusCode;
                ctx.Response.ContentType = upstream.Content.Headers.ContentType?.ToString() ?? ContentTypeFor(restPath);
                await ctx.Response.Body.WriteAsync(bytes, ctx.RequestAborted);
                return Results.Empty;
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
            {
                return Results.Json(
                    new { error = "source_unavailable", source, detail = ex.Message },
                    statusCode: 503);
            }
        });
    }
}
