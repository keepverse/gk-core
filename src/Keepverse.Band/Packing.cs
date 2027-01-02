using Keepverse.Actor;

namespace Keepverse.Band;

/// <summary>Anything that has to be on a back: one unit of a good, or one piece of spare gear.</summary>
/// <param name="Worth">What is worth least for the room it takes stays behind first.</param>
internal sealed record Ware(string Id, int Weight, int PerSlot, Amount Worth, TagSet Tags);

/// <summary>Whole numbers for what a back holds: weight in hundredths, and slots in parts.</summary>
public readonly record struct Bulk(long Weight, long Room)
{
    public const int Hundredths = 100;
    /// <summary>One to ten wares share a slot without a rest.</summary>
    public const int Slot = 2520;
    public Bulk Plus(Bulk more, int times) => new(Weight + more.Weight * times, Room + more.Room * times);
}

/// <summary>A stack, as far as carrying goes.</summary>
/// <param name="Has">What all its bodies hold together.</param>
/// <param name="Takes">What one unit of each ware takes of that.</param>
/// <param name="Minds">For each level of burden, whether that is where it loses something it has.</param>
public sealed record Back(string Id, int Bodies, Bulk Has, IReadOnlyDictionary<string, Bulk> Takes, IReadOnlyList<bool> Minds)
{
    /// <summary>How many more fit beside <paramref name="used"/> until it is so many percent full.</summary>
    public int Fits(string ware, Bulk used, int percent)
    {
        var one = Takes[ware];
        return (int)Math.Clamp(Math.Min((Has.Weight * percent / 100 - used.Weight) / one.Weight, (Has.Room * percent / 100 - used.Room) / one.Room), 0, int.MaxValue);
    }

    /// <summary>Percent it is full, never told too low.</summary>
    public int Share(Bulk used) => (int)Math.Max(Percent(used.Weight, Has.Weight), Percent(used.Room, Has.Room));
    static long Percent(long used, long has) => used == 0 ? 0 : (used * 100 + has - 1) / has;

    /// <summary>How much of it one of its bodies holds, in thousandths.</summary>
    public long Each(string ware) => Bodies > 0 && Takes[ware] is var one ? Math.Min(Has.Weight * 1000 / (one.Weight * Bodies), Has.Room * 1000 / (one.Room * Bodies)) : 0;

    /// <summary>Percent that all of these are full, as if they were one.</summary>
    public static int Share(IReadOnlyCollection<(Back Back, Pack Pack)> line)
    {
        static Bulk Sum(IEnumerable<Bulk> all) => all.Aggregate(new Bulk(), (sum, b) => sum.Plus(b, 1));
        return line.Count == 0 ? 0 : (line.First().Back with { Has = Sum(line.Select(x => x.Back.Has)) }).Share(Sum(line.Select(x => x.Back.Used(x.Pack))));
    }

    public Bulk Used(Pack pack) => pack.Aggregate(new Bulk(), (sum, x) => sum.Plus(Takes[x.Key], x.Value));
}

/// <param name="ByHand">What the player put there and still fits.</param>
/// <param name="Left">What nobody can carry.</param>
public sealed record Packed(IReadOnlyDictionary<string, Pack> Backs, IReadOnlyDictionary<string, Pack> ByHand, Pack Left);

/// <summary>Who carries what. The same band with the same things is always packed the same.</summary>
internal static class Packing
{
    /// <param name="backs">In their order, which settles a tie.</param>
    /// <param name="byHand">What the player put on a back stays there, as far as it fits.</param>
    /// <param name="levels">Percent, from the lightest: everyone is filled up to one before anyone goes on to the next.</param>
    /// <param name="first">So many of these are chosen before anything else when not everything fits.</param>
    public static Packed Of(IReadOnlyList<Back> backs, IReadOnlyDictionary<string, Ware> wares, Pack have, IReadOnlyDictionary<string, Pack> byHand, IReadOnlyList<int> levels, Func<Pack>? first = null)
    {
        var ids = have.Where(x => x.Value > 0).Select(x => x.Key).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        var free = ids.Select(id => have[id]).ToArray();
        var (fixedOn, used) = (new int[backs.Count, ids.Length], new Bulk[backs.Count]);
        for (var b = 0; b < backs.Count; b++)
            for (var w = 0; w < ids.Length; w++)
                if (byHand.GetValueOrDefault(backs[b].Id)?.GetValueOrDefault(ids[w]) is > 0 and var wanted) Put(fixedOn, used, free, b, w, Math.Min(Math.Min(wanted, free[w]), backs[b].Fits(ids[w], used[b], 100)));

        var each = ids.Select(id => backs.Select(b => b.Each(id)).ToArray()).ToArray();
        // First what it matters most for whose back it is on: how much better the best is than the best of the others.
        long Gap(int w) => each[w].DefaultIfEmpty(0).Max() is var best and > 0 && each[w].Where(x => x < best).DefaultIfEmpty(best).Max() is var next ? best * 1000 / Math.Max(1, next) : 0;
        var order = Enumerable.Range(0, ids.Length).OrderByDescending(Gap).ToArray();
        var onto = levels.Select((_, l) => ids.Select((_, w) => Enumerable.Range(0, backs.Count).OrderBy(b => backs[b].Minds[l]).ThenByDescending(b => each[w][b]).ToArray()).ToArray()).ToArray();

        var laid = Lay(free);
        if (laid.Left.Any(n => n > 0))
        {
            // Not everything fits. What is worth most for the room it takes is chosen first, each as far as all that is chosen still fits.
            var chosen = new int[ids.Length];
            void Choose(int w, int upTo)
            {
                bool Fit(int n) => Lay(chosen.Select((c, i) => i == w ? n : c).ToArray()).Left.All(x => x == 0);
                var (most, never) = (chosen[w], upTo + 1);
                for (var n = upTo; never - most > 1; n = (most + never) / 2)
                    if (Fit(n)) most = n; else never = n;
                chosen[w] = most;
            }
            var before = first?.Invoke();
            for (var w = 0; w < ids.Length; w++)
                if (before?.GetValueOrDefault(ids[w]) is > 0 and var wanted) Choose(w, Math.Min(wanted, free[w]));
            foreach (var w in Enumerable.Range(0, ids.Length).OrderByDescending(w => wares[ids[w]].Worth.PerMille(each[w].DefaultIfEmpty(0).Max()))) Choose(w, free[w]);
            laid = Lay(chosen);
        }
        IReadOnlyDictionary<string, Pack> ByBack(int[,] on) => Enumerable.Range(0, backs.Count).ToDictionary(b => backs[b].Id, b => Packs.Of(ids.Select((id, w) => (id, on[b, w]))));
        return new(ByBack(laid.On), ByBack(fixedOn), Packs.Of(ids.Select((id, w) => (id, have[id] - Enumerable.Range(0, backs.Count).Sum(b => laid.On[b, w])))));

        (int[,] On, int[] Left) Lay(int[] goods)
        {
            var (on, full, left) = ((int[,])fixedOn.Clone(), (Bulk[])used.Clone(), (int[])goods.Clone());
            for (var l = 0; l < levels.Count; l++)
                foreach (var w in order)
                    foreach (var b in onto[l][w])
                    {
                        if (left[w] == 0) break;
                        Put(on, full, left, b, w, Math.Min(left[w], backs[b].Fits(ids[w], full[b], levels[l])));
                    }
            return (on, left);
        }

        void Put(int[,] on, Bulk[] full, int[] left, int b, int w, int n)
        {
            on[b, w] += n;
            left[w] -= n;
            full[b] = full[b].Plus(backs[b].Takes[ids[w]], n);
        }
    }
}
