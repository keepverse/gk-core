namespace Keepverse.Rpg;

/// <summary>One body that did not come back, and the last blow it took.</summary>
/// <param name="Tags">Of that blow; a wall or a body it was thrown against counts as Impact. With them the ids of the statuses it had.</param>
public sealed record Fallen(string Actor, string Species, Side Side, IReadOnlyList<string> Tags)
{
    /// <summary>Who struck that blow, or threw it there. None for a fire or a wound nobody can be named for.</summary>
    public string? By { get; init; }
}

/// <summary>What is left of somebody when the field is empty.</summary>
/// <param name="Called">A name of their own, or that of their kind.</param>
public sealed record Remains(string Actor, string Called, string Species, Side Side, bool Unique, int Started, int Bodies, bool Left)
{
    /// <summary>Of the person or the stack it was; none for the other side.</summary>
    public string? Id { get; init; }
    /// <summary>What one of its bodies has left of each pool.</summary>
    public Fills? Has { get; init; }
}

/// <summary>Bodies of the enemy who went down and did not die.</summary>
public sealed record Alive(string Species, int Bodies)
{
    /// <summary>Who it was, when it was somebody; what ailed them, as with the fallen.</summary>
    public Fallen? Somebody { get; init; }
}

/// <summary>Where a pack is when the fight is over: on the ground, on the back of an enemy who still stands, or over the rim.</summary>
public enum Whereabouts { Lying, Borne, Gone }

/// <summary>A pack that came off its owner's back.</summary>
/// <param name="Who">Which of the player's people bore it; none for anyone else.</param>
/// <param name="Known">What every part knew of them, and so what was in it.</param>
public sealed record Lain(string? Who, Side Side, Kept Known, Whereabouts Is);

/// <summary>A finished fight told by what came of it. Its blows are not kept: they can be played again from the log.</summary>
/// <param name="Spared">Health the player's side still has, in percent of what it brought.</param>
/// <param name="Dodged">Prepared blows that hit nobody.</param>
/// <param name="Walled">Charges that ended at stone.</param>
public sealed record FightStory(Fight Fight, Outcome Outcome, int Rounds, int Spared, int Dodged, int Walled, IReadOnlyList<Fallen> Fallen, IReadOnlyList<Remains> Remains)
{
    public bool Won => Outcome == Outcome.Won;

    /// <summary>Who of the beaten was only thought dead: they are not among the fallen.</summary>
    public IReadOnlyList<Alive> Alive { get; init; } = Array.Empty<Alive>();

    /// <summary>What each of them did for their side, by the names they have on the field: harm done to enemies, harm held out, wounds
    /// mended and Ward given, all in health.</summary>
    public IReadOnlyDictionary<string, decimal> Deeds { get; init; } = new Dictionary<string, decimal>();

    /// <summary>The same story, when some of those who fell still breathe.</summary>
    internal FightStory Sparing(IReadOnlyList<Alive> alive)
    {
        var fallen = Fallen.ToList();
        foreach (var a in alive)
            for (var n = 0; n < a.Bodies && fallen.FindLastIndex(f => f.Side == Side.Enemy && (a.Somebody is { } who ? f.Actor == who.Actor : f.Species == a.Species)) is >= 0 and var at; n++) fallen.RemoveAt(at);
        return this with { Fallen = fallen, Alive = Alive.Concat(alive).ToArray() };
    }

    /// <summary>Of both sides. What somebody still had on their own back is not here.</summary>
    public IReadOnlyList<Lain> Piles { get; init; } = Array.Empty<Lain>();

    /// <summary>Plays the log once more and reads off what matters. The player may have walked away before the end.</summary>
    public static FightStory Of(RpgRules rules, RunState run)
    {
        var (log, content) = (run.Battle!, rules.Content);
        var step = Battle.Start(rules, run.Meet(rules, log.Fight, log.Down));
        var events = step.Events.ToList();
        foreach (var c in log.Commands) events.AddRange((step = Battle.Apply(step.State, c)).Events);
        var (end, fallen, blow) = (step.State, new List<Fallen>(), new Dictionary<string, IReadOnlyList<string>>());
        var (dodged, walled, had) = (0, 0, new HashSet<(string Actor, string Status)>());
        var (by, acting, deeds, wards) = (new Dictionary<string, string?>(), (string?)null, new Dictionary<string, decimal>(), new Dictionary<string, int>());
        var sides = end.Fighters.ToDictionary(f => f.Name, f => f.Side);
        void Did(string? who, decimal much) { if (who is not null) deeds[who] = deeds.GetValueOrDefault(who) + much; }
        void Harmed(string whom, string? who, int much)
        {
            if (who is null || sides[who] == sides[whom]) return;
            Did(who, much);
            Did(whom, much);
        }
        for (var i = 0; i < events.Count; i++)
            switch (events[i])
            {
                case Turn t: acting = t.Actor; break;
                case Healed m: Did(acting is { } mends && sides[mends] == sides[m.Actor] ? mends : m.Actor, m.Amount); break;
                case WardChanged w:
                    if (w.Ward > wards.GetValueOrDefault(w.Actor)) Did(acting is { } wards_ && sides[wards_] == sides[w.Actor] ? wards_ : w.Actor, w.Ward - wards.GetValueOrDefault(w.Actor));
                    wards[w.Actor] = w.Ward;
                    break;
                case Hit h: Harmed(h.Actor, h.By, h.Amount); wards[h.Actor] = h.Ward; (blow[h.Actor], by[h.Actor]) = (h.Tags, h.By); break;
                case Impact m: Harmed(m.Actor, acting, m.Amount); wards[m.Actor] = m.Ward; (blow[m.Actor], by[m.Actor]) = (new[] { "Impact" }, acting); break;
                case Tick t: (blow[t.Actor], by[t.Actor]) = (content.Statuses[t.Status].Tag.Tags, null); break;
                case StatusChanged s: if (s.Gone) had.Remove((s.Actor, s.Status.Id)); else had.Add((s.Actor, s.Status.Id)); break;
                case BodyFell b:
                    var who = end.Fighters.First(f => f.Name == b.Actor);
                    var marks = (blow.GetValueOrDefault(b.Actor) ?? Array.Empty<string>()).Concat(had.Where(h => h.Actor == b.Actor).Select(h => h.Status)).ToArray();
                    // One blow may take several bodies of a stack at once.
                    var before = fallen.Count(f => f.Actor == b.Actor);
                    for (var n = who.StartBodies - before; n > b.Bodies; n--) fallen.Add(new(b.Actor, who.Build.Species, who.Side, marks) { By = by.GetValueOrDefault(b.Actor) });
                    break;
                case Acted a when Acts(a) && content.Skills[a.Skill].Prepared:
                    var own = events.Skip(i + 1).TakeWhile(e => e is not Turn).ToArray();
                    if (!own.OfType<Hit>().Any(h => h.By == a.Actor && h.Source == a.Skill)) dodged++;
                    if (own.OfType<Impact>().Any(m => m.Actor == a.Actor && m.Source == a.Skill)) walled++;
                    break;
            }
        bool Acts(Acted a) { acting = a.Actor; return true; }
        var ours = end.Fighters.Where(f => f.Side == Side.Warband && f.StartBodies > 0).ToArray();
        return new(log.Fight, end.Outcome == Outcome.None ? Outcome.Lost : end.Outcome, end.Round, Rounding.HalfUp(100m * ours.Sum(f => f.Hp) / Math.Max(1, ours.Sum(f => f.MaxHp))), dodged, walled, fallen,
            end.Fighters.Where(f => f.StartBodies > 0).Select(f => new Remains(f.Name, f.Build.Name, f.Build.Species, f.Side, f.Build.Unique, f.StartBodies, f.Fell ? 0 : f.Bodies, f.Left) { Id = f.Side == Side.Warband ? f.Build.Id ?? (f.Id == 0 ? RunState.HeroId : null) : null, Has = f.Fills }).ToArray())
        { Deeds = deeds, Piles = end.Piles.Select(p => end.Fighters[p.Owner] is var bore ? new Lain(bore.Build.Id, bore.Side, bore.Build.Known, p.By is not { } by ? Whereabouts.Lying : end.Fighters[by].Left ? Whereabouts.Gone : Whereabouts.Borne) : null!).ToArray() };
    }
}
