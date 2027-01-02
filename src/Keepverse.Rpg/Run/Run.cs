namespace Keepverse.Rpg;

/// <summary>The run after a command, what the battle did meanwhile, or why the command is refused.</summary>
public sealed record RunStep(RunState Run, IReadOnlyList<BattleEvent> Events, string? Refusal = null)
{
    /// <summary>A page the player should look at next, when it is not simply where the run is.</summary>
    public string? Goes { get; init; }

    /// <summary>What happened that is not of a battle, for the part that did it to pass on.</summary>
    public IReadOnlyList<object> Told { get; init; } = Array.Empty<object>();

    internal static RunStep To(RunState run) => new(run, Array.Empty<BattleEvent>());
    internal static RunStep No(RunState? run, string why) => new(run ?? new RunState(), Array.Empty<BattleEvent>(), why);
}

/// <summary>Everything a player does between and around battles, as functions from one run to the next.</summary>
public sealed class Run
{
    readonly RpgRules _rules;
    readonly RpgContent _content;

    public Run(RpgRules rules) => (_rules, _content) = (rules, rules.Content);

    /// <param name="weapon">None for whoever fights with what it was born with.</param>
    /// <param name="stack">The species whose bodies march along.</param>
    public RunStep Create(ulong seed, string name, string species, string? weapon, string stack, IReadOnlyDictionary<string, int> scores)
    {
        if (RefuseDraft(name, species, weapon, stack, scores) is { } why) return RunStep.No(null, why);
        if (Spent(scores) < _content.Tuning.CreationPoints) return RunStep.No(null, $"You still have {_content.Tuning.CreationPoints - Spent(scores)} points to spend.");
        return RunStep.To(Board(Draft(seed, name.Trim(), species, weapon, stack, scores)));
    }

    /// <summary>The hero a draft would be, for the preview; it may have points left.</summary>
    internal string? RefuseDraft(string name, string species, string? weapon, string stack, IReadOnlyDictionary<string, int> scores)
    {
        var t = _content.Tuning;
        if (string.IsNullOrWhiteSpace(name) || name.Trim().Length > 24) return "A name has 1 to 24 letters.";
        if (!_content.Species.Has(species)) return "There is no such species.";
        if (weapon is not null && _content.Bases.Find(weapon) is not { Slot: GearSlot.Weapon }) return "That is not a weapon.";
        if (!t.StartStacks.Contains(stack)) return "Nobody of that kind would march with a stranger.";
        if (_content.Attributes.All.Any(a => !scores.ContainsKey(a.Id)) || scores.Count != _content.Attributes.All.Count) return $"A hero has exactly these attributes: {string.Join(", ", _content.Attributes.All.Select(a => a.Name))}.";
        if (scores.Values.Any(v => v < 1 || v > t.CreationMax)) return $"An attribute starts between 1 and {t.CreationMax}.";
        return Spent(scores) > t.CreationPoints ? $"You have only {t.CreationPoints} points." : null;
    }

    int Spent(IReadOnlyDictionary<string, int> scores) => scores.Values.Sum() - _content.Attributes.All.Count;

    internal RunState Draft(ulong seed, string name, string species, string? weapon, string stack, IReadOnlyDictionary<string, int> scores) => new RunState
    {
        Seed = seed,
        People = new[]
        {
            new Person(RunState.HeroId, name, species)
            {
                Scores = new SortedDictionary<string, int>(scores.ToDictionary(s => s.Key, s => s.Value), StringComparer.Ordinal),
                Worn = (weapon is null ? Array.Empty<Item>() : new[] { Plain("start-weapon", weapon) }).Append(Plain("start-armour", _content.Tuning.StartArmour)).ToArray(),
            },
        },
    }.WithStack(stack, _content.StartBodies(species, stack));

    internal static Item Plain(string id, string item) => new(id, item, Rarity.Plain, 1, Array.Empty<string>());

    /// <summary>A new board of contracts.</summary>
    internal RunState Board(RunState run)
    {
        var prizes = new DropMaker(_rules, run);
        var offers = OfferMaker.Draw(_rules, run, prizes);
        return run with { Offers = offers, Seen = prizes.Seen, Captains = offers.Where(o => o.Fight.Captain is not null).Select(o => new Captain(o.Fight.Captain!.Species, o.Fight.Opening)).ToArray() };
    }

    /// <summary>Stays in camp for as long as a fight takes. Somebody else takes the best contract of the board meanwhile; the last one
    /// nobody wants, so that there is always a way on.</summary>
    public RunStep Rest(RunState run) => (run.Place == "camp" ? null : Busy(run) ?? OnTheRoad(run) ?? "Come back to camp first.") is { } why ? RunStep.No(run, why)
        : RunStep.To(run with { Offers = run.Offers.Take(Math.Max(1, run.Offers.Count - 1)).ToArray(), News = null });

    public RunStep Take(RunState run, string offer)
    {
        if (Busy(run) is { } why) return RunStep.No(run, why);
        if (run.Out is not null) return RunStep.No(run, OnTheRoad(run) ?? "The board hangs in the camp. Go back there first.");
        if (run.Offers.FirstOrDefault(o => o.Id == offer) is not { } chosen) return RunStep.No(run, "That contract is not on the board.");
        return Begin(run with { Taken = chosen, Offers = Array.Empty<Offer>(), News = null }, chosen.Fight);
    }

    /// <summary>Where every fight starts, whoever made it.</summary>
    internal RunStep Begin(RunState run, Fight fight)
    {
        var start = Battle.Start(_rules, run.Meet(_rules, fight));
        return new RunStep(run with { Battle = new BattleLog(fight, Array.Empty<BattleCommand>()), Live = start.State }, start.Events);
    }

    /// <summary>Before anything is ordered, as many as like may put their packs down. The fight begins anew with those on the ground.</summary>
    /// <param name="who">All of them, by their names on the field.</param>
    public RunStep Unload(RunState run, IReadOnlyList<string> who)
    {
        if (run.Battle is not { } log) return RunStep.No(run, "There is no battle.");
        if (log.Commands.Count > 0) return RunStep.No(run, "The fight is on. From here it takes a turn to put a pack down.");
        var loaded = Battle.Start(_rules, run.Meet(_rules, log.Fight)).State.Fighters.Where(f => f.Side == Side.Warband && f.Carries).Select(f => f.Name).ToArray();
        if (who.Except(loaded).FirstOrDefault() is { } empty) return RunStep.No(run, $"'{empty}' bears nothing.");
        var down = loaded.Where(who.Contains).ToArray();
        var start = Battle.Start(_rules, run.Meet(_rules, log.Fight, down));
        return new RunStep(run with { Battle = log with { Down = down.Length > 0 ? down : null }, Live = start.State }, start.Events);
    }

    public RunStep Act(RunState run, BattleCommand command)
    {
        if (run.Battle is not { } log) return RunStep.No(run, "There is no battle.");
        var step = Battle.Apply(run.Live!, command);
        return step.Refusal is { } why ? RunStep.No(run, why)
            : new RunStep(run with { Battle = log with { Commands = log.Commands.Append(command).ToArray() }, Live = step.State }, step.Events);
    }

    /// <summary>Walks off the field: to the spoils after a win, otherwise back to camp with what the fight was
    /// worth. Leaving a battle that still runs loses it.</summary>
    public RunStep Leave(RunState run)
    {
        if (run.Battle is null) return RunStep.No(run, "There is no battle.");
        var (live, contract, story) = (run.Live!, run.Taken!, FightStory.Of(_rules, run));
        var fallen = live.Fighters.Where(f => f.Side == Side.Enemy && f.Build.Unique && f.Fell).Select(f => f.Build.Name);
        var (after, lessons) = Learning.Shared(_content, run with { Battle = null, Live = null, Taken = null, Fallen = run.Fallen.Union(fallen).ToArray() }, live, story);
        after = after with { News = News.Of(_content, run, after, story.Won, lessons) };
        // What one of the player's dead wore comes home by itself; it is no prize to choose.
        if (story.Won && contract.Promised.Once is not null) after = after with { Lost = after.Lost.Where(i => i.Id != contract.Promised.Id).ToArray(), Bag = after.Bag.Append(contract.Promised).ToArray() };
        if (!story.Won) return RunStep.To(Board(after with { Contract = run.Contract + 1 }));
        var prizes = new DropMaker(_rules, after);
        var spoils = prizes.Table(contract, heroFell: live.Fighters[0].Fell);
        return RunStep.To(after with { Seen = prizes.Seen, Won = run.Won + 1, Best = Math.Max(run.Best, contract.Fight.Level), Spoils = spoils });
    }

    public RunStep TakeDrop(RunState run, string item)
    {
        if (run.Spoils is not { } spoils) return RunStep.No(run, "There is nothing to take.");
        if (spoils.Items.FirstOrDefault(i => i.Id == item) is not { } taken) return RunStep.No(run, "That item is not on offer.");
        return RunStep.To(Board(run with { Spoils = null, Bag = run.Bag.Append(taken).ToArray(), Contract = run.Contract + 1 }));
    }

    /// <param name="who">Whom it is for; the same for all that follow.</param>
    public RunStep Wear(RunState run, string item, string who = RunState.HeroId) => For(run, who, p =>
    {
        if (run.Bag.FirstOrDefault(i => i.Id == item) is not { } chosen) return RunStep.No(run, "That item is not in your bag.");
        return RunStep.To(run.With(who, x => x with { Worn = p.WornWith(_content, chosen) }) with { Bag = run.Bag.Where(i => i.Id != item).Concat(p.Worn.Where(i => SlotOf(i) == SlotOf(chosen))).ToArray() });
    });

    public RunStep Remove(RunState run, GearSlot slot, string who = RunState.HeroId) => For(run, who, p =>
    {
        if (p.Worn.FirstOrDefault(i => SlotOf(i) == slot) is not { } worn) return RunStep.No(run, "Nothing is worn there.");
        return RunStep.To(run.With(who, x => x with { Worn = p.Worn.Where(i => i != worn).ToArray() }) with { Bag = run.Bag.Append(worn).ToArray() });
    });

    /// <param name="by">How many points at once.</param>
    public RunStep Raise(RunState run, string attribute, string who = RunState.HeroId, int by = 1) => For(run, who, p =>
    {
        if (!_content.Attributes.Has(attribute)) return RunStep.No(run, "There is no such attribute.");
        if (by < 1) return RunStep.No(run, "Raise it by one at least.");
        var (left, price) = (p.PointsLeft(_content), _content.Tuning.PointXp);
        if (left < by) return RunStep.No(run, $"There is no point to spend. {by - left} more would cost {(by - left) * price - p.Xp % price} experience.");
        return RunStep.To(run.With(who, x => x with { Scores = new SortedDictionary<string, int>(p.Scores.ToDictionary(s => s.Key, s => s.Value + (s.Key == attribute ? by : 0)), StringComparer.Ordinal) }));
    });

    /// <summary>Spends every point that is left at once.</summary>
    /// <param name="way"><see cref="Even"/>, <see cref="Kind"/> as their kind does, or a posture.</param>
    public RunStep Spend(RunState run, string way, string who = RunState.HeroId) => For(run, who, p =>
    {
        var share = way == Kind ? _content.Species[p.Species].Share : _content.Attributes.All.Where(a => way == Even || a.Posture == way).ToDictionary(a => a.Id, _ => 1);
        if (share.Count == 0) return RunStep.No(run, $"There is no such way: {string.Join(", ", _content.Attributes.All.Select(a => a.Posture).Distinct().Prepend(Even).Prepend(Kind))}.");
        if (p.PointsLeft(_content) is not (> 0 and var points)) return RunStep.No(run, "There is no point to spend.");
        return RunStep.To(run.With(who, x => x with { Scores = Build.Spread(_content, p.Scores, share, points) }));
    });

    public const string Even = "even", Kind = "kind";

    /// <summary>Takes every attribute point back, those of creation too. What is worn stays on, its gifts waiting; a node
    /// whose need is no longer met closes, and so does one that hung on it.</summary>
    public RunStep ResetAttributes(RunState run, string who = RunState.HeroId) => For(run, who, p =>
    {
        if (p.Scores.Values.All(v => v == 1)) return RunStep.No(run, "No point is spent.");
        var scores = new SortedDictionary<string, int>(p.Scores.ToDictionary(s => s.Key, _ => 1), StringComparer.Ordinal);
        return Again(run, p, x => x with { Scores = scores, Nodes = Tree.Standing(_content, p.Nodes, scores) });
    });

    /// <summary>What it costs somebody to begin anew with their points or their nodes: nothing the first time, and each time more, or
    /// a player would refit their people for every fight.</summary>
    public static int PriceOfAgain(RpgContent c, Person p) => c.Tuning.AgainPrice * p.Again;

    RunStep Again(RunState run, Person p, Func<Person, Person> change) => Purse.Short(run, PriceOfAgain(_content, p)) is { } poor ? RunStep.No(run, poor)
        : RunStep.To(Purse.Pays(run, PriceOfAgain(_content, p)).With(p.Id, x => change(x) with { Again = x.Again + 1 }));

    public RunStep OpenNode(RunState run, string node, string who = RunState.HeroId) => For(run, who, p =>
    {
        if (_content.Nodes.Find(node) is not { } entry) return RunStep.No(run, "There is no such node.");
        if (p.Nodes.Contains(node)) return RunStep.No(run, "That node is already open.");
        if (!Tree.Linked(_content, p.Nodes, entry)) return RunStep.No(run, "Open a node next to it first.");
        if (!Tree.Earned(p.Scores, entry)) return RunStep.No(run, $"Needs {NeedText.Of(_content, entry.Need)}.");
        // What was paid for once is known for good: it only has to be earned again.
        var price = p.PriceOf(entry);
        if (Stock.Short(_content, run, price) is { } poor) return RunStep.No(run, poor);
        return RunStep.To(Stock.Pays(run, price).With(who, x => x with { Nodes = p.Nodes.Append(node).ToArray(), Paid = p.Paid.Union(new[] { node }).ToArray() }));
    });

    /// <summary>Who everybody hands on to what they learn, as a school raises one of its own; nobody, when each learns for themselves.</summary>
    public RunStep Teach(RunState run, string? who) => who is null
        ? Busy(run) is { } why ? RunStep.No(run, why) : run.Pupil is null ? RunStep.No(run, "Everyone learns for themselves already.") : RunStep.To(run with { Pupil = null })
        : For(run, who, p => run.Pupil == who ? RunStep.No(run, $"They teach {p.Name} already.") : RunStep.To(run with { Pupil = who }));

    /// <param name="skills">Those learned skills that come along into a fight, in the order of their places.</param>
    public RunStep Carry(RunState run, IReadOnlyList<string> skills, string who = RunState.HeroId) => For(run, who, p =>
        Skillset.Refuse(_content, p, skills) is { } why ? RunStep.No(run, why) : RunStep.To(run.With(who, x => x with { Carries = skills })));

    public RunStep ResetNodes(RunState run, string who = RunState.HeroId) => For(run, who, p =>
        p.Nodes.Count == 0 ? RunStep.No(run, "No node is open.") : Again(run, p, x => x with { Nodes = Array.Empty<string>() }));

    static RunStep For(RunState run, string who, Func<Person, RunStep> what) =>
        Busy(run) is { } why ? RunStep.No(run, why) : run.Find(who) is { } p ? what(p) : RunStep.No(run, "There is nobody of that name.");

    /// <summary>One line about where a run stands, for a list of saves.</summary>
    internal string NoteOf(RunState run) => run.Battle is { } log ? log.Fight.Title : run.News is { } news ? _content.Words.Say(news.Won ? "camp.won" : "camp.lost", news.Xp) : "";

    internal GearSlot SlotOf(Item item) => _content.Bases[item.Base].Slot;

    public static string? OnTheRoad(RunState run) => run.Out == NightSpent.Road ? "You are on the road, and there is no camp before you arrive." : null;

    static string? Busy(RunState run) => run.Place switch
    {
        "battle" => "Finish the battle first.",
        "drop" => "Choose your reward first.",
        _ => null,
    };
}
