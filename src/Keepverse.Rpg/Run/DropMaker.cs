namespace Keepverse.Rpg;

/// <summary>Makes what one hero is offered, on a board or after a win. The seed chooses; but nothing is offered that would
/// give this hero nothing, and a fabled item comes back only when every other has been seen.</summary>
public sealed class DropMaker
{
    /// <summary>How often the seed may choose again before a better kind of item is made.</summary>
    const int Tries = 24;

    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly RunState _run;
    readonly Dictionary<string, Sheet> _with = new(StringComparer.Ordinal);
    readonly List<string> _seen;
    readonly List<FabledEntry> _fresh;

    public DropMaker(RpgRules rules, RunState run)
    {
        (_rules, _content, _run) = (rules, rules.Content, run);
        var owned = run.Hero.Worn.Concat(run.Bag).Select(i => i.Fabled).ToHashSet();
        var could = _content.Fabled.All.Where(f => !owned.Contains(f.Id) && Helps(new Item(f.Id, f.Base, Rarity.Fabled, run.Hero.Level(_content), Array.Empty<string>(), f.Id), owned: false)).ToList();
        _fresh = could.Where(f => !run.Seen.Contains(f.Id)).ToList();
        _seen = _fresh.Count > 0 ? run.Seen.ToList() : new();
        if (_fresh.Count == 0) _fresh = could;
    }

    /// <summary>What this hero has seen once everything made here is shown.</summary>
    public IReadOnlyList<string> Seen => _seen;

    /// <summary>What a won contract puts on the table: the promised item and one for each other slot. What one of the player's dead wore is theirs already.</summary>
    public Spoils Table(Offer offer, bool heroFell)
    {
        var (t, level) = (_content.Tuning.Contract, offer.Fight.Level);
        var draw = _run.Draw("drop", offer.Id);
        var table = offer.Promised.Once is null ? new List<Item> { offer.Promised } : new();
        string Id(GearSlot slot) => $"i{_run.Contract}-{slot.ToString().ToLowerInvariant()}";
        // One win always offers a fabled item; the promise may already be it. It takes its place whatever its slot.
        if (_run.Won + 1 == t.FabledWin && offer.Promised.Fabled is null && _fresh.Count > 0)
        {
            var slot = _content.Bases[draw.Pick(_fresh).Base].Slot;
            table.Add(Make(new[] { slot }, level, Rarity.Fabled, Id, draw));
        }
        foreach (var slot in Enum.GetValues<GearSlot>().Where(s => table.All(i => _content.Bases[i.Base].Slot != s)))
            if (table.Count < t.Drops) table.Add(Make(new[] { slot }, level, Roll(level, draw), Id, draw));
        var shown = heroFell ? t.DropsHeroFell : t.Drops;
        return new Spoils(table.Take(shown).ToArray(), table.Count - Math.Min(shown, table.Count)) { Home = offer.Promised.Once is null ? Array.Empty<Item>() : new[] { offer.Promised } };
    }

    public Rarity Roll(int level, RandomStream draw)
    {
        var t = _content.Tuning.Drop;
        return draw.Chance(t.Fabled + t.FabledPerLevel * level) ? Rarity.Fabled : draw.Chance(t.Wrought + t.WroughtPerLevel * level) ? Rarity.Wrought : Rarity.Plain;
    }

    /// <summary>An item of this rarity, or a wrought one when no fabled one is left to show. Where one slot has nothing to
    /// give this hero, the next is tried, and then a rarer item.</summary>
    /// <param name="most">No item is made rarer than this for want of a useful one.</param>
    /// <param name="fits">Which bases, affixes and fabled rules will do; all of them without it.</param>
    public Item Make(IReadOnlyList<GearSlot> slots, int level, Rarity rarity, Func<GearSlot, string> id, RandomStream draw, Rarity most = Rarity.Wrought, Func<Entry, bool>? fits = null)
    {
        if (rarity == Rarity.Fabled)
        {
            foreach (var slot in slots)
                if (_fresh.Where(f => _content.Bases[f.Base] is var b && b.Slot == slot && fits?.Invoke(b) != false && fits?.Invoke(f) != false).ToArray() is { Length: > 0 } fabled)
                {
                    var named = draw.Pick(fabled);
                    _fresh.Remove(named);
                    _seen.Add(named.Id);
                    return Best(slot, rarity, () => named.Base, named.Id).Item;
                }
            rarity = Rarity.Wrought;
        }
        Item? second = null;
        for (; ; rarity++)
        {
            foreach (var slot in slots)
            {
                var bases = _content.Bases.All.Where(b => b.Slot == slot && !b.Made && fits?.Invoke(b) != false).ToArray();
                if (bases.Length == 0) continue;
                var held = _run.Hero.Worn.Where(i => slot == GearSlot.Weapon && bases.Any(b => b.Id == i.Base)).Select(i => i.Base).FirstOrDefault();
                var (item, good) = Best(slot, rarity, () => held is not null && draw.Chance(_content.Tuning.Drop.SameWeapon) ? held : draw.Pick(bases).Id);
                if (good) return item;
                second ??= item;
            }
            if (rarity >= most || rarity == Rarity.Wrought) return second!;
        }

        (Item Item, bool Good) Best(GearSlot slot, Rarity of, Func<string> kind, string? named = null)
        {
            Item? enough = null, last = null;
            var affix = _content.Affixes.All.Where(a => a.Slots.Contains(slot) && fits?.Invoke(a) != false).ToArray();
            for (var i = 0; i < Tries; i++)
            {
                var affixes = draw.Pick(affix, _content.Tuning.Drop.Affixes[of]);
                last = new Item(id(slot), kind(), of, level, affixes.Select(a => a.Id).ToArray(), named);
                if (Helps(last, owned: true)) return (last, true);
                if (enough is null && Helps(last, owned: false)) enough = last;
            }
            return (enough ?? last!, false);
        }
    }

    /// <summary>It gives this hero or their troops something, compared with what is worn now.</summary>
    /// <param name="owned">And also with everything in the bag for the same slot: a prize is not worth less than what was
    /// taken a moment ago.</param>
    bool Helps(Item item, bool owned)
    {
        var slot = _content.Bases[item.Base].Slot;
        var mine = owned ? _run.Hero.Worn.Concat(_run.Bag).Where(i => _content.Bases[i.Base].Slot == slot).ToArray() : Array.Empty<Item>();
        var after = With(item);
        return Now.Gains(after) && mine.All(i => (_with.TryGetValue(i.Id, out var s) ? s : _with[i.Id] = With(i)).Gains(after));
    }

    Sheet? _now;
    Sheet Now => _now ??= Sheet.Of(_rules, _run);

    Sheet With(Item item) => Sheet.Of(_rules, _run.With(RunState.HeroId, p => p with { Worn = p.WornWith(_content, item) }));
}
