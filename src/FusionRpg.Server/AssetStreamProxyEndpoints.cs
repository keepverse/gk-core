namespace FusionRpg.Server;

/// <summary>
/// Same-origin proxy for the asset-stream service contract (`/assets/{source}/...`,
/// ADR-0062 in the Studio tree): only the `vcmi` source is wired here, forwarded to
/// the live VCMI client's loopback HTTP API (`STORY_TELLER_ASSET_PORT`, default 8791).
/// The proxy owns no art and no decode — when VCMI is down the source answers 503
/// and boards fall back to their placeholders; when it is up, streamed .DEF frames
/// arrive byte-identical to the bridge's `/assets/vcmi/*` route.
/// </summary>
public static class AssetStreamProxyEndpoints
{
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public static void MapAssetStreamProxy(this WebApplication app)
    {
        // Literal `vcmi` segment only: a wildcard {source} here would shadow the
        // web bundle's own wwwroot/assets/* files (observed live: every JS/CSS
        // request answered 400 and the page never booted).
        app.MapGet("/assets/vcmi/{**rest}", async (string rest, HttpContext ctx) =>
        {
            var source = "vcmi";
            var port = 8791;
            if (int.TryParse(Environment.GetEnvironmentVariable("STORY_TELLER_ASSET_PORT"), out var envPort) && envPort > 0)
                port = envPort;
            var target = $"http://127.0.0.1:{port}/{rest}" + ctx.Request.QueryString.Value;
            try
            {
                using var upstream = await Http.GetAsync(target, ctx.RequestAborted);
                var bytes = await upstream.Content.ReadAsByteArrayAsync(ctx.RequestAborted);
                var contentType = upstream.Content.Headers.ContentType?.ToString() ?? "application/octet-stream";
                ctx.Response.StatusCode = (int)upstream.StatusCode;
                ctx.Response.ContentType = contentType;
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
