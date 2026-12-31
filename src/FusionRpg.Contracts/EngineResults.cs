namespace FusionRpg.Contracts;

/// <summary>
/// Read outcome: either a value or a named refusal. Ported 1:1 from the
/// blueprint `ReadResult&lt;T&gt;` discriminated union (primitives.ts).
/// </summary>
public sealed class ReadResult<T>
{
    public bool Ok { get; init; }
    public T? Value { get; init; }
    public Refusal? Refusal { get; init; }

    public static ReadResult<T> Success(T value) => new() { Ok = true, Value = value };

    public static ReadResult<T> Refused(Refusal refusal) => new() { Ok = false, Refusal = refusal };
}

public enum MutationStatus
{
    Committed,
    Replayed,
    Refused,
}

/// <summary>
/// Result of a mutating command (blueprint `MutationResult&lt;T&gt;`).
/// Refusals keep the receipt when an intent was already recorded
/// (idempotency conflict, stored refusal) — receipt may be null then.
/// Duplicate delivery semantics follow D2: same requestId + same payload
/// replays; same requestId + different payload refuses by name.
/// </summary>
public sealed class MutationResult<T>
{
    public MutationStatus Status { get; init; }
    public bool Ok => Status != MutationStatus.Refused;
    public T? Value { get; init; }
    public ReceiptRef? Receipt { get; init; }
    public Refusal? Refusal { get; init; }

    public static MutationResult<T> Committed(T value, ReceiptRef receipt) =>
        new() { Status = MutationStatus.Committed, Value = value, Receipt = receipt };

    public static MutationResult<T> Replayed(T value, ReceiptRef receipt) =>
        new() { Status = MutationStatus.Replayed, Value = value, Receipt = receipt };

    public static MutationResult<T> Refused(Refusal refusal, ReceiptRef? receipt = null) =>
        new() { Status = MutationStatus.Refused, Refusal = refusal, Receipt = receipt };
}
