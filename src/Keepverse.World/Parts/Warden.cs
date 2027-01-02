namespace Keepverse.World;

/// <summary>Carries out the rules that answer how things stand: when it has been like this for so long, that comes about. Harm is
/// announced days before, at the place where it will begin, and does not come when somebody has changed that place.</summary>
public sealed class Warden : IWorldPart
{
    /// <summary>Of an omen: the day it comes true.</summary>
    public const string Due = "due";

    readonly WorldContent _content;

    public Warden(WorldContent content) => _content = content;

    public string Id => "warden";

    public void Night(Door door, RandomStream draw)
    {
        foreach (var omen in door.World.Of(Kinds.Omen).Where(o => o[Due] <= door.World.Day + 1).ToArray()) Comes(door, omen);
        var weather = Weather.On(_content, door.World.Page, door.World.Day);
        foreach (var rule in _content.Rules.All)
        {
            var said = draw.Below(100);
            if (weather.Word != rule.Weather || weather.Since < rule.Days || rule.Stays && weather.Left <= rule.Warns || said >= rule.Chance) continue;
            if (door.World.Day < Last(door, rule.Id) + rule.Rest || rule.Harms && door.World.Day < Last(door, "harm") + _content.Tuning.HarmGap) continue;
            // One thing in the air is enough, and one of a kind on the land.
            if (rule.Warns > 0 ? door.World.Of(Kinds.Omen).Any() : door.World.Of(Kinds.Thing).Any(t => t.What == rule.Puts)) continue;
            if (Where(door, rule, draw) is not { } at) continue;
            if (rule.Warns == 0)
            {
                door.Through(Hand.Gm, rule.Id, new Change.Note(rule.Id, door.World.Day));
                Begins(door, rule, at, FormattableString.Invariant($"{rule.Id}-{door.World.Page.Land}-{door.World.Day}"));
                return;
            }
            var omen = new Piece(FormattableString.Invariant($"omen-{door.World.Page.Land}-{door.World.Day}"), Kinds.Omen, rule.Id, at, new Dictionary<string, int> { [Due] = door.World.Day + 1 + rule.Warns }, null, door.World.Day + 1);
            door.Through(Hand.Gm, rule.Id, new Change.Put(omen), new Change.Note(rule.Id, door.World.Day));
            if (rule.Harms) door.Through(Hand.Gm, rule.Id, new Change.Note("harm", door.World.Day));
            // Nobody has to find a warning.
            door.Hear(new(omen, door.World.Day + 1));
            door.Tell("foretold", at, omen.Id, rule.Id, Hand.Gm, rule.Id, ("days", rule.Warns));
            return;
        }
    }

    /// <summary>Whoever changes that place sees at once that the harm is turned away.</summary>
    public void Answer(Door door, Happening told)
    {
        if (told.What != "changed") return;
        foreach (var omen in door.World.Of(Kinds.Omen).Where(o => o.At == told.At && Land.GroundAt(_content, door.World, o.At).Id != _content.Rules[o.What].Ground).ToArray()) Comes(door, omen);
    }

    static int Last(Door door, string key) => door.World.Notes.GetValueOrDefault(key, -1000);

    void Comes(Door door, Piece omen)
    {
        var rule = _content.Rules[omen.What];
        door.Through(Hand.Gm, rule.Id, new Change.Take(omen.Id));
        door.Forget(omen.Id);
        // It wanted that ground. Whoever has changed it has turned the harm away.
        if (Land.GroundAt(_content, door.World, omen.At).Id != rule.Ground || door.World.Pieces.Any(p => p.At == omen.At && p.Stands))
        {
            door.Tell("averted", omen.At, omen.Id, rule.Id, Hand.Gm, rule.Id);
            return;
        }
        Begins(door, rule, omen.At, omen.Id);
    }

    void Begins(Door door, RuleEntry rule, int at, string id)
    {
        if (rule.Lays is { } ground)
            foreach (var h in Enumerable.Range(0, door.World.Page.Grid.Count).Where(h => h == at || door.World.Page.Grid.Distance(h, at) <= rule.Within && Land.GroundAt(_content, door.World, h).Id == rule.Ground && door.World.Pieces.All(p => p.At != h)).ToArray())
                door.Through(Hand.Gm, rule.Id, new Change.Ground(h, ground));
        if (rule.Puts is { } what)
        {
            var thing = new Piece(id, Kinds.Thing, what, at, new Dictionary<string, int>(), _content.Things[what].Start, door.World.Day + 1);
            door.Through(Hand.Gm, rule.Id, new Change.Put(thing));
            if (rule.Shows) door.Hear(new(thing, door.World.Day + 1));
        }
        door.Tell("came", at, id, rule.Id, Hand.Gm, rule.Id);
    }

    /// <summary>Away from the camp: harm where there is most of that ground together, a thing anywhere one can get to.</summary>
    int? Where(Door door, RuleEntry rule, RandomStream draw)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        var of = Enumerable.Range(0, grid.Count).Where(h => Land.GroundAt(_content, w, h).Id == rule.Ground).ToHashSet();
        var ways = grid.Steps(w.Page.Camp, h => Land.GroundAt(_content, w, h) is var g && (g.Cost is not null || g.Id == _content.Tuning.Gate));
        var fit = of.Where(h => ways[h] >= 0 && grid.Distance(h, w.Page.Camp) >= 6 && (rule.Beside is null || Enumerable.Range(0, 6).Select(d => grid.Neighbour(h, d)).Any(n => n >= 0 && Land.GroundAt(_content, w, n).Id == rule.Beside))).ToArray();
        var best = (rule.Puts is null ? fit.OrderByDescending(h => of.Count(o => grid.Distance(o, h) <= 2)).ThenBy(h => h).Take(5) : fit.Where(h => w.Pieces.All(p => p.At != h)).OrderBy(h => h)).ToArray();
        return best.Length == 0 ? null : draw.Pick(best);
    }
}

public static class Omens
{
    /// <summary>What was foretold to everybody ends before everybody: the smoke is seen from afar, and so is that there is none.</summary>
    public static bool Known(Happening h) => h.What is "foretold" or "came" or "averted" && h.Who.StartsWith("omen-", StringComparison.Ordinal);
}
