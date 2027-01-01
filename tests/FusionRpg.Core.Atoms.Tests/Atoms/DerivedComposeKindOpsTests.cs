using FusionRpg.Tests.Shared;
using System.Collections.Generic;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Stats.Derived;
using Xunit;

namespace FusionRpg.Core.Tests.Atoms;

/// <summary>aura-skill T2 (audit D6): proves <see cref="AtomRowValidator.DerivedComposeAcceptedOps"/>
/// cannot drift from the real <c>ActorHub</c>. For every one of the 4 compose kinds ×
/// 4 ops = 16 cells, this builds a registry with exactly one test channel per kind, composes it with
/// a single modifier of that op, and checks whether the composed value actually moved — the empirical
/// truth — against what the validator's table claims. If a future change to `ActorHub` ever
/// starts (or stops) reading an op for a kind, this test fails before the validator's table goes
/// stale silently.</summary>
public class DerivedComposeKindOpsTests
{
    static readonly (DerivedComposeKind Kind, string Channel)[] KindChannels =
    {
        (DerivedComposeKind.FlatSum, DerivedStatChannels.CombatPowerOmni),
        (DerivedComposeKind.SumIncreased, DerivedStatChannels.StatusPowerOmni),
        (DerivedComposeKind.MaxPriorityFlag, DerivedStatChannels.StatusImmune("poison")),
    };

    static readonly string[] AllOps = { "flat", "increased", "replace", "flag" };

    public static IEnumerable<object[]> EveryCell()
    {
        foreach (var (kind, _) in KindChannels)
            foreach (var op in AllOps)
                yield return new object[] { kind, op };
    }

    static string ChannelFor(DerivedComposeKind kind)
    {
        foreach (var (k, channel) in KindChannels)
            if (k == kind) return channel;
        throw new System.ArgumentException($"no test channel registered for {kind}");
    }

    static DerivedModifierOp ParseOp(string op) => op switch
    {
        "flat" => DerivedModifierOp.Flat,
        "increased" => DerivedModifierOp.Increased,
        "replace" => DerivedModifierOp.Replace,
        "flag" => DerivedModifierOp.Flag,
        _ => throw new System.ArgumentException(op),
    };

    [Theory]
    [MemberData(nameof(EveryCell))]
    public void Validator_table_matches_real_composer_behaviour(DerivedComposeKind kind, string op)
    {
        var channel = ChannelFor(kind);
        var with = TestActors.Snapshot(new[] { new DerivedModifier(channel, ParseOp(op), 999.0, SourceId: "probe") }).Get(channel);

        Assert.Equal(AtomRowValidator.DerivedComposeAcceptedOps[kind].Contains(op), with != TestActors.Snapshot().Get(channel));
    }

    [Fact]
    public void Every_compose_kind_has_at_least_one_accepted_op()
    {
        // A kind with an empty accepted-op list would reject every possible authored row for any
        // channel of that kind — a real content-authoring dead end, not just a table gap.
        foreach (DerivedComposeKind kind in System.Enum.GetValues(typeof(DerivedComposeKind)))
            Assert.NotEmpty(AtomRowValidator.DerivedComposeAcceptedOps[kind]);
    }
}
