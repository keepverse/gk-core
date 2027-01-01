using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <param name="Used">Spent on those who are led now.</param>
public sealed record LeadershipView(string Id, string Name, decimal Has, decimal Used);
/// <param name="Amount">Of that attribute's leadership, for one body.</param>
public sealed record AskView(string Id, string Name, decimal Amount);

/// <param name="Covered">Bodies among the free ones of the legion.</param>
/// <param name="Led">Bodies somebody leads.</param>
/// <param name="Short">Bodies nobody can lead.</param>
/// <param name="Astray">One turn of its own in this many; none when it obeys.</param>
/// <param name="Wild">On such a turn it strikes friends too.</param>
/// <param name="Late">It acts after everyone who obeys.</param>
/// <param name="Leaves">Percent chance that it walks away after a fight.</param>
public sealed record StackView(string Id, string Kind, string Name, string Text, int Bodies, int Tier, IReadOnlyList<AskView> Asks, int Covered, int Led, int Short, decimal Control,
    decimal? Astray, bool Wild, bool Late, int Leaves, IReadOnlyList<Fact> Facts);
public sealed record CountView(string Kind, string Name, int Bodies);
public sealed record AfterView(IReadOnlyList<CountView> Fell, IReadOnlyList<CountView> Left, CountView? Yielded);
public sealed record OtherView(string Id, string Name, IReadOnlyList<StackView> Stacks);

/// <param name="Free">Bodies that ask nothing, and how many of them are taken.</param>
/// <param name="FreeBelow">Kinds of this tier and above always ask.</param>
public sealed record LegionView(IReadOnlyList<StackView> Stacks, int Places, Meter Free, int FreeBelow, IReadOnlyList<LeadershipView> Leadership, IReadOnlyList<OtherView> Others, int SplitOff, AfterView? After);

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
        var mine = _part.Shares(_rules, run, null);
        var has = _part.LeadershipOf(_rules, run);
        var builds = run.March(_rules, run.Hero(_rules)).ToDictionary(b => b.Id!);
        var used = run.Stacks.Where(s => s.Legion is null).Select(s => (Each: t.Asks(C.Species[s.Species]), mine[s.Id].Paid)).ToArray();
        CountView Counted(Count c) => new(c.Species, c.Bodies == 1 ? C.Species[c.Species].One : C.Species[c.Species].Name, c.Bodies);
        return new(run.Stacks.Where(s => s.Legion is null).Select(s => Stack(s, mine[s.Id], _rules.Stats(builds[s.Id]))).ToArray(), t.Stacks, new(mine.Values.Sum(s => s.Covered), t.Free), t.FreeBelow,
            C.Attributes.All.Select(a => new LeadershipView(a.Id, a.Name, has[a.Id], used.Sum(u => u.Each.GetValueOrDefault(a.Id) * u.Paid))).ToArray(),
            state.Others.Select(l => (l, Shares: _part.Shares(_rules, run, l.Id))).Select(x => new OtherView(x.l.Id, x.l.Name, run.Stacks.Where(s => s.Legion == x.l.Id).Select(s => Stack(s, x.Shares[s.Id], null)).ToArray())).ToArray(),
            t.SplitOff, state.After is { } after ? new(after.Fell.Select(Counted).ToArray(), after.Left.Select(Counted).ToArray(), after.Yielded is { } y ? Counted(y) : null) : null);
    }

    StackView Stack(Stack s, Share share, Stats? stats)
    {
        var (kind, control) = (C.Species[s.Species], C.Tuning.Control);
        var obeys = Math.Max(share.Control, control.Least);
        return new(s.Id, s.Species, s.Bodies == 1 ? kind.One : kind.Name, kind.Text, s.Bodies, kind.Tier, _part.Tuning.Asks(kind).Select(a => new AskView(a.Key, C.Attributes[a.Key].Name, a.Value)).ToArray(),
            share.Covered, share.Paid, share.Short, share.Short == 0 ? 100 : obeys, obeys < 100 ? Math.Round(100 / (100 - obeys), 1) : null, obeys < control.Wild, obeys < control.Late,
            _legions.LeavingChance(share), stats is null ? Array.Empty<Fact>() : BattlePages.Numbers(C, stats, s.Bodies));
    }
}
