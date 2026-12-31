namespace FusionRpg.Core.Actions;

/// <summary>
/// The one-request dice stream filter, ported 1:1 from snapshot
/// <c>services/game/chance-stream-filter.ts</c> (T8.2a W8; observed behaviour,
/// U3). Holds <c>[[roll:</c> candidates until their closing <c>]]</c> (then emits
/// nothing) and holds <c>[branch:</c> … <c>[/branch]</c> the same way, so the
/// player never watches a placeholder or both halves of a branch stream and
/// mutate. A malformed candidate is released verbatim with a bounded prefix; a
/// partial candidate at end-of-stream is released by <see cref="Flush"/>.
/// Nothing here rolls, decides or changes saved content.
/// </summary>
public sealed class ChanceStreamFilter
{
    const string RollOpener = "[[roll:";
    const string RollCloser = "]]";
    const string BranchOpener = "[branch:";
    const string BranchCloser = "[/branch]";
    const int PlaceholderBodyMax = 64;
    const int RollBodyWhitespaceSlack = 16;
    // ROLL_HOLD_MAX = ROLL_OPENER.length (6) + PLACEHOLDER_BODY_MAX (64) + slack (16).
    const int RollHoldMax = 86;
    const int BranchHoldMax = 8192;

    enum Mode { Idle, Roll, Branch }

    string _carry = "";
    Mode _mode = Mode.Idle;

    /// <summary>Take a streamed chunk, return only what the player should watch right now.</summary>
    public string Push(string content)
    {
        _carry += content ?? "";
        return Drain(final: false);
    }

    /// <summary>End of stream: hand back whatever is still held, minus any span that closed cleanly.</summary>
    public string Flush()
    {
        var remaining = Drain(final: true);
        _carry = "";
        _mode = Mode.Idle;
        return remaining;
    }

    static int EndOfCloserRun(string text, int from)
    {
        var end = from;
        while (end < text.Length && text[end] == ']') end++;
        return end;
    }

    static int FirstLineBreak(string text)
    {
        for (var i = 0; i < text.Length; i++)
            if (text[i] is '\r' or '\n') return i;
        return -1;
    }

    string Drain(bool final)
    {
        var visible = "";
        while (true)
        {
            if (_mode == Mode.Idle)
            {
                var opener = _carry.IndexOf('[');
                if (opener == -1)
                {
                    visible += _carry;
                    _carry = "";
                    return visible;
                }
                visible += _carry[..opener];
                _carry = _carry[opener..];
                var lower = _carry.ToLowerInvariant();
                if (lower.StartsWith(RollOpener, StringComparison.Ordinal))
                {
                    _mode = Mode.Roll;
                    continue;
                }
                if (lower.StartsWith(BranchOpener, StringComparison.Ordinal))
                {
                    _mode = Mode.Branch;
                    continue;
                }
                if (RollOpener.StartsWith(lower, StringComparison.Ordinal)
                    || BranchOpener.StartsWith(lower, StringComparison.Ordinal))
                {
                    // Still growing: "[", "[[", "[[r" could all become a claimed opener.
                    if (!final) return visible;
                    visible += _carry;
                    _carry = "";
                    return visible;
                }
                // Not a claimed head: release the bracket alone so a following "[" can start a candidate.
                visible += _carry[..1];
                _carry = _carry[1..];
                continue;
            }

            if (_mode == Mode.Roll)
            {
                var closer = _carry.IndexOf(RollCloser, RollOpener.Length, StringComparison.Ordinal);
                var lineBreak = FirstLineBreak(_carry);
                if (closer != -1 && closer <= RollHoldMax && (lineBreak == -1 || closer < lineBreak))
                {
                    var end = EndOfCloserRun(_carry, closer + RollCloser.Length);
                    if (end == _carry.Length && !final) return visible;
                    _carry = _carry[end..];
                    _mode = Mode.Idle;
                    continue;
                }
                if (lineBreak != -1 || _carry.Length > RollHoldMax || final)
                {
                    // Bounded release of the failed candidate's own prefix (line break or cap).
                    var cut = Math.Max(1, Math.Min(lineBreak != -1 ? lineBreak : _carry.Length, RollHoldMax));
                    visible += _carry[..cut];
                    _carry = _carry[cut..];
                    _mode = Mode.Idle;
                    continue;
                }
                return visible;
            }

            // Branch arm: case-insensitive closer match on the carry itself.
            var branchCloser = _carry.IndexOf(BranchCloser, Math.Min(BranchOpener.Length, _carry.Length),
                StringComparison.OrdinalIgnoreCase);
            if (branchCloser != -1)
            {
                _carry = _carry[(branchCloser + BranchCloser.Length)..];
                _mode = Mode.Idle;
                continue;
            }
            if (_carry.Length > BranchHoldMax || final)
            {
                var cut = Math.Max(1, Math.Min(_carry.Length, BranchHoldMax));
                visible += _carry[..cut];
                _carry = _carry[cut..];
                _mode = Mode.Idle;
                continue;
            }
            return visible;
        }
    }
}
