using System.Security.Cryptography;
using System.Text.Json;
using Keepverse.Legion;
using Keepverse.Rpg;
using Keepverse.Server;
using Keepverse.World;
using Microsoft.Extensions.FileProviders;

// KEEPVERSE_SAVES  where saves live (default: saves/ beside the program)
// KEEPVERSE_CLIENT the built client (default: client/ beside the program)
// KEEPVERSE_URL    where to listen (default: http://127.0.0.1:5090)
string Setting(string name, string otherwise) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : otherwise;
string Beside(string folder) => Path.Combine(AppContext.BaseDirectory, folder);

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls(Setting("KEEPVERSE_URL", "http://127.0.0.1:5090"));
var app = builder.Build();

var (legion, altar, wounds, pacts, patron, captures, fusion) = (new LegionPart(), new AltarPart(), new WoundPart(), new PactPart(), new PatronPart(), new CapturePart(), new FusionPart());
var game = new Game(RpgContent.Load(Beside("content"), legion, altar, wounds, pacts, patron, captures, fusion), () => BitConverter.ToUInt64(RandomNumberGenerator.GetBytes(8)), table => new LegionGamePart(legion, table), table => new AltarPart(altar, table), table => new RenownPart(table), table => new WoundPart(wounds, table), table => new PactPart(pacts, table), table => new PatronPart(patron, table), table => new CapturePart(captures, table), table => new FusionPart(fusion, table),
    LandPart.With(WorldContent.Load(Beside(Path.Combine("content", "world")))));
var saves = new SaveFolder(Setting("KEEPVERSE_SAVES", Beside("saves")));
var turn = new object(); // one player, one machine: commands are taken one at a time
// The run being played, kept so that a long battle is not replayed for every glance at it.
(string Id, RunState Run)? open = null;

RunState? Run(string? id)
{
    if (id is null) return null;
    if (open is { } o && o.Id == id) return o.Run;
    if (saves.Read(id) is not { } text) return null;
    RunState run;
    try { run = game.Load(text) with { Save = id }; }
    catch (ContentException e)
    {
        app.Logger.LogWarning("Save {Id} cannot be read: {Why}", id, e.Message);
        return null;
    }
    open = (id, run);
    return run;
}

IResult Answer(object? value, string? refusal, string? save) => Results.Json(new { value, refusal, save }, Game.Json);

var play = app.MapGroup("/api/play");
play.MapPost("/read", (Ask ask) =>
{
    lock (turn)
    {
        if (ask.Page == "title")
        {
            var all = saves.Ids().Select(id => (Id: id, Run: Run(id))).ToList();
            return Answer(game.Title(all.Where(s => s.Run is not null).Select(s => (s.Id, s.Run!)), all.Count(s => s.Run is null)), null, ask.Save);
        }
        var answer = game.Read(Run(ask.Save), ask.Page!);
        return Answer(answer.Value, answer.Refusal, ask.Save);
    }
});
play.MapPost("/preview", (Ask ask) =>
{
    lock (turn)
    {
        var answer = game.Preview(Run(ask.Save), ask.Command!, ask.Give, ask.Page);
        return Answer(answer.Value, answer.Refusal, ask.Save);
    }
});
play.MapPost("/send", (Ask ask) =>
{
    lock (turn)
    {
        var id = ask.Command switch
        {
            "hero.create" => null,
            "save.open" => ask.Give.GetProperty("save").GetString(),
            _ => ask.Save,
        };
        var reply = game.Send(Run(id), ask.Command!, ask.Give);
        if (reply.Refusal is not null) return Answer(null, reply.Refusal, ask.Save);
        id ??= Guid.NewGuid().ToString("N");
        saves.Write(id, game.Save(reply.Run!));
        open = (id, reply.Run! with { Save = id });
        return Answer(reply.Result, null, id);
    }
});

var client = Setting("KEEPVERSE_CLIENT", Beside("client"));
if (Directory.Exists(client))
{
    var files = new PhysicalFileProvider(Path.GetFullPath(client));
    app.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
    app.UseStaticFiles(new StaticFileOptions { FileProvider = files });
}
else app.Logger.LogWarning("No client at {Client}, so only /api/play answers. Build it with `npm ci && npm run build` in gk-web/web/keepverse-game", client);

app.Run();

/// <summary>One call of the client's port. <c>Save</c> is the run it is about.</summary>
sealed record Ask(string? Save, string? Page, string? Command, JsonElement Give);
