namespace FusionRpg.Core.Hashing;

/// <summary>Deterministic 32-bit string hash (FNV-1a + final avalanche, JS unsigned shifts).</summary>
public static class SimHash
{
    public static uint String(string text)
    {
        unchecked
        {
            uint h = 0x811c9dc5;
            foreach (char ch in text)
            {
                h ^= ch;
                h *= 0x01000193;
            }
            h ^= h >> 16;
            h *= 0x85ebca6b;
            h ^= h >> 13;
            h *= 0xc2b2ae35;
            h ^= h >> 16;
            return h;
        }
    }
}
