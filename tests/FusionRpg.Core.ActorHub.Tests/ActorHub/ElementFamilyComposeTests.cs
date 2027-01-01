using FusionRpg.Core.Stats.Derived;
using Xunit;

namespace FusionRpg.Core.Tests.ActorHub;

public class ElementFamilyComposeTests
{
    [Theory]
    [InlineData(nameof(DerivedStatChannels.CombatPenetrationPrefix))]
    [InlineData(nameof(DerivedStatChannels.CombatAbsorptionPrefix))]
    [InlineData(nameof(DerivedStatChannels.CombatAmplificationPrefix))]
    [InlineData(nameof(DerivedStatChannels.CombatReductionPrefix))]
    [InlineData(nameof(DerivedStatChannels.CombatReflectRatePrefix))]
    [InlineData(nameof(DerivedStatChannels.CombatParryRatePrefix))]
    [InlineData(nameof(DerivedStatChannels.CombatBlockRatePrefix))]
    public void OmniAdditiveForNewFamilies(string familyConstName)
    {
        // Every new H.1 family composes omni + element as a pure sum -- FlatSum has no multiplicative
        // path in DerivedComposer at all, so "omni x element" cannot arise by construction. Proven
        // per-family (not just asserted of the mechanism in general) so a future compose-kind change
        // on ONE family would be caught here rather than only in a generic architecture test.
        var family = familyConstName switch
        {
            nameof(DerivedStatChannels.CombatPenetrationPrefix) => DerivedStatChannels.CombatPenetrationPrefix,
            nameof(DerivedStatChannels.CombatAbsorptionPrefix) => DerivedStatChannels.CombatAbsorptionPrefix,
            nameof(DerivedStatChannels.CombatAmplificationPrefix) => DerivedStatChannels.CombatAmplificationPrefix,
            nameof(DerivedStatChannels.CombatReductionPrefix) => DerivedStatChannels.CombatReductionPrefix,
            nameof(DerivedStatChannels.CombatReflectRatePrefix) => DerivedStatChannels.CombatReflectRatePrefix,
            nameof(DerivedStatChannels.CombatParryRatePrefix) => DerivedStatChannels.CombatParryRatePrefix,
            nameof(DerivedStatChannels.CombatBlockRatePrefix) => DerivedStatChannels.CombatBlockRatePrefix,
            _ => throw new ArgumentOutOfRangeException(nameof(familyConstName))
        };

        var composer = new DerivedComposer();
        var omniChannel = $"{family}.omni";
        var fireChannel = $"{family}.fire";
        var snap = composer.Compose(new[]
        {
            new DerivedModifier(omniChannel, DerivedModifierOp.Flat, 4.0),
            new DerivedModifier(fireChannel, DerivedModifierOp.Flat, 3.0)
        });

        // Each channel composes independently (additive by construction) -- there is no "total" reader
        // yet to sum them (that is mitigation-chain/evasion-chain/reflection's job, T5), so what this
        // phase can prove is that omni and the element slot are SEPARATE additive channels, neither
        // multiplying the other, which is the precondition the future reader's "totalX = omni + element"
        // formula depends on.
        Assert.Equal(4.0, snap.Get(omniChannel));
        Assert.Equal(3.0, snap.Get(fireChannel));
    }
}
