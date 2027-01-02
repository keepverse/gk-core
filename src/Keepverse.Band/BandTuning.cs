using Keepverse.Actor;
using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>How full a back is, and what that does to whoever bears it.</summary>
/// <param name="UpTo">Percent of load or slots, whichever is fuller.</param>
public sealed record BurdenLevel(string Id, string Name, string Text, int UpTo, IReadOnlyList<Contribution> Gifts) : Entry(Id, Name, Text);

/// <summary>A piece of spare gear, as something to carry.</summary>
public sealed record SpareTuning(int Weight, int PerSlot, TagSet Tags);

/// <param name="Fills">Percent of each back of an enemy.</param>
/// <param name="TwoKinds">Percent of contracts that carry two goods and not one.</param>
/// <param name="WorthPerPoint">All that a contract's people carry is worth at most so much for each point they cost, whatever would fit.</param>
/// <param name="Goods">What enemies carry, and how often one is drawn against the others.</param>
public sealed record FoesTuning((int Least, int Most) Fills, int TwoKinds, int WorthPerPoint, Pack Goods);

/// <param name="Every">It comes after so many fights.</param>
/// <param name="Kinds">So many goods it craves, and as many it has enough of.</param>
/// <param name="Craved">Percent of its worth for a craved good; <paramref name="Enough"/> for one it has enough of.</param>
/// <param name="Step">Units of one good it takes before the next is worth less.</param>
/// <param name="Tires">Percent of the step before.</param>
/// <param name="Least">And never less than this percent of the first.</param>
/// <param name="Asks">Percent of its worth for anything on the cart.</param>
/// <param name="Takes">Percent of its worth they give for a piece of spare gear: goods are what they came for.</param>
/// <param name="TakesMade">The same for a piece that was made of parts, and never more than they would give for the parts.</param>
/// <param name="BelowTier">Nobody of this tier or above comes along with a peddler.</param>
public sealed record PeddlerTuning(int Every, int Kinds, int Craved, int Enough, (int Least, int Most) Step, int Tires, int Least, int Asks, int Takes, int TakesMade, int Gear, int Peoples, int BelowTier, (int Least, int Most) Bodies, IReadOnlyList<string> Names);

/// <summary>What the pack says about carrying and bartering, in band.json.</summary>
/// <param name="GearWorth">Of a piece of level 1; <paramref name="GearPerLevel"/> percent more for each level above.</param>
/// <param name="BodyWorth">Of somebody who has learned nothing yet, for one point of a species' cost.</param>
public sealed record BandTuning(Book<BurdenLevel> Levels, IReadOnlyDictionary<GearSlot, SpareTuning> Spare, IReadOnlyDictionary<Rarity, int> GearWorth, int GearPerLevel, int BodyWorth, FoesTuning Foes, PeddlerTuning Peddler)
{
    public BurdenLevel At(int share) => Levels.All.First(l => share <= l.UpTo);

    internal static BandTuning Read(Node n, RpgContent c)
    {
        var levels = new Book<BurdenLevel>("band.json", n.Children("levels").Select(l => ReadLevel(l, c)).ToArray());
        if (levels.All.Count == 0 || levels.All[^1].UpTo != 100 || levels.All.Zip(levels.All.Skip(1)).Any(x => x.First.UpTo >= x.Second.UpTo)) throw n.Wrong("levels: each must reach further than the one before, and the last to 100");
        var spare = n.Child("spareGear");
        var slots = Enum.GetValues<GearSlot>().ToDictionary(s => s, s => End(spare.Child(s.ToString().ToLowerInvariant()), x => new SpareTuning(Least(x, "weight"), Least(x, "perSlot"), GiftSpec.Scope(x, "tags", c.Vocabulary))));
        var worth = spare.Child("worth");
        var gear = Enum.GetValues<Rarity>().ToDictionary(r => r, r => Least(worth, r.ToString().ToLowerInvariant()));
        var perLevel = worth.Int("perLevel");
        worth.End();
        spare.End();
        var t = new BandTuning(levels, slots, gear, perLevel, Least(n, "bodyWorth"), End(n.Child("foes"), f => ReadFoes(f, c, levels.All[0])), End(n.Child("peddler"), p => new PeddlerTuning(
            Least(p, "every"), p.Int("kinds"), p.Int("craved"), p.Int("enough"), Pair(p, "step"), p.Int("tires"), p.Int("least"), p.Int("asks"), Least(p, "takes"), Least(p, "takesMade"), p.Int("gear"), p.Int("peoples"), p.Int("belowTier"), Pair(p, "bodies"), p.Texts("names"))));
        // What only the land gives. Nobody has it on a back who has not been there.
        var found = n.Texts("found");
        foreach (var id in found) if (c.Goods.Find(id) is null || t.Foes.Goods.ContainsKey(id)) throw n.Wrong($"found: '{id}' is no good, or somebody carries it");
        n.End();
        if (t.Peddler.Names.Count < 2) throw n.Wrong("peddler: at least two names, for each one is somebody else");
        if (c.Goods.All.FirstOrDefault(g => g.From is null && !t.Foes.Goods.ContainsKey(g.Id) && !found.Contains(g.Id)) is { } lost)
            throw new ContentException($"goods.json, {lost.Id}: it has no source: nobody in band.json carries it, it is not found on the land, and it comes from no species");
        return t;
    }

    static BurdenLevel ReadLevel(Node n, RpgContent c)
    {
        var id = n.Text("id");
        var gifts = n.Children("gifts").Select((g, i) => (Node: g, Gift: GiftSpec.Read(g, $"{id}/{i}", c.Tuning).From(id, c.Tuning))).ToArray();
        foreach (var (node, gift) in gifts)
        {
            if (gift.Gives is not (Gift.Number or Gift.Tag)) throw node.Wrong("a level of burden gives numbers and tags only");
            // Or heavy would make weak, and weak heavy, without end.
            if (gift.Gives is Gift.Number { Channel: var channel } && new[] { BandPart.Load, BandPart.Slots, BandPart.Heft, BandPart.Fits }.Contains(channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal) ? channel[Words.TroopPrefix.Length..] : channel))
                throw node.Wrong($"a level of burden cannot change '{channel}', for it comes from it");
        }
        var level = new BurdenLevel(id, n.Text("name"), n.Text("text"), n.Int("upTo"), gifts.Select(g => g.Gift).ToArray()) { Only = n.Text("only") };
        n.End();
        return level;
    }

    static FoesTuning ReadFoes(Node n, RpgContent c, BurdenLevel first)
    {
        var goods = Packs.Of(n.Map("goods", (x, k) => Least(x, k)));
        foreach (var id in goods.Keys)
        {
            if (c.Goods.Find(id) is not { } good) throw n.Wrong($"goods: '{id}' is not in goods.json");
            if (good.From is { } from) throw n.Wrong($"goods: '{id}' is a part of '{from}', so nobody else can carry it");
        }
        var fills = Pair(n, "fills");
        return fills.Most > first.UpTo ? throw n.Wrong($"fills: an enemy is never more than {first.Name}, so at most {first.UpTo}") : new(fills, n.Int("twoKinds"), Least(n, "worthPerPoint"), goods);
    }

    static int Least(Node n, string field) => n.Int(field) is var v and >= 1 ? v : throw n.Wrong($"field '{field}' must be at least 1");

    static (int Least, int Most) Pair(Node n, string field) => n.Numbers(field) is { Count: 2 } v && v[0] >= 0 && v[0] <= v[1] ? ((int)v[0], (int)v[1]) : throw n.Wrong($"field '{field}' must be [least, most]");

    static T End<T>(Node n, Func<Node, T> read)
    {
        var value = read(n);
        n.End();
        return value;
    }
}
