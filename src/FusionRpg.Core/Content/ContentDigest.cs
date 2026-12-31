using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Canonical-JSON SHA-256 digests (blueprint `rpg-kernel/src/digest.ts`):
/// `digestJson` = `sha256:&lt;hex&gt;` over canonical JSON (sorted keys, no
/// whitespace, undefined omitted) via the W2 <see cref="CanonicalJson"/>.
/// </summary>
public static class ContentDigest
{
    public static string DigestJson(JsonNode? value) => "sha256:" + CanonicalJson.ComputeIntentHash(value);

    public static string Sha256Hex(string input)
    {
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }

    public static string ShortHash(JsonNode? value, int length = 8) =>
        CanonicalJson.ComputeIntentHash(value)[..length];

    public static string DigestHex(string digest) =>
        digest.StartsWith("sha256:", StringComparison.Ordinal) ? digest["sha256:".Length..] : digest;

    /// <summary>`sha256-&lt;base64 of digest bytes&gt;` (blueprint `integrityFromDigest`).</summary>
    public static string IntegrityFromDigest(string digest) =>
        "sha256-" + Convert.ToBase64String(Convert.FromHexString(DigestHex(digest)));
}
