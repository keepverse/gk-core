namespace Keepverse.Rpg;

public sealed record Meter(int Now, int Max);
/// <param name="Kind">What a fact is about, for a page that shows some apart: trait, scores, carries, skills or nodes, or the id of a record.</param>
public sealed record Fact(string Name, string Value, string? Kind = null);
public sealed record ActorView(string Id, string Kind, string Name, string Side, string Rank, Hex At, Meter Hp, Meter Bodies, int Ward,
    IReadOnlyList<StatusView> Statuses, IReadOnlyList<Fact> Facts, string? Weapon, OutfitView? Worn)
{
    /// <summary>Percent of the player's will it carries out; 100 when it obeys.</summary>
    public decimal Control { get; init; } = 100;
    /// <summary>What one of its bodies has left of whatever it can run low of.</summary>
    public IReadOnlyList<PoolView> Pools { get; init; } = Array.Empty<PoolView>();
    /// <summary>Which of its side's stacks it is, or which of its leaders, from 1: two stacks of one kind share a name.</summary>
    public int Place { get; init; } = 1;
    /// <summary>How near the next turn of its own is, out of 100.</summary>
    public decimal Tug { get; init; }
    /// <summary>It bears something it could put down.</summary>
    public bool Carries { get; init; }
    /// <summary>What it bore lies on the ground.</summary>
    public bool Down { get; init; }
}
/// <summary>A pack on the ground, or on the back of whoever took it. There may be more than one on a hex. One that was carried off
/// is no longer told.</summary>
/// <param name="Side">Whose it was.</param>
/// <param name="By">The enemy who has it.</param>
/// <param name="Off">In which of its next turns that one is over the rim with it, if nobody stops it; none when it gets nowhere or does not go.</param>
/// <param name="Stays">That one fights on with it for now: what it bears is not worth what it would give up.</param>
public sealed record PileView(Hex At, string Owner, string Side, IReadOnlyList<Fact> Holds, string? By = null, int? Off = null, bool Stays = false);
public sealed record TakeView(string Owner, Hex At);
public sealed record TileView(Hex At, string Ground);
/// <param name="Astray">It will do as it likes in that turn, if nothing changes.</param>
public sealed record TurnView(string Actor, string Round, string State, bool Astray = false);
/// <param name="Amount">Its Ward and whatever is more than it had left included.</param>
public sealed record Harm(string Actor, int Amount, bool Falls);
public sealed record IntentView(string Actor, IReadOnlyList<Hex> Path, string? Target, string? Skill, int Amount, bool Sure)
{
    /// <summary>Everyone who will be hurt in that turn, itself too, by how much in all, and whether they fall: by its Quick and its
    /// Main, by what they are thrown against, by answers, and by what burns or bleeds.</summary>
    public IReadOnlyList<Harm> Harms { get; init; } = Array.Empty<Harm>();
    /// <summary>It will go over the rim.</summary>
    public bool Leaves { get; init; }
    /// <summary>The Quick it adds to this turn.</summary>
    public QuickIntent? Quick { get; init; }
    /// <summary>Packs it ends its turn on, and takes.</summary>
    public IReadOnlyList<TakeView> Takes { get; init; } = Array.Empty<TakeView>();
    /// <summary>In which of its turns it is over the rim with the packs it has or takes now, this one being the first. None when it
    /// has none, gets nowhere, or does not go yet.</summary>
    public int? Off { get; init; }
    /// <summary>It has packs and fights on with them for now.</summary>
    public bool Stays { get; init; }
}
/// <param name="Hexes">Where it takes its owner, step by step, or else what it covers.</param>
/// <param name="First">It comes before the Main.</param>
public sealed record QuickIntent(string Skill, string? Target, IReadOnlyList<Hex> Hexes, bool First);
/// <param name="Reach">How many hexes away it can be aimed now; 0 for one that is used on oneself.</param>
public sealed record SkillChoice(string Id, string Name, string Slot, IReadOnlyList<string> Tags, string Text, bool Open, bool Ready, string? Blocked, int Cooldown, IReadOnlyList<Hex> Targets,
    IReadOnlyList<NeedView> Missing, int Reach)
{
    public IReadOnlyList<CostView> Costs { get; init; } = Array.Empty<CostView>();
}
/// <param name="Amount">Less than nothing is what it gives back.</param>
public sealed record CostView(string Pool, string Name, int Amount);
public sealed record Choices(string Actor, IReadOnlyList<Hex> Move, IReadOnlyList<SkillChoice> Skills, bool CanHold, bool CanLeave, bool CanTakeBack, bool CanPutDown)
{
    /// <summary>The stance it holds: until it lets go it can do nothing else.</summary>
    public StanceView? Holds { get; init; }
}
/// <param name="Harder">Percent harder the blow on letting go is by now.</param>
/// <param name="Targets">Where that blow may go.</param>
public sealed record StanceView(string Id, string Name, int Harder, IReadOnlyList<Hex> Targets);
/// <param name="From">Where a charge down these hexes begins; none for a blow that falls on them.</param>
/// <param name="Harms">What it would do as everybody stands now, also to its owner.</param>
public sealed record MarkView(string Actor, string Skill, IReadOnlyList<Hex> Hexes, Hex? From, IReadOnlyList<Harm> Harms);
public sealed record ContractBrief(int Level, string Offer);
/// <summary>What happened before the player's first choice, from the field as it was set up. It is there until the first
/// order, and so long packs can still be put down by as many as like (battle.down).</summary>
public sealed record Before(BattleView From, IReadOnlyList<BattleEvent> Events);
public sealed record BattleView(string Title, int Round, int LastRound, int Radius, IReadOnlyList<TileView> Tiles, IReadOnlyList<ActorView> Actors,
    IReadOnlyList<TurnView> Order, IReadOnlyList<IntentView> Intents, Choices? Choices, string? Result,
    IReadOnlyList<TwistView> Twists, IReadOnlyList<MarkView> Marks, IReadOnlyDictionary<string, Word> Words, ContractBrief? Contract, OpeningView Opening, Before? Before)
{
    public IReadOnlyList<PileView> Piles { get; init; } = Array.Empty<PileView>();
}

public sealed record Change(int Before, int After);
public sealed record ActorOutcome(string Actor, Change Hp, Change Bodies, Hex? To, bool Falls, IReadOnlyList<StatusView> Statuses, IReadOnlyList<string> Notes)
{
    /// <summary>What it would have left of whatever it spends, where that changes.</summary>
    public IReadOnlyList<PoolOutcome> Pools { get; init; } = Array.Empty<PoolOutcome>();
}
/// <param name="Status">What having so little would do to it.</param>
public sealed record PoolOutcome(string Pool, string Name, Change Left, int Most, Word? Status);
public sealed record BattlePreview(IReadOnlyList<Hex> Path, IReadOnlyList<Hex> Area, IReadOnlyList<ActorOutcome> Outcomes, IReadOnlyList<TileView> Grounds, IReadOnlyList<IntentView> Intents,
    IReadOnlyList<BattleEvent> Events)
{
    /// <summary>It comes exactly like this. Otherwise some of it hangs on chance, and this is what it comes to on the whole.</summary>
    public bool Sure { get; init; } = true;
    /// <summary>All there would be then.</summary>
    public IReadOnlyList<PileView> Piles { get; init; } = Array.Empty<PileView>();
}
public sealed record BattleReport(IReadOnlyList<BattleEvent> Events, BattleView View);

/// <summary>A battle as screens see it.</summary>
public static class BattlePages
{
    public static BattleView View(BattleState s, Fight fight, Offer? contract = null) => Seen(s.SeenBy(Side.Warband), fight, contract);

    /// <summary>What of it the player knows.</summary>
    public static IReadOnlyList<BattleEvent> Known(IReadOnlyList<BattleEvent> events) => events.Any(e => e.Unknown == Side.Warband) ? events.Where(e => e.Unknown != Side.Warband).ToArray() : events;

    static BattleView Seen(BattleState s, Fight fight, Offer? contract) => new(fight.Title, s.Round, s.Content.Tuning.Rounds, s.Radius, Tiles(s, _ => true),
        s.Fighters.Where(f => f.StartBodies > 0 && !f.Left && !f.Veiled).Select(f => Actor(s, f)).ToArray(), Order(s), Forecast.Intents(s), ChoicesOf(s), ResultOf(s),
        s.Twists.Select(id => s.Content.Twists[id]).Select(t => new TwistView(t.Id, t.Name, t.Text)).ToArray(),
        s.Marks.Where(m => !Aim.Lost(s, m)).Select(m => new MarkView(s.Fighters[m.Owner].Name, m.Skill, Aim.Covered(s, m).Select(i => s.Field.Hexes[i]).ToArray(), s.Content.Skills[m.Skill].Shape == Shape.Charge ? s.Field.Hexes[m.From] : null, Forecast.Harms(s, m))).ToArray(),
        WordsOf(s), contract is null ? null : new ContractBrief(fight.Level, contract.Kind),
        CampPages.OpeningOf(s.Opening ?? s.Content.Openings.All[0]), s.Before is { } b ? new Before(View(b.From, fight, contract), Known(b.Events)) : null) { Piles = Piles(s) };

    static IReadOnlyList<PileView> Piles(BattleState s) => s.Piles.Select(p => (Pile: p, Of: s.Fighters[p.Owner], By: p.By is { } by ? s.Fighters[by] : null)).Where(x => x.By?.Left != true)
        .Select(x => new PileView(x.By?.Hex ?? s.Field.Hexes[x.Pile.At], x.Of.Name, x.Of.Side == Side.Warband ? "warband" : "enemy", s.Content.Parts.SelectMany(p => p.Lies(s.Content, x.Of.Build.Known)).ToArray(),
            x.By?.Name, x.By is null || !Minds.Leaves(s, x.By) ? null : Resolver.TurnsToLeave(s, x.By), x.By is not null && !Minds.Leaves(s, x.By))).ToArray();

    /// <summary>Words for whatever an event of this battle may name: the ground, the statuses, the rules, and all
    /// that anyone here, or still to come, is made of.</summary>
    static IReadOnlyDictionary<string, Word> WordsOf(BattleState s)
    {
        var c = s.Content;
        var ids = c.Grounds.All.Select(g => g.Id).Concat(c.Statuses.All.Select(x => x.Id)).Concat(RuleSource.All).Concat(c.Blows.Named).Concat(s.Twists).Concat(s.Opening is { } o ? new[] { o.Id } : Array.Empty<string>());
        foreach (var b in s.Fighters.Where(f => !f.Veiled).Select(f => f.Build).Concat(s.Arrivals.Select(a => a.Build)))
            ids = ids.Append(b.Species).Concat(b.Traits).Concat(c.SkillsOf(b)).Concat(b.Nodes).Concat(b.Gear.SelectMany(i => i.Affixes.Append(i.Base).Concat(i.Fabled is { } f ? new[] { f } : Array.Empty<string>())))
                .Concat(c.Species[b.Species].Gifts.Where(g => g.Rule is { Effect.Id: Effects.DelayedHit }).Select(g => g.Rule!.What!));
        return ids.Distinct().OrderBy(id => id, StringComparer.Ordinal).ToDictionary(id => id, id => c.WordOf(id)!);
    }

    /// <summary>What a command leads to: the rules run on a copy, then both boards are compared.</summary>
    public static BattlePreview Preview(BattleState before, BattleStep step, BattleCommand command)
    {
        before = before.SeenBy(Side.Warband);
        var after = step.State.SeenBy(Side.Warband);
        var acting = before.Current!.Name;
        var path = command.Do is "move" or "back" ? step.Events.OfType<Moved>().Where(m => m.Actor == acting).SelectMany(m => m.Path).ToArray() : Array.Empty<Hex>();
        var area = step.Events.OfType<Acted>().FirstOrDefault(a => a.Actor == acting && command.Do == "skill")?.Area ?? Array.Empty<Hex>();
        // A blow that lands later is shown as it would land if nobody moved.
        var (shown, events) = (after, step.Events);
        if (command.Skill is { } used && before.Content.Skills[used].Prepared && after.Current == after.Fighters[before.Current!.Id]) (shown, events) = Forecast.Landed(after, before.Current.Id);
        var warded = command.Skill is { } guard && before.Content.Skills[guard].Ward > 0 ? before.At(before.Field.IndexOf(command.At!.Value)) : null;
        var outcomes = shown.Fighters.Where(f => f.StartBodies > 0 && !f.Veiled).Select(f => Compare(before, shown, before.Fighters.ElementAtOrDefault(f.Id) ?? f, f, events, before.Content, f.Id == warded?.Id)).Where(o => o is not null)
            .Select(o => shown == after ? o! : o! with { Notes = o!.Notes.Prepend(before.Content.Words.Say("note.later")).ToArray() }).ToArray();
        return new(path, area, outcomes, Tiles(after, i => after.GroundAt(i) != before.GroundAt(i)), Forecast.Intents(after),
            step.Events.TakeWhile(e => e is not Turn t || after.Fighters.First(f => f.Name == t.Actor).Side == Side.Warband).ToArray()) { Piles = Piles(after), Sure = !step.Open };
    }

    static string? ResultOf(BattleState s) => s.Outcome switch { Outcome.Won => "won", Outcome.Lost => "lost", _ => null };

    /// <param name="warded">It was given Ward.</param>
    static ActorOutcome? Compare(BattleState from, BattleState to, Fighter was, Fighter now, IReadOnlyList<BattleEvent> events, RpgContent c, bool warded)
    {
        var (before, after) = (Statuses(from, was), Statuses(to, now));
        var notes = Notes(now, events, c);
        var moved = now.At != was.At;
        IEnumerable<Status> Wards(Fighter f) => f.Statuses.Where(s => c.Statuses[s.Id].Absorbs);
        if (warded && Wards(was).SequenceEqual(Wards(now))) notes = notes.Append(c.Words.Say("note.ward")).ToArray();
        var had = PoolPart.View(c, was.Fills).ToDictionary(p => p.Id, p => p.Left);
        var pools = PoolPart.View(c, now.Fills).Where(p => had.GetValueOrDefault(p.Id) != p.Left).Select(p => new PoolOutcome(p.Id, p.Name, new(had.GetValueOrDefault(p.Id), p.Left), p.Most, p.Status)).ToArray();
        if (was.Hp == now.Hp && was.Ward == now.Ward && !moved && before.SequenceEqual(after) && notes.Count == 0 && pools.Length == 0) return null;
        return new(now.Name, new(was.Hp, now.Hp), new(was.Bodies, now.Bodies), moved ? now.Hex : null, was.Alive && now.Fell, after, notes) { Pools = pools };
    }

    /// <summary>What comes more seldom than this, in percent, is not worth a note.</summary>
    const int Worth = 5;

    static IReadOnlyList<string> Notes(Fighter f, IReadOnlyList<BattleEvent> events, RpgContent c)
    {
        var notes = new List<string>();
        foreach (var e in events)
            switch (e)
            {
                case Hit h when h.Actor == f.Name:
                    if (c.Words.Rules.TryGetValue(h.Source, out var rule)) notes.Add(rule.Name);
                    notes.AddRange(h.Boosts.Select(c.NameOf));
                    notes.AddRange(h.Odds.Where(o => o.Chance >= Worth).Select(o => $"{c.NameOf(o.Id)} {o.Chance}%"));
                    break;
                case Impact i when i.Actor == f.Name: notes.Add(c.Words.Say("note.impact")); break;
                case Triggered t when t.Actor == f.Name: notes.Add(t.Name); break;
                case Left l when l.Actor == f.Name: notes.Add(c.NameOf(RuleSource.Leaving)); break;
            }
        if (f.Alive && f.Statuses.Any(s => c.Statuses[s.Id].FreezeAt is var at and > 0 && s.Stacks >= at)) notes.Add(c.Words.Say("note.frozen"));
        return notes.Distinct().ToArray();
    }

    static IReadOnlyList<TileView> Tiles(BattleState s, Func<int, bool> which) =>
        Enumerable.Range(0, s.Field.Count).Where(which).Select(i => new TileView(s.Field.Hexes[i], s.GroundAt(i).Id)).ToArray();

    static ActorView Actor(BattleState s, Fighter f)
    {
        // A page draws someone with a name unlike a crowd; no rule asks.
        var rank = !f.Build.Unique ? "troop" : f.Side == Side.Enemy ? "elite" : f.Build.Id is null or RunState.HeroId ? "hero" : "commander";
        return new(f.Name, f.Build.Species, f.Build.Name, f.Side == Side.Warband ? "warband" : "enemy", rank, f.Hex, new(f.Hp, f.MaxHp), new(f.Bodies, f.StartBodies), f.Ward, Statuses(s, f), Facts(s, f),
            s.Content.WeaponOf(f.Build.Gear), f.Build.Gear.Count > 0 ? CampPages.Outfit(s.Content, f.Build.Gear) : null)
        { Carries = f.Carries, Down = f.Down, Control = f.Stats.Control, Pools = PoolPart.View(s.Content, f.Fills), Tug = f.Tug, Place = 1 + s.Fighters.TakeWhile(o => o != f).Count(o => o.Side == f.Side && o.Build.Unique == f.Build.Unique) };
    }

    static IReadOnlyList<StatusView> Statuses(BattleState s, Fighter f) => !f.Alive ? Array.Empty<StatusView>()
        : f.Statuses.Where(x => !s.Content.Statuses[x.Id].Absorbs && !x.Immune).Select(x => x.Id).Distinct().OrderBy(id => id, StringComparer.Ordinal).Select(id => Resolver.View(s, f.Statuses, id)).ToArray();

    public static IReadOnlyList<Fact> Numbers(RpgContent c, Stats stats, int bodies)
    {
        var say = c.Words;
        var facts = new List<Fact>
        {
            new(say.Say("fact.armour"), GiftText.Plain((double)stats.Armour)), new(say.Say("fact.move"), GiftText.Plain(stats.Move)), new(say.Say("fact.speed"), GiftText.Plain(stats.Speed)),
        };
        if (stats.Strike is { } id && stats.Ability(id) is var a) facts.Add(new(say.Say("fact.strike"), say.Say("fact.strike.value", GiftText.Plain((double)(a.Damage * bodies)), a.Range)));
        return facts;
    }

    static IReadOnlyList<Fact> Facts(BattleState s, Fighter f)
    {
        var (c, say) = (s.Content, s.Content.Words);
        var facts = Numbers(c, f.Stats, f.Bodies).ToList();
        facts.Add(new(say.Say("fact.special"), c.TextOf(f.Build.Species)));
        facts.AddRange(c.Species[f.Build.Species].Skills.Select(x => c.Skills[x]).Where(x => x.Slot == Slot.Quick).Select(x => new Fact(x.Name, x.Text)));
        if (f.Side == Side.Enemy) facts.Add(new(say.Say("fact.about"), c.Species[f.Build.Species].Mind.About));
        if (f.Side == Side.Enemy) facts.AddRange(Known(c, f.Build, f.Stats));
        // Of what lies on the ground nothing weighs on them any more.
        facts.AddRange(c.Parts.Where(p => !f.Down || !p.Lies(c, f.Build.Known).Any()).SelectMany(p => p.Tells(c, f.Build.Known.With(PoolPart.Name, f.Fills))));
        return facts;
    }

    /// <summary>What makes someone of the other side more than a body of its species: its level, its trait, its points, what it
    /// wears, what it can do and the nodes it has.</summary>
    public static IEnumerable<Fact> Known(RpgContent c, Build b, Stats stats)
    {
        if (!b.Unique) yield break;
        var say = c.Words;
        Fact Of(string kind, string id) => new(say.Say("fact." + kind), $"{c.NameOf(id)}: {c.TextOf(id)}", kind);
        Fact Names(string kind, IEnumerable<string> ids) => new(say.Say("fact." + kind), string.Join(", ", ids.Select(c.NameOf)), kind);
        yield return new(say.Say("fact.level"), GiftText.Plain(b.Level), "level");
        foreach (var t in b.Traits) yield return Of("trait", t);
        yield return new(say.Say("fact.scores"), string.Join(", ", c.Attributes.All.Where(a => b.Scores[a.Id] > 1).OrderByDescending(a => b.Scores[a.Id]).Select(a => $"{a.Name} {b.Scores[a.Id]}")), "scores");
        foreach (var i in b.Gear)
            foreach (var id in (i.Fabled is { } f ? new[] { f } : new[] { i.Base }).Concat(i.Affixes)) yield return Of("carries", id);
        var learned = stats.Actor.Actions.Except(c.Species[b.Species].Skills).ToArray();
        if (learned.Length > 0) yield return Names("skills", learned);
        if (b.Nodes.Count > 0) yield return Names("nodes", b.Nodes);
    }

    /// <summary>The turns of this round and of the next, as far as they can be told. Who is quick is in it more than once, who is
    /// slow perhaps not at all.</summary>
    static IReadOnlyList<TurnView> Order(BattleState s)
    {
        if (ResultOf(s) is not null) return Array.Empty<TurnView>();
        TurnView Had(int id) => new(s.Fighters[id].Name, "now", "done");
        // Whoever has begun has had its pull for this turn.
        TurnView Will((Fighter Who, int At, int After) x) => new(x.Who.Name, x.At <= s.RoundEnds ? "now" : "next", "waiting",
            x.Who.Held && x.Who != s.Current ? x.After > 0 && x.Who.StrayAfter(x.After - 1) : x.Who.StrayAfter(x.After));
        var active = s.Current is { } f ? new[] { new TurnView(f.Name, "now", f.Begun ? "active" : "waiting", !f.Begun && f.Astray) } : Array.Empty<TurnView>();
        return s.Done.Where(id => s.Fighters[id].Alive).Select(Had).Concat(active).Concat(s.Coming(s.RoundEnds + s.Content.Tuning.Clock.Round).Select(Will)).ToArray();
    }

    static Choices? ChoicesOf(BattleState s)
    {
        if (s.Current is not { Begun: true } f) return null;
        return new(f.Name, Battle.Moves(s), s.Content.SkillsOf(f.Build).Select(id => Choice(s, f, s.Content.Skills[id])).ToArray(), Battle.CanHold(s), Battle.CanLeave(s), Battle.CanTakeBack(s), Battle.CanPutDown(s))
        {
            Holds = s.StanceOf(f) is { } held && s.Content.Statuses[held.Id] is { Stance: { } rule } e ? new StanceView(e.Id, e.Name, Rounding.HalfUp(Math.Min(rule.Most, rule.Riposte * held.Amount)), Battle.Ripostes(s)) : null,
        };
    }

    static SkillChoice Choice(BattleState s, Fighter f, SkillEntry skill)
    {
        var blocked = Battle.Blocked(s, f, skill.Id);
        return new(skill.Id, skill.Name, skill.Slot.ToString(), CampPages.SkillTags(f.Stats, skill), skill.Text,
            f.Stats.Actor.Actions.Contains(skill.Id), blocked is null, blocked, s.CooldownOf(f, skill.Id),
            blocked is null ? Battle.Targets(s, skill.Id) : Array.Empty<Hex>(),
            // What one is born with needs nothing.
            !f.Build.Learns.Contains(skill.Id) ? Array.Empty<NeedView>() : GiftText.Needs(s.Content, skill.Need, f.Build.Scores), f.Stats.Ability(skill.Id).Range) { Costs = f.Stats.Ability(skill.Id).Costs.Select(c => new CostView(c.Pool.Id, c.Pool.Name, c.Amount)).ToArray() };
    }
}
