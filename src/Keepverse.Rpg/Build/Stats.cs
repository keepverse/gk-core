using System.Collections.Concurrent;
using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>A skill as one actor uses it, with everything that actor carries already counted in.</summary>
/// <param name="Damage">One body's hit, before armour and the situation.</param>
/// <param name="ImpactStep">The same for each unspent step of a push.</param>
/// <param name="StatusFactor">Multiplies the strength of every status it applies.</param>
public sealed record Ability(SkillEntry Skill, TagSet Tags, int Range, int Radius, int Push, int Pull, int Chains, int Cooldown,
    decimal Damage, decimal ImpactStep, TagSet ImpactTags, decimal StatusFactor, decimal Pincer)
{
    public string Id => Skill.Id;
    public Slot Slot => Skill.Slot;
    public bool Ranged { get; } = Tags.Has("Ranged");
    /// <summary>What one body gives for it, or gets when it is less than nothing.</summary>
    public IReadOnlyList<(PoolEntry Pool, int Amount)> Costs { get; init; } = Array.Empty<(PoolEntry, int)>();
}

/// <summary>A trigger in force, with the record that gave it.</summary>
public sealed record Ready(TriggerRule Rule, decimal Amount, TagSet For, string Source);

/// <summary>A resolved actor in the words of this game. It adds no gift; it only reads, rounds and remembers.</summary>
public sealed class Stats
{
    readonly RpgContent _content;
    readonly ConcurrentDictionary<string, Ability> _abilities = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<(string Channel, TagSet Tags), decimal> _scoped = new();
    readonly ConcurrentDictionary<string, int> _costs = new(StringComparer.Ordinal);
    readonly ConcurrentDictionary<string, decimal> _shares = new(StringComparer.Ordinal);

    internal Stats(RpgContent content, ResolvedActor actor)
    {
        (_content, Actor) = (content, actor);
        BodyHp = Whole("hp");
        StartBodies = Whole("bodies");
        Power = Exact("power");
        Armour = Exact("armour");
        Move = Whole("move");
        Speed = Whole("speed");
        Pace = Exact("speed");
        Mains = Whole("mains");
        (Crowd, Sweep) = (Whole("crowd"), Whole("sweep"));
        Strike = actor.Actions.FirstOrDefault(a => content.Skills[a].Tags.Contains("Strike"));
        Shelter = Exact("shelter");
        Shared = Exact("shared");
        Control = Math.Clamp(Exact("control"), content.Tuning.Control.Least, Whole100);
        _triggers = actor.Applied.Where(c => c.Gives is Gift.Trigger)
            .Select(c => (Gift: (Gift.Trigger)c.Gives, c.Source))
            .Select(c => new Ready(content.Rules[c.Gift.Argument], (decimal)c.Gift.Amount, c.Gift.For, c.Source))
            .ToLookup(r => r.Rule.When);
    }

    readonly ILookup<string, Ready> _triggers;

    public ResolvedActor Actor { get; }

    public IEnumerable<Ready> Triggers(string when) => _triggers[when];
    public int BodyHp { get; }
    public int StartBodies { get; }

    /// <summary>How many bodies can get at each of its own. A host cannot all strike one man.</summary>
    public int Crowd { get; }

    /// <summary>How many bodies of a stack one of its own strikes at once: fire and tail do not ask for one man.</summary>
    public int Sweep { get; }

    public int MaxHp => BodyHp * StartBodies;
    public decimal Power { get; }
    public decimal Armour { get; }
    public int Move { get; }
    public int Speed { get; }
    /// <summary>The same, not rounded: how fast the clock of a battle runs for it.</summary>
    internal decimal Pace { get; }
    public int Mains { get; }

    /// <summary>The skill it hits with when something gives it a free blow.</summary>
    public string? Strike { get; }
    public decimal Shelter { get; }
    public decimal Shared { get; }

    const int Whole100 = 100;

    /// <summary>How much of the player's will it carries out, in percent.</summary>
    public decimal Control { get; }

    /// <summary>What is left of whatever it does: a stack that is not led strikes, burns and heals by half its heart.</summary>
    public decimal Heart => Control / Whole100;

    /// <summary>How much of a turn of its own each turn brings nearer.</summary>
    public decimal Slack => Whole100 - Control;

    public bool Is(string tag) => Actor.Tags.Has(tag);

    public Ability Ability(string id)
    {
        if (_abilities.TryGetValue(id, out var known)) return known;
        var s = _content.Skills[id];
        var tags = TagsOf(s);
        var impact = TagSet.From(tags.Tags.Append("Impact"));
        var t = _content.Tuning;
        var least = s.Slot == Slot.Main ? t.MainCooldown : t.QuickCooldown;
        return _abilities[id] = new Ability(s, tags, Whole("range", tags, s.Range), Whole("radius", tags, s.Radius), Whole("push", tags, s.Push), s.Pull, Whole("chains", tags, s.Chains),
            Math.Max(least, Whole("cooldown", tags, s.Cooldown)), s.Coef == 0 ? 0 : Heart * Exact("damage", tags, Power * s.Coef + MaxHp * Exact("brawn", tags) / 100),
            Heart * Exact("damage", impact, Power * t.ImpactCoef), impact, Heart * Exact("status", tags, 1),
            tags.Has("Melee") || (tags.Has("Ranged") && Is("Crossfire")) ? Exact("pincer", tags) : 0)
        {
            Costs = s.Costs.Select(c => (Pool: _content.Pools[c.Key], c.Value)).Select(c => (c.Pool, c.Value <= 0 ? c.Value
                : Math.Max(1, Rounding.HalfUp(c.Value * 100m / Math.Max(1, 100 + Exact("thrift", TagSet.From(tags.Tags.Concat(c.Pool.Tag.Tags)))))))).ToArray(),
        };
    }

    readonly ConcurrentDictionary<TagSet, IReadOnlyList<BlowPart>> _parts = new();

    /// <summary>What its blows with these tags are made of, after all that turns one element into another.</summary>
    public IReadOnlyList<BlowPart> PartsOf(TagSet tags) => _parts.GetOrAdd(tags, t =>
    {
        var into = Actor.Applied.Select(c => c.Gives).OfType<Gift.Number>().Where(n => n.Channel.StartsWith(Words.ConvertsPrefix, StringComparison.Ordinal)).Select(n => n.Channel[Words.ConvertsPrefix.Length..]).Distinct().ToArray();
        var was = _content.PartsOf(t);
        if (into.Length == 0) return was;
        return was.SelectMany(p =>
        {
            if (p.Root is null) return new[] { p };
            var turns = into.Where(e => !p.Tags.Has(e)).Select(e => (To: e, Part: Math.Max(0, Exact(Words.ConvertsPrefix + e, p.Tags)) / Whole100)).Where(x => x.Part > 0).ToArray();
            // No more of it can turn than there is.
            var all = Math.Max(1, turns.Sum(x => x.Part));
            var steel = p.Tags.Tags.Where(x => !_content.IsElement(x)).ToArray();
            return turns.SelectMany(x => _content.PartsOf(TagSet.From(steel.Append(x.To))).Select(n => n with { Weight = n.Weight * p.Weight * x.Part / all })).Append(p with { Weight = p.Weight * (1 - turns.Sum(x => x.Part) / all) }).Where(x => x.Weight > 0);
        }).ToArray();
    });

    /// <summary>A number of this actor for something with these tags.</summary>
    public decimal Share(string channel, TagSet tags) => _scoped.GetOrAdd((channel, tags), x => Exact(x.Channel, x.Tags));

    public int MostStacks(StatusEntry status) => Whole("stacks", status.Tag, status.Max);

    /// <summary>Remembered, because a path asks it of every hex.</summary>
    public int CostOf(GroundEntry ground) => _costs.GetOrAdd(ground.Id, _ => Whole("cost", ground.Tag, ground.Cost));

    /// <summary>A number of one of its bodies that is counted whole.</summary>
    public int Amount(string channel) => Whole(channel);

    /// <summary>How much of a pool one of its bodies can have, what a night gives back of it, and what a round's time does in a fight.</summary>
    public int Most(PoolEntry pool) => pool.Is is { } there ? Whole(there) : Whole(PoolEntry.MostChannel, pool.Tag, pool.Most);
    public int Back(PoolEntry pool) => Whole(PoolEntry.BackChannel, pool.Tag, pool.Back);
    public int InFight(PoolEntry pool) => Whole(PoolEntry.InFightChannel, pool.Tag, pool.InFight);

    public decimal Share(string channel) => _shares.GetOrAdd(channel, c => Exact(c));

    /// <summary>The skill's own tags, its slot, and every tag a gift adds to skills like it.</summary>
    TagSet TagsOf(SkillEntry s)
    {
        var tags = TagSet.From(s.Tags.Append(s.Slot.ToString()));
        while (true)
        {
            var wider = TagSet.From(tags.Tags
                .Concat(_content.Vocabulary.Tags.Where(t => !tags.Has(t) && Actor.Number(Words.GainsPrefix + t, tags) > 0))
                .Concat(tags.Tags.Any(_content.IsElement) ? new[] { Words.Element } : Array.Empty<string>()));
            if (wider.Equals(tags)) return tags;
            tags = wider;
        }
    }

    // The platform folds in double; fifteen digits as decimal drop its noise before anything is rounded.
    decimal Exact(string channel) => (decimal)Actor.Number(channel);
    decimal Exact(string channel, TagSet tags) => (decimal)Actor.Number(channel, tags);
    decimal Exact(string channel, TagSet tags, decimal start) => (decimal)Actor.Number(channel, tags, (double)start);
    int Whole(string channel) => Rounding.HalfUp(Exact(channel));
    int Whole(string channel, TagSet tags, int start) => Rounding.HalfUp(Exact(channel, tags, start));
}

public static class Rounding
{
    public static int HalfUp(decimal value) => (int)Math.Floor(value + 0.5m);
}
