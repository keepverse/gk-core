using FusionRpg.Core.Battle.Timeline;
using FusionRpg.Core.Stats.Derived;

namespace FusionRpg.Core.Actions.Duration;

/// <summary>
/// T29 (action-todo.md, spec-duration-resolver.md §4): the real, `turn.speed`-backed
/// <see cref="IDurationResolver"/> — unblocked by P0.5 (battle-timeline `TurnReadiness`, 2026-08-28).
/// Converts an already-clamped victim-turn count into ticks using the victim's OWN cadence, read
/// through <see cref="ActorDerivedSnapshot"/> exactly once per call — never cached, since a buff or
/// debuff can move `turn.speed` between two calls (the same freshness rule
/// <c>ResourceChannelReader</c> already follows for `max`/`ratePerTick`).
/// </summary>
public sealed class BattleDurationResolver : IDurationResolver
{
    readonly Func<string, ActorDerivedSnapshot> _snapshotOf;

    public BattleDurationResolver(Func<string, ActorDerivedSnapshot> snapshotOf) =>
        _snapshotOf = snapshotOf ?? throw new ArgumentNullException(nameof(snapshotOf));

    public long ToTicks(int victimTurns, string victimPtr)
    {
        if (victimTurns < 0)
            throw new ArgumentOutOfRangeException(nameof(victimTurns), victimTurns, "a victim-turn count is never negative");
        if (victimTurns == 0)
            return 0; // no readiness floor applies to an authored zero -- there is nothing to wait out

        var snapshot = _snapshotOf(victimPtr);
        var rawSpeed = (long)snapshot.Get(DerivedTurnChannels.Speed);
        var rawHaste = (long)snapshot.Get(DerivedTurnChannels.Haste);
        // "Speed clamped before division" (spec-readiness-model.md boundaries) -- clamped to the
        // registered default, not an arbitrary 1, for a snapshot that carries neither channel.
        var speed = rawSpeed > 0 ? rawSpeed : DerivedStatPolicy.TurnDefaultSpeed;
        var haste = rawHaste > 0 ? rawHaste : DerivedTurnChannels.NominalHasteMilli;

        var rate = TurnReadiness.EffectiveRate(speed, haste);
        var ticksPerTurn = TurnReadiness.TicksPerFullTurn(rate);
        return checked((long)victimTurns * ticksPerTurn);
    }
}
