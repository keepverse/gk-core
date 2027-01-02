using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>What wild creatures do when somebody comes near: join, let them be, flee or attack, by the old table of four moods. A
/// mood starts with the kind and moves with who is the stronger and with what this very legion has been through; never with
/// what befell another.</summary>
public sealed class Moods : IWorldPart
{
    /// <summary>The day it last answered somebody, and how often it was fought and lived.</summary>
    public const string Noticed = "noticed", Fought = "fought";
    /// <summary>The day it would have come along, if somebody had asked.</summary>
    public const string Willing = "willing";
    /// <summary>The day it last ran from somebody, and how often in a row.</summary>
    const string RanOn = "ranOn", Ran = "ran";
    /// <summary>How strong the player's legion is, in the prices of bodies.</summary>
    public const string Worth = "worth";

    /// <summary>From those who come closest to those who go for the throat. Strangers move along it, never off its ends.</summary>
    static readonly string[] Ladder = { "eager", "open", "wary", "hostile" };

    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly WorldContent _world;

    public Moods(RpgRules rules, WorldContent world)
    {
        var content = rules.Content;
        (_rules, _content, _world) = (rules, content, world);
        foreach (var mood in Ladder)
            if (new[] { "joins", "leaves", "flees", "attacks" }.Sum(o => Means(mood, o)) != 100) throw new ContentException($"tuning.json, {mood}: what they do must add up to 100");
        foreach (var s in content.Species.All.Where(s => s.Wild is not null))
            if (!Ladder.Contains(s.Wild!.Mood)) throw new ContentException($"species.json, {s.Id}: '{s.Wild.Mood}' is no mood");
    }

    public string Id => "moods";

    int Means(string kind, string word) => _world.Tuning.Means(kind, word);

    /// <summary>How many hexes off a legion is noticed: the more bodies the sooner, and hardly at all when it creeps.</summary>
    public int NoticedAt(Piece legion)
    {
        var loud = Math.Min(Means("notice", "most"), Means("notice", "base") + legion[Marching.Bodies] / Means("notice", "bodies"));
        return legion[Marching.Creeps] > 0 ? Math.Max(0, loud - Means("notice", "creeps")) : loud;
    }

    /// <summary>What one of them wants for coming along: food for the road, in souls.</summary>
    public int Asks(Piece wild, int worth) => (int)Math.Ceiling(_content.Species[wild.What].Cost * Means(MoodOf(wild, worth), "asks"));

    /// <summary>Why they would not come along today, or null when they would.</summary>
    public string? Unwilling(Piece wild, int day) => wild[Willing] == day ? null
        : wild.State is not null ? $"They follow {WildMaker.NameOf(_content, wild.Id)}, and nobody else."
        : wild[Noticed] == day ? "They let you be today, and no more. Tomorrow they may think otherwise." : "They have not noticed you yet. Let them see you first.";

    public string MoodOf(Piece wild, int worth)
    {
        var theirs = (int)(wild[Marching.Bodies] * _content.Species[wild.What].Cost + (wild.State is null ? 0 : _content.Tuning.EliteCost));
        var stronger = (worth - theirs) * 100 / Math.Max(1, worth + theirs);
        var (near, far) = (Means("strength", "near"), Means("strength", "far"));
        var shift = stronger > far ? -2 : stronger > near ? -1 : stronger < -far ? 2 : stronger < -near ? 1 : 0;
        return Ladder[Math.Clamp(Array.IndexOf(Ladder, _content.Species[wild.What].Wild!.Mood) + shift + (wild[Fought] > 0 ? 1 : 0), 0, Ladder.Length - 1)];
    }

    public void Answer(Door door, Happening told)
    {
        if (told.What == "fought" && door.World.Find(told.Who) is { } survivor) door.Through(Hand.Sim, Id, new World.Change.Count(survivor.Id, Fought, survivor[Fought] + 1));
        if (told.What != "moved" || told.By != Hand.Player || door.World.Find(told.Who) is not { Kind: Kinds.Legion } legion) return;
        var grid = door.World.Page.Grid;
        foreach (var p in door.World.Of(Kinds.Wild).Where(p => p[Noticed] != door.World.Day && Herds.Bound(_content, door.World, p) is null && grid.Distance(p.At, legion.At) <= NoticedAt(legion)).OrderBy(p => grid.Distance(p.At, legion.At)).ThenBy(p => p.Id, StringComparer.Ordinal).ToArray())
        {
            // Nobody is set upon by somebody they could not have seen.
            if (!Sight.From(_world, door.World, legion.At, _world.Tuning.Sight).Contains(p.At)) continue;
            door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Noticed, door.World.Day));
            var (mood, draw) = (MoodOf(p, legion[Worth]), RandomStream.Of(door.World.Page.Seed, FormattableString.Invariant($"{Id}/{p.Id}/{door.World.Day}")).Below(100));
            var (joins, leaves, flees) = (Means(mood, "joins"), Means(mood, "leaves"), Means(mood, "flees"));
            // Whoever has come by a fortune follows nobody.
            if (draw < joins && p.State is null)
            {
                door.Through(Hand.Sim, Id, new World.Change.Count(p.Id, Willing, door.World.Day));
                door.Tell("willing", p.At, p.Id, legion.Id, Hand.Sim, Id);
                continue;
            }
            if (draw < joins + leaves) { door.Tell("watched", p.At, p.Id, legion.Id, Hand.Sim, Id); continue; }
            if (draw < joins + leaves + flees && Flee(door, p, legion)) continue;
            // They go for them, or they cannot get away.
            door.Tell(draw < joins + leaves + flees ? "cornered" : "attacked", p.At, p.Id, legion.Id, Hand.Sim, Id);
            door.Through(Hand.Player, Id, new World.Change.Count(legion.Id, Marching.Goal, 0));
            return;
        }
    }

    /// <summary>They run where the land lets them get away. Whoever has closed every way is faced.</summary>
    bool Flee(Door door, Piece p, Piece from)
    {
        var (w, grid, wild) = (door.World, door.World.Page.Grid, _content.Species[p.What].Wild!);
        // Whoever is followed day after day tires: each time they get half as far, and the third time they turn round.
        var times = p[RanOn] > 0 && w.Day - p[RanOn] <= 2 ? p[Ran] + 1 : 1;
        if (times > 2) return false;
        var flies = Herds.Flies(_rules, p);
        var ways = Ways.From(grid, p.At, wild.Roams / times, h => flies ? 1 : w.Pieces.Any(o => o.At == h && o.Id != p.Id && o.Stands) ? null : Herds.Felt(_world, w, h));
        var now = grid.Distance(p.At, from.At);
        var to = Enumerable.Range(0, grid.Count).Where(h => ways.Reaches(h) && grid.Distance(h, from.At) >= now + 2 && Land.GroundAt(_world, w, h).Cost is not null && w.Pieces.All(o => o.At != h || !o.Stands)).OrderByDescending(h => grid.Distance(h, from.At)).ThenBy(ways.CostOf).ThenBy(h => h).Cast<int?>().FirstOrDefault();
        if (to is not { } there) return false;
        var way = ways.To(there).ToArray();
        if (!flies) there = (way = Herds.UpToPit(_world, w, way))[^1];
        door.Through(Hand.Sim, Id, new World.Change.Move(p.Id, there), new World.Change.Count(p.Id, RanOn, w.Day), new World.Change.Count(p.Id, Ran, times));
        if (!flies) Herds.Tread(door, grid, p, way, Id);
        door.Tell("fled", p.At, p.Id, from.Id, Hand.Sim, Id, ("to", there));
        if (!flies) Herds.Hold(door, _world, p.Id, Id);
        // Everybody saw them go: they are believed to be where they are seen now, or nowhere.
        door.See(Sight.Of(_world, door.World));
        return true;
    }
}
