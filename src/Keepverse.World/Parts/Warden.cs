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
        // Consequences first, then chance: one thing in the air is enough.
        if (door.World.Of(Kinds.Omen).Any()) return;
        var weather = Weather.On(_content, door.World.Page, door.World.Day);
        foreach (var rule in _content.Rules.All)
        {
            var said = draw.Below(100);
            if (weather.Word != rule.Weather || weather.Since < rule.Days || said >= rule.Chance) continue;
            if (door.World.Day < Last(door, rule.Id) + rule.Rest || rule.Harms && door.World.Day < Last(door, "harm") + _content.Tuning.HarmGap) continue;
            if (Where(door, rule, draw) is not { } at) continue;
            var omen = new Piece(FormattableString.Invariant($"omen-{door.World.Day}"), Kinds.Omen, rule.Id, at, new Dictionary<string, int> { [Due] = door.World.Day + 1 + rule.Warns }, null, door.World.Day + 1);
            door.Through(Hand.Gm, rule.Id, new Change.Put(omen), new Change.Note(rule.Id, door.World.Day));
            if (rule.Harms) door.Through(Hand.Gm, rule.Id, new Change.Note("harm", door.World.Day));
            // Nobody has to find a warning.
            door.Hear(new(omen, door.World.Day + 1));
            door.Tell("foretold", at, omen.Id, rule.Id, Hand.Gm, rule.Id, ("days", rule.Warns));
            return;
        }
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
        door.Through(Hand.Gm, rule.Id, new Change.Ground(omen.At, rule.Lays));
        door.Tell("came", omen.At, omen.Id, rule.Id, Hand.Gm, rule.Id);
    }

    /// <summary>Where there is most of that ground together, away from the camp.</summary>
    int? Where(Door door, RuleEntry rule, RandomStream draw)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        var of = Enumerable.Range(0, grid.Count).Where(h => Land.GroundAt(_content, w, h).Id == rule.Ground).ToHashSet();
        var best = of.Where(h => grid.Distance(h, w.Page.Camp) >= 6 && (rule.Beside is null || Enumerable.Range(0, 6).Select(d => grid.Neighbour(h, d)).Any(n => n >= 0 && Land.GroundAt(_content, w, n).Id == rule.Beside)))
            .OrderByDescending(h => of.Count(o => grid.Distance(o, h) <= 2)).ThenBy(h => h).Take(5).ToArray();
        return best.Length == 0 ? null : draw.Pick(best);
    }
}
