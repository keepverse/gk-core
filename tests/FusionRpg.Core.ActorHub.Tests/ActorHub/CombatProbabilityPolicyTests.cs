using System.Reflection;
using FusionRpg.Core.Stats.Derived;
using Xunit;

namespace FusionRpg.Core.Tests.ActorHub;

public class CombatProbabilityPolicyTests
{
    [Fact]
    public void CombatProbabilityPolicy_declaresNoPowerOrDefenseScale()
    {
        // The decisive negative evidence the whole correction rests on. If this ever starts passing
        // FALSE (i.e. one of these properties is added), the units correction's own premise needs
        // re-checking before anyone trusts it again — this is not a test that should be "fixed" by
        // deleting it.
        var members = typeof(CombatProbabilityPolicy)
            .GetProperties(BindingFlags.Public | BindingFlags.Static)
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.DoesNotContain("PowerScale", members);
        Assert.DoesNotContain("DefenseScale", members);

        // What IS there — the genuinely sigmoid families — so the test also pins the positive claim,
        // not only the absence.
        Assert.Contains("AccuracyScale", members);
        Assert.Contains("CritRateScale", members);
        Assert.Contains("CritDamageScale", members);
    }
}
