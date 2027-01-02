using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Pools: what bodies have left of whatever a record says can be spent, and what it does to them to have little of it. It names
/// none of them. What is left is counted for one body, so splitting a stack changes nothing for anyone in it.</summary>
public sealed class PoolPart : IActorPart, IGamePart
{
    public const string Name = "pools";

    readonly RpgRules? _rules;

    /// <summary>To be given to the content.</summary>
    public PoolPart() { }

    /// <summary>To be given to the game.</summary>
    public PoolPart(GameTable table) => _rules = table.Rules;

    public string Id => Name;
    public Vocabulary Words { get; } = new(new ChannelWord[] { new(PoolEntry.MostChannel, 0, "to spend"), new(PoolEntry.BackChannel, 0, "back each night"), new(PoolEntry.InFightChannel, 0, "back each round") });

    // ----- what it does to an actor

    public object? Knows(RpgRules rules, RunState run, string who) => PoolState.Of(run, who);

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Lacks(content);

    sealed class Lacks : IContributor<Subject>
    {
        readonly RpgContent _content;
        public Lacks(RpgContent content) => _content = content;
        public string Id => Name;
        public Contributed From(Subject s) => Contributed.Of(Low(_content, s.Left ?? s.Build.Known.Of<Fills>(Name)).SelectMany(x => x.Status.Gifts.Select(g => g.From(x.Status.Id, _content.Tuning))), "it has enough of everything");
    }

    /// <summary>The pools somebody has too little of, and what that makes of them.</summary>
    static IEnumerable<(PoolEntry Pool, StatusEntry Status)> Low(RpgContent c, Fills? fills) => fills is null ? Array.Empty<(PoolEntry, StatusEntry)>()
        : c.Pools.All.Where(p => fills.By.ContainsKey(p.Id)).Select(p => (p, Status: fills.By[p.Id] is var f && p.StatusAt(f.Left, f.Most) is { } id ? c.Statuses[id] : null)).Where(x => x.Status is not null).Select(x => (x.p, x.Status!));

    /// <summary>Everybody who looks at them sees it, on the field too.</summary>
    public IEnumerable<Fact> Tells(RpgContent content, Kept known) => Low(content, known.Of<Fills>(Name)).Select(x => new Fact(x.Status.Name, x.Status.Text, x.Status.Id));

    /// <summary>Those pools somebody can run low of, for a page.</summary>
    public static IReadOnlyList<PoolView> View(RpgContent c, Kept known) => known.Of<Fills>(Name) is { } fills ? View(c, fills) : Array.Empty<PoolView>();

    public static IReadOnlyList<PoolView> View(RpgContent c, Fills fills) => fills.By.Count == 0 ? Array.Empty<PoolView>()
        : c.Pools.All.Where(p => p.Statuses.Any() && fills.By.ContainsKey(p.Id)).Select(p => (Pool: p, Fill: fills.By[p.Id], Status: Low(c, fills).FirstOrDefault(x => x.Pool == p).Status))
            .Select(x => new PoolView(x.Pool.Id, x.Pool.Name, x.Fill.Left, x.Fill.Most, x.Status is { } s ? new(s.Name, s.Text) : null, x.Status?.Gifts.Select(g => GiftText.Of(c, g.From(x.Status.Id, c.Tuning)).Text).ToArray() ?? Array.Empty<string>())).ToArray();

    // ----- what the run keeps

    public RunState Heard(RunState run, StackChange change)
    {
        var state = PoolState.Of(run);
        Fills? Of(string? who) => who is null ? null : state.Who.GetValueOrDefault(who);
        switch (change.Kind)
        {
            case StackChange.Split when Of(change.Stack) is { } mine: return state.With(change.To!, mine).In(run);
            case StackChange.Joined when run.Stacks.First(s => s.Id == change.To).Bodies - change.Bodies is var there:
                if (Of(change.To) is { } theirs) return state.With(change.To!, theirs.Among(there, Of(change.Stack), change.Bodies)).In(run);
                return Of(change.Stack) is { } come ? state.With(change.To!, come.Among(change.Bodies, null, there)).In(run) : run;
            case StackChange.Came when change.Of > change.Bodies && Of(change.Stack) is { } had: return state.With(change.Stack, had.Among(change.Of - change.Bodies, null, change.Bodies)).In(run);
            default: return run;
        }
    }

    /// <summary>What somebody has left when the field is empty is what they go on with.</summary>
    public RunState Ended(RunState before, FightStory story, RunState after) =>
        story.Remains.Where(r => r.Side == Side.Warband && r.Id is not null && r.Has is not null && PoolState.Of(after).Who.ContainsKey(r.Id)).Aggregate(after, (run, r) => PoolState.Of(run).With(r.Id!, r.Has!).In(run));

    /// <summary>A night gives back what belongs to it, to everybody wherever they are. What somebody else answers for is theirs to give.</summary>
    public RunState Night(RunState run, NightSpent night)
    {
        run = Tidied(run);
        var (content, state) = (_rules!.Content, PoolState.Of(run));
        var own = content.Pools.All.Where(p => content.Parts.All(x => !x.Tends.ContainsKey(p.Id))).ToArray();
        foreach (var b in run.Everyone(_rules))
            if (own.Where(p => state.Who[b.Id!].By[p.Id] is var f && f.Left < f.Most).ToArray() is { Length: > 0 } less && _rules.Stats(b) is var stats)
                state = state.With(b.Id!, less.Aggregate(state.Who[b.Id!], (fills, p) => fills.Moved(p.Id, stats.Back(p))));
        return ReferenceEquals(state, PoolState.Of(run)) ? run : state.In(run);
    }

    /// <summary>Everybody who is there has every pool, and nobody more of it than they can. When they can have more, they have to win it
    /// first. A fight goes on with what was true at its start.</summary>
    public RunState Tidied(RunState run)
    {
        if (run.Battle is not null || run.People.Count == 0) return run;
        var was = PoolState.Of(run);
        var now = new SortedDictionary<string, Fills>(run.Everyone(_rules!).ToDictionary(b => b.Id!, b => Right(was.Who.GetValueOrDefault(b.Id!), _rules!.StatsWithout(b, Name))), StringComparer.Ordinal);
        return now.Count == was.Who.Count && now.All(x => was.Who.TryGetValue(x.Key, out var w) && w.Same(x.Value)) ? run : new PoolState(now).In(run);
    }

    Fills Right(Fills? was, Stats bare) => new(new SortedDictionary<string, Fill>(_rules!.Content.Pools.All.ToDictionary(p => p.Id, p => bare.Most(p) is var most && was?.By.GetValueOrDefault(p.Id) is { } f ? new Fill(Math.Min(f.Left, most), most) : new Fill(most, most)), StringComparer.Ordinal));
}
