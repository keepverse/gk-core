using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

public sealed record RewardXpApplyResult(
    bool Ok, string Code, string Message, IReadOnlyDictionary<string, int> Revisions)
{
    public static RewardXpApplyResult Accept(IReadOnlyDictionary<string, int> revisions) =>
        new(true, "", "", revisions);
    public static RewardXpApplyResult Refuse(string code, string message) =>
        new(false, code, message, new Dictionary<string, int>(StringComparer.Ordinal));
}

public sealed partial class RpgStore
{
    /// <summary>
    /// W11 reward atomicity: applies all reward XP grants for one canonical
    /// reward application operation key in a single SQLite transaction with a
    /// durable operation ledger (`rpg_reward_sheet_xp_apply`). Replays and
    /// concurrent retries observe the ledger and never double-award XP. The
    /// caller commits pending inventory/flags/marker in DataKernel first, then
    /// calls this idempotent owner, then finalizes the marker; a crash at any
    /// point is recoverable without partial XP or double grants.
    /// </summary>
    public RewardXpApplyResult ApplyRewardXpOnce(
        string operationKey, IReadOnlyDictionary<string, int> grants, string? requestId = null)
    {
        if (string.IsNullOrWhiteSpace(operationKey))
            return RewardXpApplyResult.Refuse("invalid_request", "operationKey is required");
        if (grants is null || grants.Count == 0) return RewardXpApplyResult.Accept(new Dictionary<string, int>(StringComparer.Ordinal));
        lock (_gate)
        {
            using var db = OpenUnlocked();
            EnsureUniqueActorAttributeSchemaUnlocked(db);
            var prior = ReadRewardXpApplyUnlocked(db, operationKey);
            if (prior.Count > 0) return RewardXpApplyResult.Accept(prior);
            using var tx = db.BeginTransaction();
            var revisions = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var pair in grants.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var actorId = (pair.Key ?? "").Trim();
                var amount = pair.Value;
                if (actorId.Length == 0) { tx.Rollback(); return RewardXpApplyResult.Refuse("invalid_payload", "xp reward target actor is required"); }
                if (amount < 0) { tx.Rollback(); return RewardXpApplyResult.Refuse("invalid_payload", "xp reward amount must be non-negative"); }
                if (amount == 0) continue;
                var (ok, why, _, _) = AwardUniqueActorXpUnlocked(db, actorId, amount, tx);
                if (!ok) { tx.Rollback(); return RewardXpApplyResult.Refuse(why, $"XP reward failed for \"{actorId}\": {why}"); }
                var attrs = ReadUniqueActorAttributesUnlocked(db, actorId, tx);
                var revision = attrs?.Revision ?? 0;
                revisions[actorId] = revision;
                using var insert = db.CreateCommand();
                insert.Transaction = tx;
                insert.CommandText = """
                    INSERT INTO rpg_reward_sheet_xp_apply(operation_key, actor_id, amount, attribute_revision, request_id)
                    VALUES ($key, $actor, $amount, $revision, $request)
                    """;
                insert.Parameters.AddWithValue("$key", operationKey);
                insert.Parameters.AddWithValue("$actor", actorId);
                insert.Parameters.AddWithValue("$amount", amount);
                insert.Parameters.AddWithValue("$revision", revision);
                insert.Parameters.AddWithValue("$request", (object?)requestId ?? DBNull.Value);
                insert.ExecuteNonQuery();
            }
            tx.Commit();
            return RewardXpApplyResult.Accept(revisions);
        }
    }

    public IReadOnlyDictionary<string, int> ReadRewardXpApply(string operationKey)
    {
        if (string.IsNullOrWhiteSpace(operationKey)) return new Dictionary<string, int>(StringComparer.Ordinal);
        lock (_gate)
        {
            using var db = OpenUnlocked();
            EnsureUniqueActorAttributeSchemaUnlocked(db);
            return ReadRewardXpApplyUnlocked(db, operationKey);
        }
    }

    IReadOnlyDictionary<string, int> ReadRewardXpApplyUnlocked(SqliteConnection db, string operationKey)
    {
        var result = new Dictionary<string, int>(StringComparer.Ordinal);
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT actor_id, attribute_revision FROM rpg_reward_sheet_xp_apply WHERE operation_key = $key ORDER BY actor_id";
        cmd.Parameters.AddWithValue("$key", operationKey);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
            result[reader.GetString(0)] = reader.GetInt32(1);
        return result;
    }
}
