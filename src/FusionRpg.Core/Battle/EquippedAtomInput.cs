using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Stats.Derived;

namespace FusionRpg.Core.Battle;

/// <summary>One line of worn or innate content with GG-49 role/item attribution
/// (<see cref="ContributionSourceIds.Equip"/>), or — when <see cref="SocketIndex"/> carries a value —
/// a socketed insert's atom (<see cref="ContributionSourceIds.Insert"/>), or — when
/// <see cref="ComboId"/> carries a value — a satisfied Strain/Splice's atom
/// (<see cref="ContributionSourceIds.Combo"/>). The index is the socket's
/// own 0-based position: the ONLY thing distinguishing two identical gems in two sockets, so it is
/// data on the input, never recomputed at the mint. A null index means the host's own affix.
/// <para><see cref="Circuit"/> is the combination's own 0-based circuit index
/// (strain-splice-host combo-bind, arm 2): the same comboId can fire in two circuits on one
/// eight-socket host, so the id carries it (defaulting to 0) exactly as an insert carries its
/// socket. Ignored unless <see cref="ComboId"/> is set.</para></summary>
/// <param name="SourceIdOverride">Set for content the creature is born with; nothing wears it.</param>
public readonly record struct EquippedAtomInput(
    string Role, string ItemRefId, AtomRow Atom, int? SocketIndex = null,
    string? ComboId = null, int? Circuit = null, string? SourceIdOverride = null)
{
    public bool IsInnate => !string.IsNullOrWhiteSpace(SourceIdOverride);

    public string SourceId => IsInnate ? SourceIdOverride!.Trim()
        : ComboId is { } combo ? ContributionSourceIds.Combo(Role, ItemRefId, combo, Circuit ?? 0)
        : SocketIndex is { } socket ? ContributionSourceIds.Insert(Role, ItemRefId, socket)
        : ContributionSourceIds.Equip(Role, ItemRefId);
}
