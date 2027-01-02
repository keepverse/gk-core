using System.Globalization;
using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <param name="Of">What it is about: a skill, the species of the stack, or none for the hero.</param>
public sealed record NumberView(string Id, string Name, string Value, IReadOnlyList<GiftView> Gifts, string? Of);

/// <summary>What a choice changes. Better is null when more is neither good nor bad.</summary>
/// <param name="Of">What it is about: a skill, the species of the stack, or none for the hero.</param>
public sealed record ChangeView(string Name, string Before, string After, bool? Better, string? Of);

/// <summary>Every number, tag and rule a hero brings to battle, read from the same <see cref="Stats"/> the battle
/// reads. A comparison is two sheets side by side; there is no second formula.</summary>
public sealed class Sheet
{
    /// <param name="Amount">Null for text, such as tags; for a rule, how many times it is there.</param>
    /// <param name="MoreIs">1 when more is better, -1 when less is.</param>
    sealed record Line(string Id, string Name, string Text, decimal? Amount, int MoreIs, bool Shown, IReadOnlyList<Contribution> From, string? Of = null, GiftView? Also = null);

    readonly RpgContent _content;
    readonly Build _hero, _troop;
    readonly List<Line> _lines = new();

    public Sheet(RpgRules rules, Build hero, Build troop)
    {
        (_content, _hero, _troop) = (rules.Content, hero, troop);
        Hero = rules.Stats(hero);
        Troop = rules.Stats(_troop);
        var say = _content.Words;
        Actor(Hero, "hero", n => n);
        Pools(Hero, "hero", n => n);
        Listed(Hero, "hero", n => n);
        Skills(Hero, "hero", n => n);
        Number("hero/mains", say.Say("number.mains"), Hero.Mains, 1, Hero, shown: Hero.Mains != 1, "mains");
        Number("hero/pincer", say.Say("number.pincer"), Pincer(Hero), 1, Hero, shown: false, "pincer");
        Number("troop/bodies", say.Say("number.troop", say.Say("number.bodies")), Troop.StartBodies, 1, Troop, true, "bodies");
        if (Troop.StartBodies > 0)
        {
            Actor(Troop, "troop", n => say.Say("number.troop", n));
            Pools(Troop, "troop", n => say.Say("number.troop", n));
            Listed(Troop, "troop", n => say.Say("number.troop", n));
            Skills(Troop, "troop", n => say.Say("number.troop", n));
        }
        Rules(Hero);
    }

    /// <summary>Someone of the player's people beside the stack their gifts would reach.</summary>
    public static Sheet Of(RpgRules rules, RunState run, string who = RunState.HeroId)
    {
        var leaders = run.Leaders(rules);
        var someone = leaders.FirstOrDefault(l => l.Id == who) ?? run.BuildOf(rules, run.Find(who)!);
        // Their gifts reach every stack they lead alike, so the first shows them; without any there are no troops to show.
        return new(rules, someone, run.March(rules, leaders).FirstOrDefault(b => ReferenceEquals(b.Manager, someone)) ?? Build.Stack(rules.Content, rules.Content.Tuning.StartStacks[0], someone.Level, 0, Side.Warband));
    }

    public Stats Hero { get; }
    public Stats Troop { get; }

    public IReadOnlyList<NumberView> Numbers => _lines.Where(l => l.Shown)
        .Select(l => new NumberView(l.Id, l.Name, l.Text, l.From.Select(g => GiftText.Of(_content, g, _hero.Scores)).Concat(l.Also is { } also ? new[] { also } : Array.Empty<GiftView>()).ToArray(), l.Of)).ToArray();

    /// <summary>One number by its id, unrounded; null when this hero has no such line.</summary>
    public decimal? ValueOf(string id) => _lines.Find(l => l.Id == id)?.Amount;

    /// <summary>The gifts carried that do nothing yet, skills aside: the sheet lists those with their own needs.</summary>
    public IReadOnlyList<GiftView> Locked => Hero.Actor.Locked.Where(c => c.Gives is not Gift.Action).Select(c => GiftText.Of(_content, c, _hero.Scores)).ToArray();

    /// <summary>What is different on <paramref name="after"/>.</summary>
    public IReadOnlyList<ChangeView> To(Sheet after)
    {
        var none = _content.Words.Say("change.none");
        var changes = new List<ChangeView>();
        foreach (var id in _lines.Concat(after._lines).Select(l => l.Id).Distinct())
        {
            var (was, now) = (_lines.Find(l => l.Id == id), after._lines.Find(l => l.Id == id));
            if (was?.Text == now?.Text) continue;
            var line = (now ?? was)!;
            // With a skill that goes, its cooldown is no gain.
            bool? better = line.MoreIs == 0 ? null : !Knows(after, id) ? false : !Knows(this, id) ? true : ((now?.Amount ?? 0) - (was?.Amount ?? 0)) * line.MoreIs > 0;
            changes.Add(new ChangeView(line.Name, was?.Text ?? none, now?.Text ?? none, better, line.Of));
        }
        return changes;
    }

    /// <summary>Whether the skill a line is about is there at all; yes for a line about anything else.</summary>
    static bool Knows(Sheet sheet, string line) => line.Split('/') is var at && (at.Length != 3 || (at[0] == "troop" ? sheet.Troop : sheet.Hero).Actor.Actions.Contains(at[1]));

    /// <summary>Something on <paramref name="after"/> is new or better: a number, a skill or a rule.</summary>
    public bool Gains(Sheet after) => after._lines.Any(now => _lines.Find(l => l.Id == now.Id) is var was && now.Text != was?.Text
        && (now.Amount is null || ((now.Amount ?? 0) - (was?.Amount ?? 0)) * (now.MoreIs == 0 ? 1 : now.MoreIs) > 0));

    void Actor(Stats s, string who, Func<string, string> name)
    {
        var say = _content.Words;
        Number($"{who}/health", name(say.Say("number.health")), s.MaxHp, 1, s, true, who == "troop" ? new[] { "hp", "bodies" } : new[] { "hp" });
        Number($"{who}/armour", name(say.Say("number.armour")), s.Armour, 1, s, true, "armour");
        Number($"{who}/move", name(say.Say("number.move")), s.Move, 1, s, true, "move");
        Number($"{who}/speed", name(say.Say("number.speed")), s.Speed, 1, s, true, "speed");
    }

    /// <summary>What they have to spend and what a night gives back of it, as far as anything has changed it. What nobody can run low of is
    /// nothing to look at yet.</summary>
    void Pools(Stats s, string who, Func<string, string> name)
    {
        foreach (var p in _content.Pools.All)
            foreach (var (channel, amount) in new[] { (PoolEntry.MostChannel, s.Most(p)), (PoolEntry.BackChannel, s.Back(p)) })
                if (Explain(s, p.Tag, new[] { channel }) is { Count: > 0 } from && (channel != PoolEntry.MostChannel || p.Is is null))
                    _lines.Add(new($"{who}/{channel}/{p.Id}", name($"{p.Name} {_content.Words.Channel(channel)}"), Plain(amount), amount, 1, p.Statuses.Any(), from, s == Troop ? _troop.Species : null));
    }

    /// <summary>The channels other systems bring and want listed, as far as anything has changed them.</summary>
    void Listed(Stats s, string who, Func<string, string> name)
    {
        foreach (var c in _content.Vocabulary.Channels.Where(c => c.Listed && s.Actor.Number(c.Id) != c.Base))
            if (_content.Words.Channel(c.Id) is var word) Number($"{who}/{c.Id}", name(char.ToUpperInvariant(word[0]) + word[1..]), (decimal)s.Actor.Number(c.Id), 1, s, true, c.Id);
    }

    void Skills(Stats s, string who, Func<string, string> name)
    {
        var say = _content.Words;
        // A stack strikes as one: its number is the whole stack's, as in the fight.
        var together = s.StartBodies == 1 ? null : new GiftView(_troop.Species, _troop.Name, say.Say("number.headcount", s.StartBodies), "more", Array.Empty<string>(), Array.Empty<NeedView>());
        foreach (var id in s.Actor.Actions)
        {
            var a = s.Ability(id);
            void Of(string what, decimal amount, int moreIs, bool shown, params string[] channels)
            {
                if (amount != 0) _lines.Add(new($"{who}/{id}/{what}", name(say.Say("number." + what, a.Skill.Name)), Plain(amount), amount, moreIs, shown, Explain(s, a.Tags, channels), who == "troop" ? _troop.Species : id));
            }
            if (a.Damage > 0) _lines.Add(new($"{who}/{id}/damage", name(say.Say("number.damage", a.Skill.Name)), Plain(a.Damage * s.StartBodies), a.Damage * s.StartBodies, 1, true,
                Explain(s, a.Tags, new[] { "power", "damage", "brawn", "bodies" }.Take(together is null ? 3 : 4)), who == "troop" ? _troop.Species : id, together));
            Of("range", a.Range, 1, false, "range");
            Of("radius", a.Tags.Has("Area") ? a.Radius : 0, 1, false, "radius");
            Of("push", a.Pull > 0 ? 0 : a.Push, 1, false, "push");
            Of("chains", a.Chains, 1, false, "chains");
            Of("cooldown", a.Cooldown, -1, false, "cooldown");
            Of("ward", a.Skill.Ward * s.MaxHp * s.Heart / 100, 1, false, "hp");
            Of("heal", a.Skill.Heal * s.MaxHp * s.Heart / 100, 1, false, "hp");
            if (a.Push > 0 && a.Pull == 0) Of("impact", a.ImpactStep * s.StartBodies, 1, false, "power", "damage");
            if (a.Skill.Status is { } own && !_content.Statuses[own].Absorbs || _content.Elements.All.Any(e => e.Status is not null && a.Tags.Has(e.Id)))
                Of("status", a.StatusFactor * 100, 1, false, "status");
            if (a.Damage > 0) _lines.Add(new($"{who}/{id}/tags", name(say.Say("number.tags", a.Skill.Name)), string.Join(" ", a.Tags.Tags.Where(t => t is not ("Main" or "Quick" or "Strike"))), null, 0, false,
                Explain(s, a.Tags, _content.Vocabulary.Tags.Select(t => Words.GainsPrefix + t).ToArray()), who == "troop" ? _troop.Species : id));
        }
    }

    /// <summary>Skills that open, tags and triggers: things without a number that a choice can still change.</summary>
    void Rules(Stats s)
    {
        foreach (var rule in s.Actor.Applied.Where(c => c.Gives is Gift.Trigger or Gift.Tag && c.Source != _hero.Species).GroupBy(c => (c.Source, Needs: c.Needs.ToString())))
        {
            // Two pieces with the same affix do it twice.
            var times = rule.GroupBy(c => c.Gives).Max(g => g.Count());
            var text = _content.TextOf(rule.Key.Source);
            _lines.Add(new($"rule/{rule.Key.Source}/{rule.Key.Needs}", _content.NameOf(rule.Key.Source), times == 1 ? text : _content.Words.Say("change.times", text, times), times, 0, false, rule.ToArray()));
        }
        foreach (var skill in _content.SkillsOf(_hero))
        {
            var open = s.Actor.Actions.Contains(skill);
            _lines.Add(new("skill/" + skill, _content.Skills[skill].Name, _content.Words.Say(open ? "change.open" : "change.locked"), open ? 1 : 0, 1, false, Array.Empty<Contribution>(), skill));
        }
        // Of a listed channel, what no number above can show.
        var listed = _content.Vocabulary.Channels.Where(c => c.Listed).SelectMany(c => (s.Actor.Number(c.Id) == c.Base ? new[] { c.Id } : Array.Empty<string>()).Concat(Troop.Actor.Number(c.Id) == c.Base ? new[] { Words.TroopPrefix + c.Id } : Array.Empty<string>()));
        foreach (var channel in new[] { "pushed", "spill", "march", "taken", "stacks", "cost" }.Concat(listed))
            foreach (var c in s.Actor.Applied.Where(c => c.Gives is Gift.Number n && n.Channel == channel && c.Source != _hero.Species))
                _lines.Add(new($"gift/{channel}/{c.Source}", _content.NameOf(c.Source), GiftText.Of(_content, c).Text, null, 0, false, new[] { c }));
    }

    void Number(string id, string name, decimal amount, int moreIs, Stats s, bool shown, params string[] channels) =>
        _lines.Add(new(id, name, Plain(amount), amount, moreIs, shown, Explain(s, TagSet.Any, channels), s == Troop ? _troop.Species : null));

    static decimal Pincer(Stats s) => s.Strike is { } id ? s.Ability(id).Pincer : 0;

    static IReadOnlyList<Contribution> Explain(Stats s, TagSet tags, IEnumerable<string> channels) => channels.SelectMany(c => s.Actor.Explain(c, tags)).ToArray();

    static string Plain(decimal v) => Math.Round(v, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture);
}
