using System.Text.Json;
using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

public sealed record CharacterSheetHistoryRow(
    int Revision, IReadOnlyDictionary<string, int> Scores,
    int UnspentPoints, int HpCurrent, int HpMax, string? RequestId);

public sealed partial class RpgStore
{
    /// <summary>
    /// Canonical absolute-attribute inputs for a unified character (Q1, 2026-12-30): twelve scores,
    /// unspent attribute points, HP current/max, revision. Keyed by the UniqueActor instance id; no
    /// Studio session column and no derived totals. Level/XP stay on `rpg_unique_actors`.
    /// </summary>
    void EnsureUniqueActorAttributeSchemaUnlocked(SqliteConnection db)
    {
        Exec(db, """
            CREATE TABLE IF NOT EXISTS rpg_unique_actor_attributes (
              instance_id    TEXT    PRIMARY KEY,
              scores_json    TEXT    NOT NULL,
              unspent_points INTEGER NOT NULL,
              hp_current     INTEGER NOT NULL,
              hp_max         INTEGER NOT NULL,
              revision       INTEGER NOT NULL,
              updated_utc    TEXT    NOT NULL
            );
            CREATE TABLE IF NOT EXISTS rpg_unique_actor_attribute_history (
              instance_id    TEXT    NOT NULL,
              revision       INTEGER NOT NULL,
              scores_json    TEXT    NOT NULL,
              unspent_points INTEGER NOT NULL,
              hp_current     INTEGER NOT NULL,
              hp_max         INTEGER NOT NULL,
              updated_utc    TEXT    NOT NULL,
              request_id     TEXT,
              PRIMARY KEY (instance_id, revision)
            );
            CREATE TABLE IF NOT EXISTS rpg_reward_sheet_xp_apply (
              operation_key     TEXT    NOT NULL,
              actor_id          TEXT    NOT NULL,
              amount            INTEGER NOT NULL,
              attribute_revision INTEGER NOT NULL,
              request_id        TEXT,
              PRIMARY KEY (operation_key, actor_id)
            );
            """);
    }

    public CharacterAttributeState? GetUniqueActorAttributes(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return null;
        var id = instanceId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            return ReadUniqueActorAttributesUnlocked(db, id);
        }
    }

    /// <summary>
    /// Read-or-seed: returns the actor's attribute state, seeding canonical defaults from its level
    /// when no row exists yet (pre-existing actors minted before the absolute model). Returns null
    /// only when the actor itself does not exist.
    /// </summary>
    public CharacterAttributeState? EnsureUniqueActorAttributes(
        string instanceId, CharacterAttributeRules rules)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return null;
        ArgumentNullException.ThrowIfNull(rules);
        var id = instanceId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var actor = ReadUniqueActorUnlocked(db, id);
            if (actor is null) return null;
            var existing = ReadUniqueActorAttributesUnlocked(db, id);
            if (existing is not null) return existing;
            var seeded = CharacterAttributeSheetEngine.Create(
                id, (int)Math.Max(1, actor.Level), rules);
            WriteUniqueActorAttributesUnlocked(db, seeded);
            return seeded;
        }
    }

    public void SaveUniqueActorAttributes(CharacterAttributeState state, string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (string.IsNullOrWhiteSpace(state.InstanceId))
            throw new ArgumentException("instanceId is required", nameof(state));
        lock (_gate)
        {
            using var db = OpenUnlocked();
            WriteUniqueActorAttributesUnlocked(db, state, requestId: requestId);
        }
    }

    /// <summary>Single write gate for allocating unspent points to one absolute attribute.</summary>
    public CharacterAttributeAllocationResult AllocateUniqueActorAttribute(
        string instanceId,
        string attributeId,
        int points,
        int? expectedRevision,
        CharacterAttributeRules rules,
        string? requestId = null)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            return CharacterAttributeAllocationResult.Refuse("not_found", "actor not found");
        ArgumentNullException.ThrowIfNull(rules);
        var id = instanceId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var actor = ReadUniqueActorUnlocked(db, id);
            if (actor is null)
                return CharacterAttributeAllocationResult.Refuse("not_found", "actor not found");
            var current = ReadUniqueActorAttributesUnlocked(db, id)
                ?? SeedUniqueActorAttributesUnlocked(db, id, (int)Math.Max(1, actor.Level), rules);
            var result = CharacterAttributeSheetEngine.Allocate(
                current, attributeId, points, expectedRevision, rules);
            if (!result.Accepted || result.State is null) return result;
            WriteUniqueActorAttributesUnlocked(db, result.State, requestId: requestId);
            return result;
        }
    }

    /// <summary>
    /// Called from actor mint/create paths so a fresh character already carries its canonical
    /// attribute row. No-op when the host has not configured the rules hub (Data-only tests).
    /// </summary>
    void TrySeedUniqueActorAttributesUnlocked(SqliteConnection db, string instanceId, int level)
    {
        if (!CharacterAttributeRulesHub.IsConfigured) return;
        var rules = CharacterAttributeRulesHub.Rules;
        if (ReadUniqueActorAttributesUnlocked(db, instanceId) is not null) return;
        var state = CharacterAttributeSheetEngine.Create(instanceId, Math.Max(1, level), rules);
        WriteUniqueActorAttributesUnlocked(db, state);
    }

    CharacterAttributeState SeedUniqueActorAttributesUnlocked(
        SqliteConnection db, string instanceId, int level, CharacterAttributeRules rules,
        SqliteTransaction? tx = null)
    {
        var state = CharacterAttributeSheetEngine.Create(instanceId, Math.Max(1, level), rules);
        WriteUniqueActorAttributesUnlocked(db, state, tx);
        return state;
    }

    static CharacterAttributeState? ReadUniqueActorAttributesUnlocked(
        SqliteConnection db, string instanceId, SqliteTransaction? tx = null)
    {
        using var cmd = db.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT instance_id, scores_json, unspent_points, hp_current, hp_max, revision
            FROM rpg_unique_actor_attributes
            WHERE instance_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", instanceId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        var scores = JsonSerializer.Deserialize<Dictionary<string, int>>(reader.GetString(1), Json)
            ?? new Dictionary<string, int>(StringComparer.Ordinal);
        return new CharacterAttributeState
        {
            InstanceId = reader.GetString(0),
            Scores = new Dictionary<string, int>(scores, StringComparer.Ordinal),
            UnspentPoints = reader.GetInt32(2),
            HpCurrent = reader.GetInt32(3),
            HpMax = reader.GetInt32(4),
            Revision = reader.GetInt32(5),
        };
    }

    void WriteUniqueActorAttributesUnlocked(
        SqliteConnection db, CharacterAttributeState state, SqliteTransaction? tx = null,
        string? requestId = null)
    {
        var now = FusionRpg.Core.Time.ServerClock.UtcNowDateTime.ToString("o");
        var scoresJson = JsonSerializer.Serialize(state.Scores, Json);
        using var cmd = db.CreateCommand();
        if (tx is not null) cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO rpg_unique_actor_attributes (
              instance_id, scores_json, unspent_points, hp_current, hp_max, revision, updated_utc)
            VALUES ($id, $scores, $unspent, $hp_cur, $hp_max, $revision, $utc)
            ON CONFLICT(instance_id) DO UPDATE SET
              scores_json = excluded.scores_json,
              unspent_points = excluded.unspent_points,
              hp_current = excluded.hp_current,
              hp_max = excluded.hp_max,
              revision = excluded.revision,
              updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$id", state.InstanceId);
        cmd.Parameters.AddWithValue("$scores", scoresJson);
        cmd.Parameters.AddWithValue("$unspent", state.UnspentPoints);
        cmd.Parameters.AddWithValue("$hp_cur", state.HpCurrent);
        cmd.Parameters.AddWithValue("$hp_max", state.HpMax);
        cmd.Parameters.AddWithValue("$revision", state.Revision);
        cmd.Parameters.AddWithValue("$utc", now);
        cmd.ExecuteNonQuery();
        using var history = db.CreateCommand();
        if (tx is not null) history.Transaction = tx;
        history.CommandText = """
            INSERT INTO rpg_unique_actor_attribute_history (
              instance_id, revision, scores_json, unspent_points, hp_current, hp_max, updated_utc, request_id)
            VALUES ($id, $revision, $scores, $unspent, $hp_cur, $hp_max, $utc, $request)
            ON CONFLICT(instance_id, revision) DO UPDATE SET
              scores_json = excluded.scores_json, unspent_points = excluded.unspent_points,
              hp_current = excluded.hp_current, hp_max = excluded.hp_max,
              updated_utc = excluded.updated_utc, request_id = excluded.request_id;
            """;
        history.Parameters.AddWithValue("$id", state.InstanceId);
        history.Parameters.AddWithValue("$revision", state.Revision);
        history.Parameters.AddWithValue("$scores", scoresJson);
        history.Parameters.AddWithValue("$unspent", state.UnspentPoints);
        history.Parameters.AddWithValue("$hp_cur", state.HpCurrent);
        history.Parameters.AddWithValue("$hp_max", state.HpMax);
        history.Parameters.AddWithValue("$utc", now);
        history.Parameters.AddWithValue("$request", (object?)requestId ?? DBNull.Value);
        history.ExecuteNonQuery();
    }

    public IReadOnlyList<CharacterSheetHistoryRow> ListUniqueActorAttributeHistory(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return Array.Empty<CharacterSheetHistoryRow>();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT revision, scores_json, unspent_points, hp_current, hp_max, request_id
                FROM rpg_unique_actor_attribute_history
                WHERE instance_id = $id ORDER BY revision ASC;
                """;
            cmd.Parameters.AddWithValue("$id", instanceId.Trim());
            var list = new List<CharacterSheetHistoryRow>();
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var scores = JsonSerializer.Deserialize<Dictionary<string, int>>(reader.GetString(1), Json)
                    ?? new Dictionary<string, int>(StringComparer.Ordinal);
                list.Add(new CharacterSheetHistoryRow(
                    reader.GetInt32(0),
                    new Dictionary<string, int>(scores, StringComparer.Ordinal),
                    reader.GetInt32(2), reader.GetInt32(3), reader.GetInt32(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5)));
            }
            return list;
        }
    }

    /// <summary>W11 T11.5c canonical sheet CAS mutation using structured changes.</summary>
    public CharacterSheetMutationResult ApplyUniqueActorSheetChanges(
        string instanceId, JsonArray changes, int? expectedRevision, CharacterAttributeRules rules,
        string? requestId = null)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
            return CharacterSheetMutationResult.Refuse("not_found", "actor not found");
        ArgumentNullException.ThrowIfNull(rules);
        var id = instanceId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var actor = ReadUniqueActorUnlocked(db, id);
            if (actor is null) return CharacterSheetMutationResult.Refuse("not_found", "actor not found");
            var current = ReadUniqueActorAttributesUnlocked(db, id)
                ?? SeedUniqueActorAttributesUnlocked(db, id, (int)Math.Max(1, actor.Level), rules);
            var result = CharacterSheetMutationCore.ApplyChanges(current, changes, expectedRevision, rules);
            if (!result.Accepted || result.State is null) return result;
            if (!ReferenceEquals(result.State, current)) WriteUniqueActorAttributesUnlocked(db, result.State, requestId: requestId);
            return result;
        }
    }

    public CharacterSheetBatchMutationResult ApplyUniqueActorSheetMutationBatch(
        IReadOnlyList<(string CharacterId, int? ExpectedRevision, JsonArray Changes)> batches,
        CharacterAttributeRules rules,
        string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        if (batches is null) return CharacterSheetBatchMutationResult.Refuse("invalid_request", "batches required");
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var tx = db.BeginTransaction();
            var states = new List<CharacterAttributeState>();
            foreach (var batch in batches)
            {
                var id = (batch.CharacterId ?? "").Trim();
                if (id.Length == 0) return CharacterSheetBatchMutationResult.Refuse("invalid_payload", "characterId is required");
                var actor = ReadUniqueActorUnlocked(db, id, tx);
                if (actor is null) return CharacterSheetBatchMutationResult.Refuse("character_not_found", $"character \"{id}\" not found");
                var current = ReadUniqueActorAttributesUnlocked(db, id, tx)
                    ?? SeedUniqueActorAttributesUnlocked(db, id, (int)Math.Max(1, actor.Level), rules, tx);
                var result = CharacterSheetMutationCore.ApplyChanges(current, batch.Changes, batch.ExpectedRevision, rules);
                if (!result.Accepted || result.State is null)
                    return CharacterSheetBatchMutationResult.Refuse(result.Code, result.Message);
                states.Add(result.State);
            }
            for (var i = 0; i < batches.Count; i++)
                WriteUniqueActorAttributesUnlocked(db, states[i], tx, requestId);
            tx.Commit();
            return CharacterSheetBatchMutationResult.Accept(
                batches.Select(b => b.CharacterId.Trim()).ToArray(), states);
        }
    }
}
