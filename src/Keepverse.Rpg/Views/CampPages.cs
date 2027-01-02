using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Every page but the battle, read from a run.</summary>
internal sealed class CampPages
{
    readonly RpgRules _rules;
    readonly RpgContent _content;
    internal RpgContent Content => _content;
    readonly Run _run;
    readonly GearContributor _gear;

    public CampPages(RpgRules rules, Run run) => (_rules, _content, _run, _gear) = (rules, rules.Content, run, new GearContributor(rules.Content));

    public Sheet Sheet(RunState run, string who = RunState.HeroId) => Rpg.Sheet.Of(_rules, run, who);

    public IReadOnlyList<ChangeView> Changes(RunState before, RunState after, string who = RunState.HeroId) => Sheet(before, who).To(Sheet(after, who));

    public TitleView Title(IEnumerable<(string Id, RunState Run)> saves, int lost) => new(saves.Select(s => new SaveView(s.Id, Brief(s.Run with { Save = s.Id }), _run.NoteOf(s.Run), s.Run.Over)).ToArray(), true, lost);

    public CreationView Creation()
    {
        var c = _content;
        return new(c.Species.All.Select(s => new SpeciesView(s.Id, s.One, s.Text, new BlowView(s.Blow.Power, s.Blow.Range, s.Blow.Tags), c.Tuning.StartStacks.ToDictionary(k => k, k => c.StartBodies(s.Id, k)), OwnSkills(s))).ToArray(), c.Tuning.StartStacks.Select(s => new NamedKind(s, c.Species[s].Name, c.Species[s].Text, OwnSkills(c.Species[s]))).ToArray(),
            c.Attributes.All.Select(a => Attribute(a, 1)).ToArray(), c.Tuning.CreationPoints, c.Tuning.CreationMax,
            c.Bases.All.Where(b => b.Slot == GearSlot.Weapon && !b.Made).Select(b => Item(Run.Plain(b.Id, b.Id), null)).ToArray(),
            c.Presets.All.Select(p => new PresetView(p.Id, p.Name, p.Text, new HeroDraft("", p.Species, p.Weapon, p.Scores, p.Stack))).ToArray());
    }

    IReadOnlyList<OwnSkill> OwnSkills(SpeciesEntry s) => s.Skills.Select(id => _content.Skills[id]).Where(x => !x.Tags.Contains("Strike")).Select(x => new OwnSkill(x.Id, x.Name, x.Slot.ToString(), x.Text)).ToArray();

    public CampView Camp(RunState run, IReadOnlyList<string> warnings, IWeb? web)
    {
        var troops = run.March(_rules, run.Leaders(_rules)).Select(b => new TroopView(b.Species, b.Name, _rules.Stats(b).StartBodies)).ToArray();
        return new(Brief(run), troops, Notes(run), run.News, warnings, run.Day, run.At is { } at ? web?.Place(at) : null);
    }

    IReadOnlyList<string> Notes(RunState run)
    {
        var (say, notes) = (_content.Words, new List<string>());
        if (run.News is { } news)
        {
            notes.Add(say.Say(news.Won ? "camp.won" : "camp.lost", news.Xp));
            if (news.Levelled) notes.Add(say.Say("camp.level", run.Hero.Level(_content)));
        }
        if (run.Hero.PointsLeft(_content) is var points and > 0) notes.Add(say.Say("camp.points", points));
        if (run.Hero.NodesLeft(_content, run) is var nodes and > 0) notes.Add(say.Say("camp.nodes", nodes));
        if (run.Won + 1 == _content.Tuning.Contract.FabledWin) notes.Add(say.Say("camp.fabled"));
        if (run.Offers.Count > 0) notes.Add(say.Say("camp.board"));
        return notes;
    }

    /// <param name="days">How long any of them takes.</param>
    public IReadOnlyList<ContractView> Contracts(RunState run, int days)
    {
        var now = Sheet(run);
        return run.Offers.Select(o => Contract(run, now, o, days)).ToArray();
    }

    ContractView Contract(RunState run, Sheet now, Offer o, int days)
    {
        var f = o.Fight;
        // As many as will stand there: whoever leads them may bring more, or nobody.
        var setup = f.Setup(_content, new[] { run.HeroBuild(_rules) }, Array.Empty<Build>());
        var bodies = setup.Enemies.Select(p => p.Build).Concat(setup.Arrivals.Select(a => a.Build)).Select(b => _rules.Stats(new Subject(b, Array.Empty<Status>(), f.Twists)).StartBodies).ToArray();
        FoeView Foe(Foe x, int n, int? late) => new(x.Species, x.Title ?? _content.Species[x.Species].Name, bodies[n], x.Elite, late,
            (x.Elite ? Captain(f.Elite(_content, x, run.HeroBuild(_rules))) : Array.Empty<Fact>()).Concat(_content.Parts.SelectMany(p => p.Tells(_content, x.Kept ?? Kept.Nothing))).ToArray());
        var grounds = f.Ground.Select(g => g.Ground).Distinct().OrderBy(g => g, StringComparer.Ordinal).ToArray();
        return new(o.Id, o.Kind, f.Level, f.Title, f.Foes.Select((x, n) => Foe(x, n, null)).Concat(f.Late is { } l ? new[] { Foe(l.Foe, f.Foes.Count, l.Round) } : Array.Empty<FoeView>()).Where(x => x.Bodies > 0).ToArray(), grounds,
            f.Twists.Select(t => _content.Twists[t]).Select(t => new TwistView(t.Id, t.Name, t.Text)).ToArray(), Item(o.Promised, run.Hero.Scores), Learning.Of(_content, f),
            grounds.ToDictionary(g => g, g => _content.WordOf(g)!), Wearing(run, now, o.Promised), OpeningOf(_content.Openings[f.Opening]), days);
    }

    /// <summary>A captain before the fight: what it takes and gives, and what it is made of.</summary>
    IReadOnlyList<Fact> Captain(Build b) => _rules.Stats(b) is var stats
        ? BattlePages.Numbers(_content, stats, 1).Prepend(new Fact(_content.Words.Say("number.health"), GiftText.Plain(stats.MaxHp))).Concat(BattlePages.Known(_content, b, stats)).ToArray() : Array.Empty<Fact>();

    public static OpeningView OpeningOf(OpeningEntry o) => new(o.Id, o.Name, o.Text);

    public IReadOnlyList<ChangeView> Wearing(RunState run, Sheet now, Item item) => now.To(Sheet(run.With(RunState.HeroId, p => p with { Worn = p.WornWith(_content, item) })));

    public DropView Drop(RunState run)
    {
        var now = Sheet(run);
        return new((run.Spoils?.Items ?? Array.Empty<Item>()).Select(i => new DropItem(Item(i, run.Hero.Scores), Wearing(run, now, i))).ToArray(),
            run.News?.Xp ?? 0, run.News?.Levelled ?? false,
            run.Spoils is { Forgone: > 0 } s ? _content.Words.Say("drop.fell", run.Hero.Name, s.Forgone, s.Items.Count + s.Forgone) : null, (run.Spoils?.Home ?? Array.Empty<Item>()).Select(i => Item(i, run.Hero.Scores)).ToArray());
    }

    /// <summary>Anyone of the player's people. One page for all of them.</summary>
    public HeroView Hero(RunState run, string who = RunState.HeroId)
    {
        var (sheet, p) = (Sheet(run, who), run.Find(who)!);
        var earned = Skillset.Earned(_content, p.Species, p.Scores);
        ItemView? Worn(GearSlot slot) => p.Worn.FirstOrDefault(i => _run.SlotOf(i) == slot) is { } i ? Item(i, p.Scores) : null;
        return new(Brief(run, who), _content.Attributes.All.Select(a => Attribute(a, p.Scores[a.Id])).ToArray(), sheet.Numbers,
            _content.SkillsOf(run.BuildOf(_rules, p) with { Learns = _content.Tuning.Learn }).Select(id => _content.Skills[id]).Select(s => (Skill: s, Learned: Skillset.Places(_content, p.Species, s.Id)))
                .Select(x => new HeroSkill(x.Skill.Id, x.Skill.Name, x.Skill.Slot.ToString(), SkillTags(sheet.Hero, x.Skill), x.Skill.Text,
                    !x.Learned || earned.Contains(x.Skill.Id), NeedText.Of(_content, x.Skill.Need), GiftText.Needs(_content, x.Skill.Need, p.Scores)) { Carried = sheet.Hero.Actor.Actions.Contains(x.Skill.Id), Places = x.Learned }).ToArray(),
            new WornView(Worn(GearSlot.Weapon), Worn(GearSlot.Armour), Worn(GearSlot.Charm)), run.Bag.Select(i => Item(i, p.Scores)).ToArray(), sheet.Locked) { SkillPlaces = _content.Tuning.SkillPlaces, AgainPrice = Run.PriceOfAgain(_content, p), Pools = PoolPart.View(_content, run.BuildOf(_rules, p).Known) };
    }

    public TreeView Tree(RunState run, string who = RunState.HeroId)
    {
        var p = run.Find(who)!;
        var nodes = _content.Nodes.All.Select(n => new NodeView(n.Id, n.Name, n.Text, n.X, n.Y,
            p.Nodes.Contains(n.Id) ? "owned" : Rpg.Tree.Linked(_content, p.Nodes, n) && Rpg.Tree.Earned(p.Scores, n) ? "open" : "closed", NeedText.Of(_content, n.Need), n.Arm, GiftText.Needs(_content, n.Need, p.Scores)) { Asks = Stock.Needs(_content, run, p.PriceOf(n)) });
        return new(p.NodesLeft(_content, run), _content.Nodes.All.Count, nodes.Prepend(new NodeView(NodeEntry.Centre, _content.Words.Say("tree.centre"), "", 0, 0, "owned", "", null, Array.Empty<NeedView>())).ToArray(),
            _content.Nodes.All.SelectMany(n => n.Links.Select(l => (IReadOnlyList<string>)new[] { l, n.Id })).ToArray());
    }

    public HeroBrief Brief(RunState run, string who = RunState.HeroId)
    {
        var p = run.Find(who)!;
        var level = p.Level(_content);
        return new(p.Name, p.Species, level, Levels.Within(_content, p.Xp), Levels.ToNext(_content, level), p.PointsLeft(_content), p.NodesLeft(_content, run),
            Outfit(_content, p.Worn), run.Save, run.Out ?? "camp");
    }

    public static OutfitView Outfit(RpgContent c, IReadOnlyList<Item> worn)
    {
        PieceView? Piece(GearSlot slot) => worn.FirstOrDefault(i => c.Bases[i.Base].Slot == slot) is { } i ? new PieceView(i.Base, i.Fabled) : null;
        return new(Piece(GearSlot.Weapon), Piece(GearSlot.Armour), Piece(GearSlot.Charm));
    }

    public ItemView Item(Item i, IReadOnlyDictionary<string, int>? scores)
    {
        var item = _content.Bases[i.Base];
        var name = i.Fabled is { } f ? _content.Fabled[f].Name : string.Join(" ", i.Affixes.Select(a => _content.Affixes[a].Name).Take(1).Append(item.Name));
        return new(i.Id, i.Base, name, item.Slot.ToString(), i.Rarity.ToString().ToLowerInvariant(), i.Level, Gifts(i, scores), i.Fabled) { Once = i.Once };
    }

    /// <summary>A fabled item's rule is one sentence. Its separate gifts, and a base gift they cancel, would only blur it.</summary>
    IReadOnlyList<GiftView> Gifts(Item i, IReadOnlyDictionary<string, int>? scores)
    {
        var all = _gear.Of(i).ToArray();
        var cancelled = all.Where(g => g.Source == i.Fabled).Select(g => g.Gives).OfType<Gift.Number>().Where(n => n.Op == Op.More && n.Amount <= -100).ToArray();
        return all.Where(g => g.Source != i.Base || g.Gives is not Gift.Number n || !cancelled.Any(x => x.Channel == n.Channel && x.For.Covers(n.For)))
            .Select(g => g.Source == i.Fabled ? new GiftView(g.Source, _content.NameOf(g.Source), _content.TextOf(g.Source), "tag", Array.Empty<string>(), Array.Empty<NeedView>()) : GiftText.Of(_content, g, scores))
            .GroupBy(g => (g.From, g.Text)).Select(g => g.First()).ToArray();
    }

    AttributeView Attribute(AttributeEntry a, int score) => new(a.Id, a.Name, score,
        _content.Words.Say("attribute.each", string.Join(", ", a.PerPoint.Select(p => GiftText.NumberText(_content, p.Channel, p.Op, p.Amount, p.For))))) { Posture = a.Posture };

    /// <summary>The tags it really has for this hero; a closed skill shows its own.</summary>
    public static IReadOnlyList<string> SkillTags(Stats stats, SkillEntry s) =>
        (stats.Actor.Actions.Contains(s.Id) ? stats.Ability(s.Id).Tags.Tags : s.Tags).Where(t => t is not ("Main" or "Quick")).ToArray();
}
