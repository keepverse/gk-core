using System.Text.Json;
using Keepverse.Actor;
using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <summary>The end of somebody. Who they were is kept as <see cref="RunState.Dead"/>.</summary>
/// <param name="Where">The fight they did not come back from, or after which their wound killed them; empty when they died on the way.</param>
/// <param name="By">Who struck the last blow; none when the wound did it.</param>
public sealed record Grave(string Id, int Contract, string Where, string? By);

/// <param name="New">Who died and has not been bidden farewell.</param>
public sealed record Graves(IReadOnlyList<Grave> All, IReadOnlyList<string> New);

/// <summary>Something a dead one wore, and where it is now.</summary>
/// <param name="Where"><see cref="Home"/>, <see cref="Field"/>, <see cref="Captain"/> or <see cref="Gone"/>.</param>
/// <param name="By">Who wears it now: one of yours, or the captain.</param>
/// <param name="Offer">The contract that captain waits in.</param>
public sealed record LeftView(ItemView Item, string Where, string? By, string? Offer)
{
    public const string Home = "home";
    public const string Field = "field";
    public const string Captain = "captain";
    /// <summary>Given away since, or left behind.</summary>
    public const string Gone = "gone";
}

/// <param name="Until">Nights in camp until they are well.</param>
/// <param name="Left">Nights on the march until it is a step worse.</param>
/// <param name="Deadly">One more fall kills them.</param>
/// <param name="Price">Souls for one step better at once.</param>
/// <param name="Falls">What one more fall makes of it; none when they die of it.</param>
/// <param name="Doomed">The nights of one more contract kill them, whether they fall in it or not.</param>
public sealed record WoundView(string Who, string Name, int Tier, int Tiers, Word Word, int Health, int Until, int Left, bool Deadly, int Price, string? Falls, bool Doomed);
public sealed record GraveView(string Id, string Kind, string Name, int Level, int Contract, string Where, string? By, IReadOnlyList<Word> Traits, IReadOnlyList<LeftView> Left, OutfitView? Worn);
/// <param name="New">Ids of the dead nobody has bidden farewell yet.</param>
/// <param name="Falls">What a fall leaves on somebody who is well.</param>
/// <param name="Below">Whoever ends a fight with less than so many percent of their health is hurt too, without a fall.</param>
/// <param name="Low">And this is what that leaves on somebody who is well.</param>
public sealed record WoundsView(IReadOnlyList<WoundView> Hurt, IReadOnlyList<GraveView> Graves, IReadOnlyList<string> New, string? Over, string Falls, int Below, string Low);

/// <summary>Wounds of everyone with a name, the hero too: what a fight leaves of them, what a rest heals, and the graves of
/// those it was too much for. The dead stay dead.</summary>
public sealed class WoundPart : IActorPart, IGamePart
{
    public const string Name = "wounds";

    readonly WoundPart? _loaded;
    readonly GameTable? _table;
    WoundRules? _rules;
    int _tend;

    /// <summary>To be given to the content.</summary>
    public WoundPart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public WoundPart(WoundPart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    WoundRules R => _loaded?.R ?? _rules ?? throw new InvalidOperationException("wounds.json was not read");
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        _rules = new(n.Children("tiers").Select(t => { var tier = new WoundTier(t.Text("id"), t.Text("name"), t.Text("text"), t.Int("health"), t.Int("rests")); t.End(); return tier; }).ToArray(), n.Int("below"), n.Int("fell"), n.Int("worsens"));
        _tend = n.Int("tend");
        n.End();
    }

    // ----- what it takes from an actor

    public object? Knows(RpgRules rules, RunState run, string who) => run.Find(who)?.Kept.Of<Wound>(Name);

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Hurts(this);

    sealed class Hurts : IContributor<Subject>
    {
        readonly WoundPart _part;
        public Hurts(WoundPart part) => _part = part;
        public string Id => Name;
        public Contributed From(Subject s) => s.Build.Known.Of<Wound>(Name) is { } wound
            ? Contributed.Of(new[] { new Contribution(RuleSource.Wounded, new Gift.Number("hp", Op.More, -_part.R.Tiers[wound.Tier - 1].Health, TagSet.Any), Need.None) }, "")
            : Contributed.Nothing("nobody is hurt");
    }

    /// <summary>Everybody who looks at them sees it, on the field too.</summary>
    public IEnumerable<Fact> Tells(RpgContent content, Kept known)
    {
        if (known.Of<Wound>(Name) is { } wound && R.Tiers[wound.Tier - 1] is var tier) yield return new(tier.Name, Healing.Deadly(R, wound) ? "one more fall kills" : tier.Text, Name);
    }

    // ----- what the player sees and does

    static Graves GravesOf(RunState run) => run.Kept.Of<Graves>(Name) ?? new(Array.Empty<Grave>(), Array.Empty<string>());

    LeftView Left(RunState run, Item i)
    {
        var item = _table!.Pages.Item(i, null);
        // The player lies where they fell, with all they wore.
        if (run.People.FirstOrDefault(p => p.Worn.Any(w => w.Id == i.Id)) is { } wearer) return run.Dead.Any(d => d.Id == wearer.Id) ? new(item, LeftView.Field, null, null) : new(item, LeftView.Home, wearer.Name, null);
        if (run.Offers.FirstOrDefault(o => o.Promised.Id == i.Id) is { } offer) return new(item, LeftView.Captain, offer.Fight.Captain?.Title, offer.Id);
        return new(item, run.Lost.Any(l => l.Id == i.Id) ? LeftView.Field : run.Bag.Any(b => b.Id == i.Id) ? LeftView.Home : LeftView.Gone, null, null);
    }
    int Price(Wound w) => _loaded!._tend * w.Tier;

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };

    /// <summary>Who would not live through the nights of a contract: they are let go by on a copy, and nobody has to count.</summary>
    IReadOnlyList<string> Doomed(RunState run) => run.Battle is null && run.Over is null && run.People.Any(p => p.Legion is null && Healing.Deadly(R, p.Kept.Of<Wound>(Name)))
        ? _table!.Days(run, NightSpent.Contract).Dead.Skip(run.Dead.Count).Select(p => p.Id).ToArray() : Array.Empty<string>();

    WoundsView View(RunState run) => Doomed(run) is var doomed ? new(
        run.People.Where(p => run.Dead.All(d => d.Id != p.Id)).Select(p => (p, Wound: p.Kept.Of<Wound>(Name))).Where(x => x.Wound is not null).Select(x =>
        {
            var (w, tier) = (x.Wound!, R.Tiers[x.Wound!.Tier - 1]);
            return new WoundView(x.p.Id, x.p.Name, w.Tier, R.Tiers.Count, new(tier.Name, tier.Text), tier.Health, Healing.Until(R, w), Healing.Left(R, w), Healing.Deadly(R, w), Price(w), After(w, Through.Fell), doomed.Contains(x.p.Id));
        }).ToArray(),
        GravesOf(run).All.Select(g => run.Dead.First(d => d.Id == g.Id) is var p ? new GraveView(g.Id, p.Species, p.Name, p.Level(C), g.Contract, g.Where, g.By, p.Traits.Select(t => C.WordOf(t)).OfType<Word>().ToArray(),
            p.Worn.Select(i => Left(run, i)).ToArray(), p.Worn.Count > 0 ? CampPages.Outfit(C, p.Worn) : null) : null!).ToArray(), GravesOf(run).New, run.Over, After(null, Through.Fell)!, R.Below, After(null, Through.Hurt)!) : null!;

    string? After(Wound? was, Through how) => Healing.After(R, was, how).Now is { } w ? R.Tiers[w.Tier - 1].Name : null;

    public IEnumerable<Command> Commands => new[]
    {
        new Command("wound.tend", (run, give) => Tend(run, Given.Text(give, "who"))) { Gives = step => View(step.Run), Shows = (_, step, _) => View(step.Run) },
        new Command("wound.farewell", (run, _) => GravesOf(run) is { New.Count: > 0 } g ? RunStep.To(run with { Kept = run.Kept.With(Name, g with { New = Array.Empty<string>() }) }) : RunStep.No(run, "There is nobody to part from.")) { Gives = step => View(step.Run) },
    };

    RunStep Tend(RunState run, string who)
    {
        if (run.Battle is not null) return RunStep.No(run, "Finish the battle first.");
        if (run.Find(who) is not { } p) return RunStep.No(run, "There is nobody of that name.");
        if (p.Kept.Of<Wound>(Name) is not { } wound) return RunStep.No(run, $"{p.Name} is well.");
        return Purse.Short(run, Price(wound)) is { } poor ? RunStep.No(run, poor) : RunStep.To(Purse.Pays(Now(run, p, Healing.Better(wound)), Price(wound)));
    }

    static RunState Now(RunState run, Person p, Wound? wound) => run.With(p.Id, x => x with { Kept = wound is null ? x.Kept.Without(Name) : x.Kept.With(Name, wound) });

    /// <summary>The press is no cure: whoever is hurt would not live through it.</summary>
    public string? Keeps(RunState run, string who) => run.Find(who) is { } p && p.Kept.Of<Wound>(Name) is not null ? $"{p.Name} is hurt, and would not live through it. Let them heal first." : null;

    // ----- what time does

    /// <summary>Who stays in camp heals. Who is on the way with a wound gets worse, and may die of it; on the road that is everybody.</summary>
    public RunState Night(RunState run, NightSpent night)
    {
        foreach (var p in run.People)
        {
            if (p.Kept.Of<Wound>(Name) is not { } was) continue;
            var (wound, dies) = Healing.After(R, was, p.Legion is not null && night.Where != NightSpent.Road || night.Where == NightSpent.Camp || night.Rested ? Through.Rested : Through.Whole);
            run = dies ? Dies(run, p, run.Contract, "", null, home: true) : Now(run, p, wound);
        }
        return run;
    }

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var fought = before.Live!.Fighters.Where(f => f.Side == Side.Warband && f.Build.Id is not null).ToDictionary(f => f.Build.Id!);
        foreach (var p in after.People)
        {
            // The nights count the time; a fight counts only for what it did to them.
            if (fought.GetValueOrDefault(p.Id) is not { } f || !f.Fell && 100m * f.Hp >= R.Below * (decimal)f.MaxHp) continue;
            var (wound, dies) = Healing.After(R, p.Kept.Of<Wound>(Name), f.Fell ? Through.Fell : Through.Hurt);
            after = dies ? Dies(after, p, before.Contract, story.Fight.Title, Killer(story, f.Name), story.Won) : Now(after, p, wound);
        }
        return after;
    }

    static string? Killer(FightStory story, string? actor) => story.Fallen.LastOrDefault(f => f.Actor == actor)?.By is { } killer ? story.Remains.FirstOrDefault(r => r.Actor == killer)?.Called : null;

    /// <param name="where">The fight; empty when it was on the way.</param>
    /// <param name="home">Others were there to carry home what they wore.</param>
    RunState Dies(RunState run, Person p, int contract, string where, string? by, bool home)
    {
        var graves = GravesOf(run);
        run = run with { Kept = run.Kept.With(Name, new Graves(graves.All.Append(new(p.Id, contract, where, by)).ToArray(), graves.New.Append(p.Id).ToArray())), Dead = run.Dead.Append(p).ToArray() };
        // Whether the player is born anew, rescued or gone for good is for the story engine to judge. Until it does, everything waits.
        if (p.Id == run.Player) return run with { Over = $"{p.Name}, who you were, is dead. The tale waits here." };
        // What they wore is carried home after a win. Otherwise it lies on a field that others hold.
        run = run with { People = run.People.Where(x => x.Id != p.Id).ToArray(), Stacks = run.Stacks.Select(s => s.Leader == p.Id ? s with { Leader = null } : s).ToArray() };
        var left = p.Worn.Select(i => i with { Once = p.Name }).ToArray();
        return home ? run with { Bag = run.Bag.Concat(left).ToArray() } : run with { Lost = run.Lost.Concat(left).ToArray() };
    }
}
