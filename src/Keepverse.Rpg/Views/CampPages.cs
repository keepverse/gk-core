using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Every page but the battle, read from a run.</summary>
internal sealed class CampPages
{
    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly Run _run;
    readonly GearContributor _gear;

    public CampPages(RpgRules rules, Run run) => (_rules, _content, _run, _gear) = (rules, rules.Content, run, new GearContributor(rules.Content));

    public Sheet Sheet(RunState run) => new(_rules, run.Hero(_content));

    public TitleView Title(IEnumerable<(string Id, RunState Run)> saves) => new(saves.Select(s => new SaveView(s.Id, Brief(s.Run), _run.NoteOf(s.Run))).ToArray(), true);

    public CreationView Creation()
    {
        var c = _content;
        return new(c.Species.All.Select(s => new SpeciesView(s.Id, s.Name, s.Text, new(s.Troop, c.Units[s.Troop].Name))).ToArray(),
            c.Attributes.All.Select(a => Attribute(a, 1)).ToArray(), c.Tuning.CreationPoints, c.Tuning.CreationMax,
            c.Bases.All.Where(b => b.Slot == GearSlot.Weapon).Select(b => Item(Run.Plain(b.Id, b.Id), null)).ToArray(),
            c.Presets.All.Select(p => new PresetView(p.Id, p.Name, p.Text, new HeroDraft("", p.Species, p.Weapon, p.Scores))).ToArray());
    }

    public CampView Camp(RunState run)
    {
        var troop = Build.Troop(_content, run.Hero(_content));
        return new(Brief(run), new(troop.Body, troop.Name, _rules.Stats(troop).StartBodies), Notes(run));
    }

    IReadOnlyList<string> Notes(RunState run)
    {
        var (say, notes) = (_content.Words, new List<string>());
        if (run.News is { } news)
        {
            notes.Add(say.Say(news.Won ? "camp.won" : "camp.lost", news.Xp));
            if (news.Levelled) notes.Add(say.Say("camp.level", run.Level(_content)));
        }
        if (run.PointsLeft(_content) is var points and > 0) notes.Add(say.Say("camp.points", points));
        if (run.NodesLeft(_content) is var nodes and > 0) notes.Add(say.Say("camp.nodes", nodes));
        if (run.Won + 1 == _content.Tuning.Contract.FabledWin) notes.Add(say.Say("camp.fabled"));
        if (run.Offers.Count > 0) notes.Add(say.Say("camp.board"));
        return notes;
    }

    public IReadOnlyList<ContractView> Contracts(RunState run) => run.Offers.Select(o => new ContractView(o.Id, o.Kind, o.Level, o.Title,
        o.Foes.Select(f => Foe(f)).Concat(o.Late is { } l ? new[] { Foe(l.Foe) with { Name = _content.Words.Say("late.name", _content.Units[l.Foe.Unit].Name, l.Round) } } : Array.Empty<FoeView>()).ToArray(),
        o.Ground.Select(g => g.Ground).Distinct().OrderBy(g => g, StringComparer.Ordinal).ToArray(),
        o.Twists.Select(t => _content.Twists[t]).Select(t => new TwistView(t.Id, t.Name, t.Text)).ToArray(), Item(o.Promised, run.Scores), o.Xp)).ToArray();

    FoeView Foe(Foe f) => new(f.Unit, f.Title ?? _content.Units[f.Unit].Name, f.Bodies, f.Elite);

    public DropView Drop(RunState run)
    {
        var now = Sheet(run);
        return new((run.Spoils?.Items ?? Array.Empty<Item>()).Select(i => new DropItem(Item(i, run.Scores), now.To(Sheet(run with { Worn = _run.WornWith(run, i) })))).ToArray(),
            run.News?.Xp ?? 0, run.News?.Levelled ?? false);
    }

    public HeroView Hero(RunState run)
    {
        var sheet = Sheet(run);
        ItemView? Worn(GearSlot slot) => run.Worn.FirstOrDefault(i => _run.SlotOf(i) == slot) is { } i ? Item(i, run.Scores) : null;
        return new(Brief(run), _content.Attributes.All.Select(a => Attribute(a, run.Scores[a.Id])).ToArray(), sheet.Numbers,
            run.Hero(_content).Skills.Select(id => _content.Skills[id]).Select(s => new HeroSkill(s.Id, s.Name, s.Slot.ToString(), SkillTags(sheet.Hero, s), s.Text,
                sheet.Hero.Actor.Actions.Contains(s.Id), NeedText.Of(_content, s.Need))).ToArray(),
            new WornView(Worn(GearSlot.Weapon), Worn(GearSlot.Armour), Worn(GearSlot.Charm)), run.Bag.Select(i => Item(i, run.Scores)).ToArray(), sheet.Locked);
    }

    public TreeView Tree(RunState run)
    {
        var nodes = _content.Nodes.All.Select(n => new NodeView(n.Id, n.Name, n.Text, n.X, n.Y,
            run.Nodes.Contains(n.Id) ? "owned" : Rpg.Tree.Linked(_content, run.Nodes, n) && Rpg.Tree.Earned(run.Scores, n) ? "open" : "closed", NeedText.Of(_content, n.Need), n.Arm));
        return new(run.NodesLeft(_content), nodes.Prepend(new NodeView(NodeEntry.Centre, _content.Words.Say("tree.centre"), "", 0, 0, "owned", "", null)).ToArray(),
            _content.Nodes.All.SelectMany(n => n.Links.Select(l => (IReadOnlyList<string>)new[] { l, n.Id })).ToArray());
    }

    public HeroBrief Brief(RunState run)
    {
        var level = run.Level(_content);
        return new(run.Name, run.Species, level, Levels.Within(_content, run.Xp), Levels.ToNext(_content, level), run.PointsLeft(_content), run.NodesLeft(_content), _content.WeaponOf(run.Worn));
    }

    public ItemView Item(Item i, IReadOnlyDictionary<string, int>? scores)
    {
        var item = _content.Bases[i.Base];
        var name = i.Fabled is { } f ? _content.Fabled[f].Name : string.Join(" ", i.Affixes.Select(a => _content.Affixes[a].Name).Take(1).Append(item.Name));
        return new(i.Id, i.Base, name, item.Slot.ToString(), i.Rarity.ToString().ToLowerInvariant(), i.Level, _gear.Of(i).Select(g => GiftText.Of(_content, g, scores))
            .GroupBy(g => (g.Source, g.Text)).Select(g => g.First()).ToArray());
    }

    AttributeView Attribute(AttributeEntry a, int score) => new(a.Id, a.Name, score,
        _content.Words.Say("attribute.each", string.Join(", ", a.PerPoint.Select(p => GiftText.NumberText(_content, p.Channel, p.Op, p.Amount, p.For)))));

    /// <summary>The tags it really has for this hero; a closed skill shows its own.</summary>
    public static IReadOnlyList<string> SkillTags(Stats stats, SkillEntry s) =>
        (stats.Actor.Actions.Contains(s.Id) ? stats.Ability(s.Id).Tags.Tags : s.Tags).Where(t => t is not ("Main" or "Quick")).ToArray();
}
