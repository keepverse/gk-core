namespace Keepverse.Rpg;

/// <summary>Makes items. The seed chooses which affixes, never how strong they are.</summary>
internal static class DropMaker
{
    /// <summary>What a won contract puts on the table: the promised item and one for each other slot.</summary>
    public static IReadOnlyList<Item> Draw(RpgContent c, RunState run, Offer offer, bool heroFell)
    {
        var t = c.Tuning.Contract;
        var draw = run.Draw("drop", offer.Id);
        var table = new List<Item> { offer.Promised };
        // The win that always offers a fabled item; the promise may already be it.
        var owed = run.Won + 1 == t.FabledWin && offer.Promised.Fabled is null;
        foreach (var slot in Enum.GetValues<GearSlot>().Where(s => s != c.Bases[offer.Promised.Base].Slot))
        {
            var item = Make(c, run, slot, offer.Fight.Level, owed ? Rarity.Fabled : Rarity.Plain, $"i{run.Contract}-{slot.ToString().ToLowerInvariant()}", draw, table.Select(i => i.Fabled ?? ""));
            owed &= item.Fabled is null;
            table.Add(item);
        }
        return table.Take(heroFell ? t.DropsHeroFell : t.Drops).ToArray();
    }

    /// <param name="fits">Which bases, affixes and fabled rules may be used; all of them without it.</param>
    public static Item Make(RpgContent c, RunState run, GearSlot slot, int level, Rarity least, string id, RandomStream draw, IEnumerable<string> alsoOwned, Func<Entry, bool>? fits = null)
    {
        var t = c.Tuning.Drop;
        var rarity = draw.Chance(t.Fabled + t.FabledPerLevel * level) ? Rarity.Fabled : draw.Chance(t.Wrought + t.WroughtPerLevel * level) ? Rarity.Wrought : Rarity.Plain;
        if (rarity < least) rarity = least;

        var owned = run.Worn.Concat(run.Bag).Select(i => i.Fabled).Concat(alsoOwned).ToHashSet();
        var bases = c.Bases.All.Where(b => b.Slot == slot && !b.Made && fits?.Invoke(b) != false).ToArray();
        var fabled = c.Fabled.All.Where(f => fits?.Invoke(f) != false && bases.Any(b => b.Id == f.Base) && !owned.Contains(f.Id)).ToArray();
        if (rarity == Rarity.Fabled && fabled.Length == 0) rarity = Rarity.Wrought;
        var named = rarity == Rarity.Fabled ? draw.Pick(fabled) : null;

        var held = run.Worn.FirstOrDefault(i => c.Bases[i.Base].Slot == slot)?.Base;
        var chosen = named?.Base ?? (slot == GearSlot.Weapon && held is not null && bases.Any(b => b.Id == held) && draw.Chance(t.SameWeapon) ? held : draw.Pick(bases).Id);
        var affixes = draw.Pick(c.Affixes.All.Where(a => a.Slots.Contains(slot) && fits?.Invoke(a) != false).ToArray(), t.Affixes[rarity]);
        return new Item(id, chosen, rarity, level, affixes.Select(a => a.Id).ToArray(), named?.Id);
    }
}
