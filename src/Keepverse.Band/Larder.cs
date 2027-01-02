using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>What the band knows of its food and water beyond how many there are: how old what spoils is, and what is left of a unit
/// that was begun.</summary>
/// <param name="Ages">How many of a good have lived through no night, one, two and so on. What lies on the ground ages with the rest.</param>
/// <param name="Open">Hundredths of a ration, by the channel of the need.</param>
/// <param name="Spoilt">What went bad in the last night, or in all those that went by at once.</param>
public sealed record Larder(IReadOnlyDictionary<string, IReadOnlyList<int>> Ages, IReadOnlyDictionary<string, int> Open, Pack Spoilt)
{
    /// <summary>A ration is what one body needs in a day, unless its kind needs more or less.</summary>
    public const int Ration = 100;

    public static readonly Larder Empty = new(new Dictionary<string, IReadOnlyList<int>>(), new Dictionary<string, int>(), Packs.Empty);

    /// <summary>Counts what spoils once more: what came is fresh, and of what is gone the oldest went first.</summary>
    /// <param name="all">On backs and on the ground.</param>
    public Larder Counted(RpgContent c, Func<string, int> all)
    {
        var ages = new SortedDictionary<string, IReadOnlyList<int>>(StringComparer.Ordinal);
        foreach (var g in c.Goods.All.Where(g => g.Keeps > 0 && all(g.Id) > 0))
        {
            var by = (Ages.GetValueOrDefault(g.Id) ?? Array.Empty<int>()).Concat(Enumerable.Repeat(0, g.Keeps)).Take(g.Keeps).ToArray();
            var more = all(g.Id) - by.Sum();
            if (more > 0) by[0] += more;
            for (var age = g.Keeps - 1; more < 0; age--) { var gone = Math.Min(by[age], -more); by[age] -= gone; more += gone; }
            ages[g.Id] = by;
        }
        return ages.Count == Ages.Count && ages.All(x => Ages.TryGetValue(x.Key, out var was) && was.SequenceEqual(x.Value)) ? this : this with { Ages = ages };
    }

    /// <summary>A night is over: what has kept as long as it can is gone.</summary>
    /// <param name="follows">It came right after another.</param>
    public (Larder Larder, Pack Spoilt) Older(bool follows = false)
    {
        var spoilt = Packs.Of(Ages.Select(x => (x.Key, x.Value[^1])));
        return (this with { Ages = new SortedDictionary<string, IReadOnlyList<int>>(Ages.ToDictionary(x => x.Key, x => (IReadOnlyList<int>)x.Value.SkipLast(1).Prepend(0).ToArray()), StringComparer.Ordinal), Spoilt = follows ? Spoilt.Plus(spoilt) : spoilt }, spoilt);
    }

    /// <summary>All there is in the packs for one need, in hundredths of a ration.</summary>
    public long Stock(RpgContent c, Pack have, Want want) => Open.GetValueOrDefault(want.Channel) + have.Sum(g => (long)g.Value * want.Gives(c.Goods[g.Key]) * Ration);

    /// <summary>Uses so much of it, and there is that much: first what was begun, then what goes bad soonest, then the rest in the order of
    /// its name. What it came in is left.</summary>
    public (Larder Larder, Pack Have) Use(RpgContent c, Pack have, Want want, long needed)
    {
        var (open, left, ages) = ((long)Open.GetValueOrDefault(want.Channel), have.ToDictionary(g => g.Key, g => g.Value), Ages.ToDictionary(x => x.Key, x => x.Value.ToArray()));
        var lots = have.Keys.Select(id => c.Goods[id]).Where(g => want.Gives(g) > 0)
            .SelectMany(g => g.Keeps == 0 ? new[] { (Good: g, Age: -1, Nights: int.MaxValue) } : Enumerable.Range(0, g.Keeps).Select(age => (Good: g, Age: age, Nights: g.Keeps - age)))
            .OrderBy(x => x.Nights).ThenBy(x => x.Good.Id, StringComparer.Ordinal);
        foreach (var (good, age, _) in lots)
        {
            var one = (long)want.Gives(good) * Ration;
            var n = (int)Math.Min(Math.Min(left[good.Id], age < 0 ? int.MaxValue : ages[good.Id][age]), Math.Max(0, (needed - open + one - 1) / one));
            if (n == 0) continue;
            left[good.Id] -= n;
            if (age >= 0) ages[good.Id][age] -= n;
            if (c.Goods.All.FirstOrDefault(g => g.Holds == good.Id) is { } skin) left[skin.Id] = left.GetValueOrDefault(skin.Id) + n;
            open += n * one;
        }
        return (this with { Ages = new SortedDictionary<string, IReadOnlyList<int>>(ages.ToDictionary(x => x.Key, x => (IReadOnlyList<int>)x.Value), StringComparer.Ordinal), Open = With(want, (int)(open - needed)) }, Packs.Of(left.Select(g => (g.Key, g.Value))));
    }

    /// <summary>Where there is water, everything that holds some is filled.</summary>
    public (Larder Larder, Pack Have) Filled(RpgContent c, Pack have, Want want) =>
        (this with { Open = With(want, 0) }, Packs.Of(have.Select(g => (c.Goods[g.Key].Holds ?? g.Key, g.Value))));

    IReadOnlyDictionary<string, int> With(Want want, int left) => new SortedDictionary<string, int>(Open.Where(x => x.Key != want.Channel).Append(new(want.Channel, left)).ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal);
}

/// <summary>Something everybody needs every day.</summary>
/// <param name="Channel">How much of it somebody needs.</param>
/// <param name="Gives">How many rations there are in one of a good.</param>
public sealed record Want(string Channel, Func<GoodEntry, int> Gives);
