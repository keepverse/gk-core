using System.Security.Cryptography;
using System.Text;

namespace FusionRpg.Core.Hashing;

/// <summary>Lowercase hex SHA-256 of UTF-8 bytes (server <c>utils/sha256.ts</c>). Data cache keys only, never secrets.</summary>
public static class Sha256Hex
{
    public static string Of(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
