using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <summary>Everything that can be done with stacks outside a fight, as functions from one run to the next. Nobody is lost and
/// nobody appears: what one stack gives, another gets.</summary>
internal sealed class Legions
{
    readonly LegionPart _part;
    readonly RpgContent _content;
    readonly Func<RunState, StackChange, RunState> _tell;
    readonly Func<RunState, string, string?> _objects;
    readonly Func<RunState, string, bool> _apart;

    public Legions(LegionPart part, GameTable table) => (_part, _content, _tell, _objects, _apart) = (part, table.Rules.Content, table.Tell, table.Objects, table.Apart);

    LegionTuning T => _part.Tuning;

    static RunStep Done(RunState run) => new(run, Array.Empty<BattleEvent>());
    static RunStep No(RunState run, string why) => new(run, Array.Empty<BattleEvent>(), why);

    static IEnumerable<Stack> In(RunState run, string? legion) => run.Stacks.Where(s => s.Legion == legion);

    string NameOf(Stack s) => _content.Species[s.Species].Name;

    /// <summary>The places of the hero's legion, from the first. Who stands first is led first.</summary>
    public RunStep Order(RunState run, IReadOnlyList<string> ids)
    {
        if (Fighting(run) is { } why) return No(run, why);
        var mine = In(run, null).ToArray();
        if (ids.Count != mine.Length || ids.Distinct().Count() != ids.Count || ids.Any(id => mine.All(s => s.Id != id))) return No(run, "Every stack that marches needs exactly one place.");
        return Done(run with { Stacks = ids.Select(id => mine.First(s => s.Id == id)).Concat(run.Stacks.Where(s => s.Legion is not null)).ToArray() });
    }

    /// <summary>Takes bodies out of a stack into one of their own beside it.</summary>
    public RunStep Split(RunState run, string stack, int bodies)
    {
        if (Fighting(run) is { } why) return No(run, why);
        if (run.Stacks.FirstOrDefault(s => s.Id == stack) is not { } troop) return No(run, "There is no such stack.");
        if (bodies < 1 || bodies >= troop.Bodies) return No(run, troop.Bodies == 1 ? "One body cannot be split." : $"Take from 1 to {troop.Bodies - 1}.");
        if (Full(run, troop.Legion) is { } full) return No(run, full);
        return Done(SplitOff(run, troop, bodies, troop.Legion).Run);
    }

    /// <summary>One stack into another of its species.</summary>
    public RunStep Join(RunState run, string stack, string into)
    {
        if (Fighting(run) is { } why) return No(run, why);
        if (run.Stacks.FirstOrDefault(s => s.Id == stack) is not { } troop || run.Stacks.FirstOrDefault(s => s.Id == into) is not { } to) return No(run, "There is no such stack.");
        if (troop == to) return No(run, "It cannot join itself.");
        if (troop.Species != to.Species) return No(run, $"{NameOf(troop)} do not fight as {NameOf(to)}.");
        return Done(Emptied(Merge(run, troop, to)));
    }

    /// <summary>A stack, or a part of it, goes to another legion: to one that is there, to a new one, or back to the hero.</summary>
    /// <param name="legion">None for the hero's; <see cref="New"/> founds one.</param>
    public RunStep Send(RunState run, string stack, int bodies, string? legion)
    {
        if (Fighting(run) is { } why) return No(run, why);
        var state = LegionState.Of(run);
        if (run.Stacks.FirstOrDefault(s => s.Id == stack) is not { } troop) return No(run, "There is no such stack.");
        if (bodies < 1 || bodies > troop.Bodies) return No(run, $"Send from 1 to {troop.Bodies}.");
        if (legion == New)
        {
            if (state.Others.Count >= T.SplitOff) return No(run, $"At most {T.SplitOff} legions can be split off.");
            legion = FormattableString.Invariant($"legion-{state.Founded + 1}");
            run = (state with { Founded = state.Founded + 1, Others = state.Others.Append(new Legion(legion, $"{NameOf(troop)} {state.Founded + 1}")).ToArray() }).In(run);
        }
        else if (legion is not null && state.Others.All(l => l.Id != legion)) return No(run, "There is no such legion.");
        if (troop.Legion == legion) return No(run, "It is there already.");

        // They fall in with their own kind where there are some, so sending some away and back leaves no crumbs.
        var kin = In(run, legion).FirstOrDefault(s => s.Species == troop.Species);
        if (kin is null && Full(run, legion) is { } full) return No(run, full);
        if (bodies < troop.Bodies) (run, troop) = SplitOff(run, troop, bodies, legion);
        else run = run with { Stacks = run.Stacks.Where(s => s.Id != troop.Id).Append(troop = troop with { Legion = legion, Leader = null }).ToArray() };
        return Done(Emptied(kin is null ? run : Merge(run, troop, kin)));
    }

    /// <summary>Puts a stack under someone who marches.</summary>
    public RunStep Lead(RunState run, string stack, string who)
    {
        if (Fighting(run) is { } why) return No(run, why);
        if (run.Stacks.FirstOrDefault(s => s.Id == stack) is not { Legion: null } led) return No(run, "There is no such stack beside the hero.");
        if (run.Find(who) is not { Legion: null } leader) return No(run, "There is nobody of that name who marches.");
        if (run.LeaderOf(led) == who) return No(run, $"{leader.Name} leads them already.");
        if (who != RunState.HeroId && In(run, null).Count(s => s.Leader == who) >= T.Leads) return No(run, $"{leader.Name} leads {T.Leads} stacks, and nobody but the hero can lead more.");
        return Done(Under(run, s => s.Id == stack, who == RunState.HeroId ? null : who));
    }

    /// <summary>A commander joins the march, or goes to rest in camp and leaves their stacks to the hero.</summary>
    public RunStep Station(RunState run, string who, bool marches)
    {
        if (Fighting(run) is { } why) return No(run, why);
        if (who == RunState.HeroId) return No(run, "The hero always marches.");
        if (run.Find(who) is not { } p) return No(run, "There is nobody of that name.");
        if (p.Legion is null == marches) return No(run, marches ? $"{p.Name} marches already." : $"{p.Name} rests already.");
        if (marches && _objects(run, who) is { } unwilling) return No(run, unwilling);
        var places = _content.Tuning.Starts.Commanders.Count;
        if (marches && run.People.Count(x => x.Legion is null) > places) return No(run, $"A legion has {places} places for commanders, and all are taken.");
        return Done(marches ? run.With(who, x => x with { Legion = null }) : Rests(run, who));
    }

    /// <summary>To camp; whom they led is the hero's again.</summary>
    static RunState Rests(RunState run, string who) => Under(run.With(who, x => x with { Legion = Person.Resting }), s => s.Leader == who, null);

    static RunState Under(RunState run, Func<Stack, bool> which, string? leader) => run with { Stacks = run.Stacks.Select(s => which(s) ? s with { Leader = leader } : s).ToArray() };

    public RunStep Rename(RunState run, string legion, string name)
    {
        var state = LegionState.Of(run);
        if (state.Others.All(l => l.Id != legion)) return No(run, "There is no such legion.");
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 24) return No(run, "A name has 1 to 24 letters.");
        return Done((state with { Others = state.Others.Select(l => l.Id == legion ? l with { Name = name.Trim() } : l).ToArray() }).In(run));
    }

    /// <summary>Takes in some of those who laid down their arms; the others go home.</summary>
    public RunStep Accept(RunState run, int bodies)
    {
        if (Fighting(run) is { } why) return No(run, why);
        var state = LegionState.Of(run);
        if (state.After?.Yielded is not { } offer) return No(run, "Nobody asks to march with you.");
        if (bodies < 1 || bodies > offer.Bodies) return No(run, $"Take from 1 to {offer.Bodies}.");
        var step = Welcome(run, offer.Species, bodies, offer.Xp);
        return step.Refusal is null ? Done((state with { After = state.After with { Yielded = null } }).In(step.Run)) : step;
    }

    /// <summary>Bodies that come to march with the hero, wherever from: to their own kind, or to a place of their own.</summary>
    /// <param name="xp">What they have learned already.</param>
    public RunStep Welcome(RunState run, string species, int bodies, int xp = 0)
    {
        var kind = In(run, null).Where(s => s.Species == species).ToArray();
        // Whoever was raised as one stays one: newcomers join them when the player says so, or when there is no other place.
        var kin = kind.FirstOrDefault(s => !_apart(run, s.Id)) ?? (Full(run, null) is null ? null : kind.FirstOrDefault());
        if (kin is null && Full(run, null) is { } full) return No(run, full);
        if (kin is null) run = run.WithStack(species, bodies, xp: xp);
        else run = run with { Stacks = run.Stacks.Select(s => s.Id == kin.Id ? s.Joined(bodies, xp) : s).ToArray() };
        return Done(_tell(run, new StackChange(StackChange.Came, kin?.Id ?? run.Stacks[^1].Id, null, bodies, (kin?.Bodies ?? 0) + bodies)));
    }

    (RunState Run, Stack Part) SplitOff(RunState run, Stack troop, int bodies, string? legion)
    {
        run = (run with { Stacks = run.Stacks.Select(s => s.Id == troop.Id ? s with { Bodies = s.Bodies - bodies } : s).ToArray() }).WithStack(troop.Species, bodies, legion, troop.Xp);
        var part = run.Stacks[^1];
        return (_tell(run, new StackChange(StackChange.Split, troop.Id, part.Id, bodies, troop.Bodies)), part);
    }

    RunState Merge(RunState run, Stack troop, Stack to) => _tell(run with
    {
        Stacks = run.Stacks.Where(s => s.Id != troop.Id).Select(s => s.Id == to.Id ? s.Joined(troop.Bodies, troop.Xp) : s).ToArray(),
    }, new StackChange(StackChange.Joined, troop.Id, to.Id, troop.Bodies, troop.Bodies));

    /// <summary>A legion nobody stands in any more is no legion.</summary>
    static RunState Emptied(RunState run)
    {
        var state = LegionState.Of(run);
        var standing = state.Others.Where(l => In(run, l.Id).Any()).ToArray();
        return standing.Length == state.Others.Count ? run : (state with { Others = standing }).In(run);
    }

    string? Full(RunState run, string? legion) => In(run, legion).Count() >= T.Stacks ? $"A legion has {T.Stacks} places for stacks, and all are taken." : null;

    static string? Fighting(RunState run) => run.Battle is null ? null : "Finish the battle first.";

    public const string New = "new";

    /// <summary>Some of all who were beaten in a contract only went down, and would rather march with the winner. They are of the
    /// kind there was most of.</summary>
    public IReadOnlyList<Alive> Spares(FightStory story)
    {
        var beaten = story.Won && story.Fight.From == Offer.Maker ? story.Remains.Where(r => r.Side == Side.Enemy && !r.Unique).ToArray() : Array.Empty<Remains>();
        return beaten.MaxBy(r => r.Started) is not { } most ? Array.Empty<Alive>() : new[] { new Alive(most.Species, Math.Clamp(beaten.Sum(r => r.Started) * T.Yields / 100, 1, most.Started)) };
    }

    /// <summary>After any fight: the dead stay dead, whoever was hardly led may walk away, and beaten enemies may ask to
    /// come along. All of it is drawn from the seed, so loading a save changes nothing.</summary>
    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var (fell, down, left) = (new List<Count>(), new List<string>(), new List<Count>());
        foreach (var f in before.Live!.Fighters.Where(f => f.Side == Side.Warband && f.Build.Id is not null and not RunState.HeroId))
        {
            if (after.Find(f.Build.Id!) is { } leader)
            {
                if (!f.Fell) continue;
                down.Add(leader.Id);
// Who led them waits in camp until the player says otherwise, and the stacks wait for them.
                after = after.With(leader.Id, p => p with { Legion = Person.Resting });
                continue;
            }
            var stack = after.Stacks.First(s => s.Id == f.Build.Id);
            // A body that only an item lent them is not theirs to keep.
            var bodies = f.Fell ? 0 : Math.Min(f.Bodies, stack.Bodies);
            var lost = stack.Bodies - bodies;
            if (lost > 0)
            {
                fell.Add(new(stack.Species, lost));
                after = _tell(With(after, stack.Id, bodies), new StackChange(StackChange.Fell, stack.Id, null, lost, stack.Bodies));
            }
            if (bodies == 0 || LeavingChance(f.Build.Known.Of<Share>(LegionPart.Name)) is not (> 0 and var chance) || !before.Draw("leaves", stack.Id).Chance(chance)) continue;
            left.Add(new(stack.Species, bodies));
            after = _tell(With(after, stack.Id, 0), new StackChange(StackChange.Left, stack.Id, null, bodies, bodies));
        }
        var yielded = story.Alive.Count == 0 ? null : new Count(story.Alive[0].Species, story.Alive[0].Bodies) { Xp = Levels.At(_content, story.Fight.Level) };
        return (LegionState.Of(after) with { After = new Aftermath(fell, down, left, yielded) }).In(after);
    }

    static RunState With(RunState run, string stack, int bodies) => run with
    {
        Stacks = (bodies == 0 ? run.Stacks.Where(s => s.Id != stack) : run.Stacks.Select(s => s.Id == stack ? s with { Bodies = bodies } : s)).ToArray(),
    };

    /// <summary>Percent. Shown before the fight, drawn after it.</summary>
    public int LeavingChance(Share? share) => share is null ? 0 : (int)Math.Ceiling(Math.Max(0, T.LeavesBelow - Math.Max(share.Control, _content.Tuning.Control.Least)) * T.LeavesPerPoint);
}
