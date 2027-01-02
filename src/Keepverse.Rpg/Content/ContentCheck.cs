using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Every id one record uses to name another must exist.</summary>
internal static class ContentCheck
{
    public static void Links(RpgContent c)
    {
        foreach (var (where, gift) in c.AllGifts())
        {
            if (gift.Teaches is { } skill) Need(c.Skills, skill, where);
            if (gift.From(where, c.Tuning).Gives is Gift.Number n) Reaches(c, where, n.Channel, n.For);
            if (gift.Rule is not { } rule) continue;
            foreach (var (kind, id) in rule.Names)
                switch (kind)
                {
                    case EffectKind.Status: Need(c.Statuses, id, where); break;
                    case EffectKind.Ground: Need(c.Grounds, id, where); break;
                    case EffectKind.Skill: Need(c.Skills, id, where); break;
                    default: throw new ContentException($"{where}: nobody knows records of the kind '{kind}'");
                }
        }
        foreach (var a in c.Attributes.All)
            foreach (var p in a.PerPoint) Reaches(c, $"attributes.json, {a.Id}", p.Channel, p.For);
        foreach (var s in c.Skills.All)
        {
            Maybe(c.Statuses, s.Status, $"skills.json, {s.Id}");
            Maybe(c.Grounds, s.Makes, $"skills.json, {s.Id}");
            Maybe(c.Skills, s.Marks, $"skills.json, {s.Id}");
        }
        foreach (var x in c.Species.All)
        {
            foreach (var s in x.Skills) Need(c.Skills, s, $"species.json, {x.Id}");
            foreach (var t in x.Traits) Need(c.Traits, t, $"species.json, {x.Id}");
            if (x.Elements.Count > 2 || x.Elements.Distinct().Count() < x.Elements.Count || !x.Elements.All(c.IsElement)) throw new ContentException($"species.json, {x.Id}: a body is made of two different elements at most");
        }
        foreach (var e in c.Elements.All)
        {
            var where = $"elements.json, {e.Id}";
            foreach (var root in e.Parts.Keys.Concat(e.Strong)) if (!c.IsElement(root) || c.Elements[root].Parts.Count > 0) throw new ContentException($"{where}: '{root}' is not a root");
            if (e.Parts.Values.Any(p => p <= 0)) throw new ContentException($"{where}: a part is more than nothing");
            if (e.Parts.Count > 0 && e.Strong.Count > 0) throw new ContentException($"{where}: what a mixed element is strong against comes from its roots");
            Maybe(c.Statuses, e.Status, where);
            Maybe(c.Grounds, e.Conducts, where);
            foreach (var (from, to) in e.Changes) { Need(c.Grounds, from, where); Need(c.Grounds, to, where); }
        }
        foreach (var g in c.Grounds.All)
        {
            var where = $"grounds.json, {g.Id}";
            Maybe(c.Statuses, g.Grants, where);
            Maybe(c.Statuses, g.Clears, where);
            Maybe(c.Grounds, g.SpreadsTo, where);
        }
        foreach (var f in c.Fabled.All) Need(c.Bases, f.Base, $"fabled.json, {f.Id}");
        foreach (var n in c.Nodes.All)
            foreach (var l in n.Links.Where(l => l != NodeEntry.Centre)) Need(c.Nodes, l, $"tree.json, {n.Id}");
        foreach (var t in c.Twists.All) Maybe(c.Grounds, t.Ring?.Ground, $"twists.json, {t.Id}");
        foreach (var o in c.Openings.All) Maybe(c.Grounds, o.Cover, $"openings.json, {o.Id}");
        if (!c.Openings.All.Any(o => o.From <= 1)) throw new ContentException("openings.json: no record is open to the first contract");
        foreach (var p in c.Presets.All)
        {
            Need(c.Species, p.Species, $"presets.json, {p.Id}");
            Need(c.Bases, p.Weapon, $"presets.json, {p.Id}");
            if (!c.Tuning.StartStacks.Contains(p.Stack)) throw new ContentException($"presets.json, {p.Id}: nobody starts with '{p.Stack}'");
        }
        foreach (var s in c.Species.All.Where(s => s.Wild is not null))
            foreach (var g in s.Wild!.Grounds.Append(s.Wild.SleepsIn).Append(s.Wild.DrinksAt)) Need(c.Grounds, g, $"species.json, {s.Id}");
        foreach (var g in c.Goods.All)
        {
            Maybe(c.Species, g.From, $"goods.json, {g.Id}");
            foreach (var s in g.Off.Keys) Need(c.Species, s, $"goods.json, {g.Id}");
            if (g.Holds is { } inside && c.Goods.Find(inside) is not { Waters: > 0 }) throw new ContentException($"goods.json, {g.Id}: '{inside}' is nothing that is filled where there is water");
            if (g.Keeps > 0 && g.Feeds == 0) throw new ContentException($"goods.json, {g.Id}: only what somebody eats goes bad");
            foreach (var way in g.Asks.Concat(g.Spoils))
                if (!c.Vocabulary.Tags.Contains(way) && !c.Statuses.Has(way)) throw new ContentException($"goods.json, {g.Id}: '{way}' is neither a tag nor a status");
        }
        foreach (var r in c.Recipes.All)
        {
            Need(c.Bases, r.Makes, $"recipes.json, {r.Id}");
            if (!c.Bases[r.Makes].Made) throw new ContentException($"recipes.json, {r.Id}: '{r.Makes}' is found, not made");
            foreach (var g in r.Needs.Keys) Need(c.Goods, g, $"recipes.json, {r.Id}");
            Maybe(c.Recipes, r.After, $"recipes.json, {r.Id}");
            if (r.After is { } first && c.Bases[c.Recipes[first].Makes].Slot != c.Bases[r.Makes].Slot) throw new ContentException($"recipes.json, {r.Id}: it is worn in another place than what it is made of");
            for (var (from, steps) = (r, 0); from.After is { } before; from = c.Recipes[before])
                if (++steps > c.Recipes.All.Count) throw new ContentException($"recipes.json, {r.Id}: it comes after itself");
        }
        foreach (var n in c.Nodes.All)
            foreach (var g in n.Asks.Keys) Need(c.Goods, g, $"tree.json, {n.Id}");
        foreach (var s in c.Tuning.Learn) Need(c.Skills, s, "tuning.json, learn");
        Need(c.Bases, c.Tuning.StartArmour, "tuning.json, start");
        foreach (var s in c.Tuning.StartStacks) Need(c.Species, s, "tuning.json, start");
        Need(c.Statuses, c.Tuning.ImpactStatus, "tuning.json, push");
        Need(c.Statuses, c.Tuning.Control.Leaderless, "tuning.json, control");
        Need(c.Statuses, c.Tuning.Piles.Status, "tuning.json, piles");
        Need(c.Grounds, c.Tuning.Board.Stone, "tuning.json, board");
        foreach (var g in c.Tuning.Board.Grounds) Need(c.Grounds, g, "tuning.json, board");
    }

    /// <summary>A gift to a pool that is for none there is would silently do nothing.</summary>
    static void Reaches(RpgContent c, string where, string channel, TagSet scope)
    {
        var bare = channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal) ? channel[Words.TroopPrefix.Length..] : channel;
        if (bare is PoolEntry.MostChannel or PoolEntry.BackChannel or PoolEntry.InFightChannel && !c.Pools.All.Any(p => scope.Covers(p.Tag) && (bare != PoolEntry.MostChannel || p.Is is null)))
            throw new ContentException($"{where}: '{channel}' for {scope} reaches no pool");
    }

    static void Costs(RpgContent c)
    {
        foreach (var s in c.Skills.All)
            foreach (var pool in s.Costs.Keys) Need(c.Pools, pool, $"skills.json, {s.Id}");
        if (c.Tuning.Affliction is { } bears) Need(c.Pools, bears.Pool, "tuning.json, affliction");
        foreach (var s in c.Statuses.All.Where(s => s.Stance is not null)) Need(c.Pools, s.Stance!.Pool, $"statuses.json, {s.Id}");
    }

    /// <summary>To have little of something may make weak, and never keep itself from ending, by whatever way round. It is asked last, for
    /// a system that gives a pool back says by what.</summary>
    public static void Pools(RpgContent c)
    {
        Costs(c);
        foreach (var (part, pool) in c.Parts.SelectMany(p => p.Tends.Keys.Select(k => (p, k)))) Need(c.Pools, pool, part.Id);
        bool Decides(PoolEntry p, string channel, TagSet scope) => channel is PoolEntry.BackChannel or PoolEntry.InFightChannel ? scope.Covers(p.Tag) : c.Parts.Any(x => x.Tends.GetValueOrDefault(p.Id)?.Contains(channel) == true);
        var slows = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var p in c.Pools.All)
        {
            slows[p.Id] = new(StringComparer.Ordinal);
            foreach (var id in p.Statuses)
            {
                var where = $"pools.json, {p.Id}";
                Need(c.Statuses, id, where);
                if (c.Statuses[id] is not { EndsAt.Count: 0, Rounds: 0, StartTick: 0, HexTick: 0, HitMore: 0, FreezeAt: 0, Absorbs: false, UntilTurn: false, Redirects: false }) throw new ContentException($"{where}: '{id}' goes when there is enough again, so it has gifts and nothing else");
                foreach (var gift in c.Statuses[id].Gifts.Select(g => g.From(id, c.Tuning).Gives))
                {
                    if (gift is not (Gift.Number or Gift.Tag)) throw new ContentException($"{where}: '{id}' gives numbers and tags only");
                    if (gift is not Gift.Number { Channel: var channel, For: var scope }) continue;
                    if (channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal)) channel = channel[Words.TroopPrefix.Length..];
                    if (c.Attributes.Has(channel)) throw new ContentException($"{where}: '{id}' cannot change '{channel}', for an attribute may feed what comes back");
                    if (channel == PoolEntry.MostChannel) throw new ContentException($"{where}: '{id}' cannot change '{channel}', for how little is left is measured by it");
                    slows[p.Id].UnionWith(c.Pools.All.Where(o => Decides(o, channel, scope)).Select(o => o.Id));
                }
            }
        }
        foreach (var p in c.Pools.All)
        {
            var reached = new HashSet<string>(slows[p.Id], StringComparer.Ordinal);
            while (reached.SelectMany(id => slows[id]).Except(reached).ToArray() is { Length: > 0 } more) reached.UnionWith(more);
            if (reached.Contains(p.Id)) throw new ContentException($"pools.json, {p.Id}: to have little of it changes what comes back of it, so it might never end");
        }
    }

    static void Need<T>(Book<T> book, string id, string where) where T : Entry
    {
        if (!book.Has(id)) throw new ContentException($"{where}: '{id}' is not in {book.Kind}");
    }

    static void Maybe<T>(Book<T> book, string? id, string where) where T : Entry
    {
        if (id is not null) Need(book, id, where);
    }
}
