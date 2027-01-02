using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <param name="Used">Spent on those who are led now.</param>
public sealed record LeadershipView(string Id, string Name, decimal Has, decimal Used);
/// <summary>Someone who leads, or could: who rests in camp leads nobody.</summary>
/// <param name="Leads">Ids of their stacks; the hero's are all that nobody else leads.</param>
/// <param name="Most">How many they can lead; none for the hero, who has no such bound.</param>
public sealed record LeaderView(string Id, string Kind, string Name, int Level, bool Marches, IReadOnlyList<string> Leads, int? Most, IReadOnlyList<LeadershipView> Leadership);
/// <param name="Amount">Of that attribute's leadership, for one body.</param>
public sealed record AskView(string Id, string Name, decimal Amount);

/// <summary>A leadership that has run out: what is left of it is less than one more body asks.</summary>
public sealed record LackView(string Id, string Name, decimal Left, decimal Asks);

/// <param name="Lent">Bodies more that go into the fight, because something worn lends them.</param>
/// <param name="Lacks">Why nobody leads the others; empty when everyone is led.</param>
/// <param name="Covered">Bodies among the free ones of the legion.</param>
/// <param name="Led">Bodies somebody leads.</param>
/// <param name="Short">Bodies nobody can lead.</param>
/// <param name="Astray">One turn of its own in this many; none when it obeys.</param>
/// <param name="Wild">On such a turn it strikes friends too.</param>
/// <param name="Late">It acts after everyone who obeys.</param>
/// <param name="Leaves">Percent chance that it walks away after a fight.</param>
public sealed record StackView(string Id, string Kind, string Name, string Text, int Level, int Xp, int XpToNext, int Bodies, int Lent, int Tier, IReadOnlyList<AskView> Asks, int Covered, int Led, int Short, IReadOnlyList<LackView> Lacks, decimal Control,
    decimal? Astray, bool Wild, bool Late, int Leaves, IReadOnlyList<Fact> Facts);
/// <param name="Level">Of those who come.</param>
public sealed record CountView(string Kind, string Name, int Bodies, int Level);
/// <summary>Somebody with a name who fell.</summary>
/// <param name="Dead">It was one fall too many.</param>
public sealed record DownView(string Id, string Name, bool Dead);
public sealed record AfterView(IReadOnlyList<CountView> Fell, IReadOnlyList<DownView> Down, IReadOnlyList<CountView> Left, CountView? Yielded);
public sealed record OtherView(string Id, string Name, IReadOnlyList<StackView> Stacks);

/// <param name="Free">Bodies that ask nothing, and how many of them are taken.</param>
/// <param name="Leaders">The hero first, then who marches, then who rests.</param>
/// <param name="Commanders">Places for commanders beside the hero.</param>
/// <param name="FreeBelow">Kinds of this tier and above always ask.</param>
public sealed record LegionView(IReadOnlyList<StackView> Stacks, int Places, Meter Free, int FreeBelow, IReadOnlyList<LeaderView> Leaders, int Commanders, IReadOnlyList<OtherView> Others, int SplitOff, AfterView? After);

/// <summary>The legion screen, read from a run.</summary>
internal sealed class LegionPages
{
    readonly LegionPart _part;
    readonly RpgRules _rules;
    readonly Legions _legions;

    public LegionPages(LegionPart part, RpgRules rules, Legions legions) => (_part, _rules, _legions) = (part, rules, legions);

    RpgContent C => _rules.Content;

    public LegionView View(RunState run)
    {
        var (state, t) = (LegionState.Of(run), _part.Tuning);
        var standing = _part.Led(_rules, run, null);
        var mine = standing.Stacks;
        var builds = run.March(_rules, run.Leaders(_rules)).ToDictionary(b => b.Id!);
        CountView Counted(Count c) => new(c.Species, c.Bodies == 1 ? C.Species[c.Species].One : C.Species[c.Species].Name, c.Bodies, Levels.Of(C, c.Xp));
        return new(run.Stacks.Where(s => s.Legion is null).Select(s => Stack(s, mine[s.Id], standing.Left[RunState.HeroId], _rules.Stats(builds[s.Id]))).ToArray(), t.Stacks, new(mine.Values.Sum(s => s.Covered), t.Free), t.FreeBelow,
            run.People.OrderBy(p => p.Legion is not null).Select(p => Leader(run, p, standing)).ToArray(), C.Tuning.Starts.Commanders.Count,
            state.Others.Select(l => (l, Shares: _part.Led(_rules, run, l.Id).Stacks)).Select(x => new OtherView(x.l.Id, x.l.Name, run.Stacks.Where(s => s.Legion == x.l.Id).Select(s => Stack(s, x.Shares[s.Id], new Dictionary<string, decimal>(), null)).ToArray())).ToArray(),
            t.SplitOff, state.After is { } after ? new(after.Fell.Select(Counted).ToArray(), after.Down.Select(id => (run.Find(id) ?? run.Dead.FirstOrDefault(d => d.Id == id)) is { } p ? new DownView(id, p.Name, run.Dead.Any(d => d.Id == id)) : null).OfType<DownView>().ToArray(), after.Left.Select(Counted).ToArray(), after.Yielded is { } y ? Counted(y) : null) : null);
    }

    LeaderView Leader(RunState run, Person p, Standing standing)
    {
        var (hero, marches) = (p.Id == RunState.HeroId, p.Legion is null);
        var own = marches ? run.Stacks.Where(s => s.Legion is null && run.LeaderOf(s) == p.Id).ToArray() : Array.Empty<Stack>();
        var has = _part.LeadershipOf(_rules, run, p);
        return new(p.Id, p.Species, p.Name, p.Level(C), marches, own.Select(s => s.Id).ToArray(), hero ? null : _part.Tuning.Leads,
            C.Attributes.All.Select(a => new LeadershipView(a.Id, a.Name, has[a.Id], marches ? has[a.Id] - standing.Left[p.Id][a.Id] : 0)).ToArray());
    }

    StackView Stack(Stack s, Share share, IReadOnlyDictionary<string, decimal> left, Stats? stats)
    {
        var (kind, control) = (C.Species[s.Species], C.Tuning.Control);
        var obeys = Math.Max(share.Control, control.Least);
        return new(s.Id, s.Species, s.Bodies == 1 ? kind.One : kind.Name, kind.Text, s.Level(C), Levels.Within(C, s.Xp), Levels.ToNext(C, s.Level(C)), s.Bodies, stats is null ? 0 : stats.StartBodies - s.Bodies, kind.Tier, _part.Tuning.Asks(kind).Select(a => new AskView(a.Key, C.Attributes[a.Key].Name, a.Value)).ToArray(),
            share.Covered, share.Paid, share.Short, share.Short == 0 ? Array.Empty<LackView>() : _part.Tuning.Asks(kind).Where(a => left.GetValueOrDefault(a.Key) < a.Value)
                .Select(a => new LackView(a.Key, C.Attributes[a.Key].Name, left.GetValueOrDefault(a.Key), a.Value)).ToArray(), obeys, obeys < 100 ? Math.Round(100 / (100 - obeys), 1) : null, obeys < control.Wild, obeys < control.Late,
            _legions.LeavingChance(share), stats is null ? Array.Empty<Fact>() : BattlePages.Numbers(C, stats, s.Bodies));
    }
}
