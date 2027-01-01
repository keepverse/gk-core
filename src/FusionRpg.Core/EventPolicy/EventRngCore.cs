using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace FusionRpg.Core.EventPolicy;

/// <summary>
/// W12 T12.2 deterministic seeded RNG ported from Story Teller bridge
/// gm-machine/rng.mjs: SHA-256 of seedRef|sessionId|decisionSeq|purpose|ruleId|eventId,
/// first 48 bits big-endian -> fraction in [0,1). No random/clock on decision path.
/// </summary>
public static class EventRngCore
{
    public const double RngDenominator = 281_474_976_710_656d; // 2^48

    static string Part(string? value) => value ?? "";

    public static string RngKey(string? seedRef, string? sessionId, long? decisionSeq,
        string? purpose, string? ruleId, string? eventId) =>
        string.Join("|", Part(seedRef), Part(sessionId),
            decisionSeq.HasValue ? decisionSeq.Value.ToString(CultureInfo.InvariantCulture) : "",
            Part(purpose), Part(ruleId), Part(eventId));

    public static double Roll(string? seedRef, string? sessionId, long? decisionSeq,
        string? purpose, string? ruleId, string? eventId) =>
        RollFromParts(seedRef, sessionId, decisionSeq, purpose, ruleId, eventId);

    public static double RollFromParts(string? seedRef, string? sessionId, long? decisionSeq,
        string? purpose, string? ruleId, string? eventId)
    {
        var key = RngKey(seedRef, sessionId, decisionSeq, purpose, ruleId, eventId);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes(key));
        ulong value = 0;
        for (var i = 0; i < 6; i++) value = (value << 8) | digest[i];
        return value / RngDenominator;
    }

    public static double ChanceRoll(string? seedRef, string? sessionId, long? decisionSeq,
        string? ruleId, string? eventId) =>
        RollFromParts(seedRef, sessionId, decisionSeq, "chance", ruleId, eventId);

    public static double SelectRoll(string? seedRef, string? sessionId, long? decisionSeq,
        string? eventId) =>
        RollFromParts(seedRef, sessionId, decisionSeq, "select", "", eventId);
}
