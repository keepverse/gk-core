using FusionRpg.Core.Stats;

namespace FusionRpg.Core.Stats.Aptitudes;

/// <summary>
/// The commander's aptitude points for a live lawn: what an <c>ILawnBoard</c> answers from. <see cref="Resolve"/>
/// is a bare field read, because a lawn asks many times a frame; the real read, a round trip to the server,
/// happens only in <see cref="Refresh"/>, on the injector's own slow poll.
/// </summary>
public sealed class CommanderAllocationSource
{
    readonly Func<AptitudeAllocation> _read;
    AptitudeAllocation _cached = AptitudeAllocation.Empty;

    public CommanderAllocationSource(Func<AptitudeAllocation> read) =>
        _read = read ?? throw new ArgumentNullException(nameof(read));

    /// <summary>Called on a poll tick, never on the hot path. There is no server-side revision number
    /// to gate on today (<c>AptitudeEndpoints.ProjectState</c> carries none) — the injector's own poll
    /// cadence IS the "one revision," so this unconditionally re-reads and replaces the cache each
    /// call, exactly once per call, never more.</summary>
    public void Refresh() => _cached = _read();

    /// <summary>The hot-path delegate for <c>aptitudeAllocation</c> — a bare field read, never a call
    /// into the reader. <paramref name="_"/> is unused: this source is scoped to the local injector's
    /// one active commander, not per-<see cref="StatContext.PlayerId"/> — the same single-player-local
    /// shape <c>CheatState.PvzStatsRevision</c> already uses.</summary>
    public AptitudeAllocation Resolve(StatContext _) => _cached;
}
