namespace Keepverse.Kernel;

/// <summary>Repeatable chance: xoshiro256** seeded through SplitMix64. Everything that is drawn has a stream of its own,
/// named by what it is, so one more draw here never moves another there. The numbers are fixed: saves and replays
/// depend on them, and <c>System.Random</c> promises nothing between versions.</summary>
public sealed class RandomStream
{
    ulong _s0, _s1, _s2, _s3;

    public RandomStream(ulong seed) => (_s0, _s1, _s2, _s3) = (Mix(ref seed), Mix(ref seed), Mix(ref seed), Mix(ref seed));

    /// <param name="name">What is drawn, and for what: "drop/12/c12-even".</param>
    public static RandomStream Of(ulong seed, string name) => new(seed ^ Hash(name));

    public ulong Next()
    {
        unchecked
        {
            var result = Turn(_s1 * 5, 7) * 9;
            var t = _s1 << 17;
            _s2 ^= _s0;
            _s3 ^= _s1;
            _s1 ^= _s2;
            _s0 ^= _s3;
            _s2 ^= t;
            _s3 = Turn(_s3, 45);
            return result;
        }
    }

    /// <summary>0 to one less than <paramref name="count"/>, each as likely as the other.</summary>
    public uint Below(uint count)
    {
        if (count == 0) throw new ArgumentOutOfRangeException(nameof(count), count, "nothing to choose from");
        var uneven = unchecked((uint)-(int)count) % count; // what is left of 2^32 after whole rounds
        while (true)
            if ((uint)(Next() >> 32) is var r && r >= uneven) return r % count;
    }

    public int Below(int count) => count > 0 ? (int)Below((uint)count) : throw new ArgumentOutOfRangeException(nameof(count), count, "nothing to choose from");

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

    static ulong Turn(ulong x, int by) => (x << by) | (x >> (64 - by));

    static ulong Mix(ref ulong state)
    {
        unchecked
        {
            var z = state += 0x9E3779B97F4A7C15UL;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }
    }

    static ulong Hash(string text)
    {
        var h = 14695981039346656037UL;
        foreach (var ch in text) h = unchecked((h ^ ch) * 1099511628211UL);
        return h;
    }
}
