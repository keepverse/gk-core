namespace Keepverse.Rpg;

/// <summary>SplitMix64, one stream for each thing that is drawn, so adding a draw to one never moves another.</summary>
public sealed class RandomStream
{
    ulong _state;

    RandomStream(ulong state) => _state = state;

    public static RandomStream Of(ulong runSeed, string label, int contract, string offer = "")
    {
        var h = 14695981039346656037UL ^ runSeed;
        foreach (var ch in FormattableString.Invariant($"{label}/{contract}/{offer}")) h = unchecked((h ^ ch) * 1099511628211UL);
        return new RandomStream(h);
    }

    public ulong Next()
    {
        unchecked
        {
            var z = _state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    public int Below(int count) => (int)(Next() % (ulong)count);

    public int Between((int Least, int Most) range) => range.Least + Below(range.Most - range.Least + 1);

    public bool Chance(int percent) => Below(100) < percent;

    public T Pick<T>(IReadOnlyList<T> list) => list[Below(list.Count)];

    /// <summary>Distinct picks, as many as there are.</summary>
    public IReadOnlyList<T> Pick<T>(IReadOnlyList<T> list, int count)
    {
        var left = list.ToList();
        var picked = new List<T>();
        while (picked.Count < count && left.Count > 0)
        {
            var i = Below(left.Count);
            picked.Add(left[i]);
            left.RemoveAt(i);
        }
        return picked;
    }
}
