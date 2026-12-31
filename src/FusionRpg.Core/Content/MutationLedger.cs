using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Ledger inspect outcome (blueprint `LedgerInspect`).</summary>
public abstract record LedgerInspect<T>
{
    public sealed record Proceed : LedgerInspect<T>;
    public sealed record Replay(T Value, ReceiptRef Receipt) : LedgerInspect<T>;
    public sealed record Conflict(ReceiptRef Receipt) : LedgerInspect<T>;
}

/// <summary>Persisted ledger row (blueprint `LedgerEntryRecord`); value serialized as JSON node.</summary>
public sealed record LedgerEntryRecord(
    string RequestId, string Operation, string IntentHash, ReceiptRef Receipt, JsonNode? Value);

/// <summary>
/// In-memory mutation idempotency ledger with synthetic receipts (blueprint
/// `mutation-ledger.ts`): deterministic receipts so authoring ports behave
/// like canonical mutations for replay/conflict tests.
/// </summary>
public sealed class MutationLedger
{
    sealed record Entry(string Operation, string IntentHash, ReceiptRef Receipt, object? Value);

    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public MutationLedger(IReadOnlyList<LedgerEntryRecord>? entries = null)
    {
        if (entries is null) return;
        foreach (var entry in entries)
        {
            _entries[entry.RequestId] = new Entry(entry.Operation, entry.IntentHash, entry.Receipt, entry.Value);
        }
    }

    public IReadOnlyList<LedgerEntryRecord> SnapshotEntries() =>
        _entries
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new LedgerEntryRecord(
                kv.Key, kv.Value.Operation, kv.Value.IntentHash, kv.Value.Receipt,
                kv.Value.Value as JsonNode))
            .ToArray();

    public LedgerInspect<T> Inspect<T>(string requestId, string operation, string intentHash)
    {
        if (!_entries.TryGetValue(requestId, out var entry)) return new LedgerInspect<T>.Proceed();
        if (entry.Operation != operation || entry.IntentHash != intentHash) return new LedgerInspect<T>.Conflict(entry.Receipt);
        return new LedgerInspect<T>.Replay((T)entry.Value!, entry.Receipt);
    }

    public (T Value, ReceiptRef Receipt) Record<T>(string requestId, string operation, string intentHash, T value)
    {
        var receipt = SyntheticReceipt(requestId, intentHash);
        _entries[requestId] = new Entry(operation, intentHash, receipt, value);
        return (value, receipt);
    }

    public static ReceiptRef SyntheticReceipt(string requestId, string intentHash) =>
        new($"receipt:{ContentDigest.Sha256Hex($"{requestId}|{intentHash}")[..24]}", requestId, intentHash, null);

    public static string MutationIntentHash(string operation, JsonNode? payload) =>

        ContentDigest.DigestJson(new JsonObject { ["operation"] = operation, ["payload"] = payload });
}
