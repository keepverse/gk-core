using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

/// <summary>Q2 / AE-2B.2: durable actor-owned active aura set. Keyed by UniqueActor instanceId (never
/// playerId), ordered activation (oldest first = FIFO eviction order), with a per-actor revision for
/// optimistic concurrency across reopen/restart.</summary>
public sealed record UniqueActorAuraState(
    string InstanceId,
    IReadOnlyList<string> ActiveAuraIds,
    long Revision);

public sealed record UniqueActorAuraSaveResult(
    bool Ok,
    string? Reason,
    UniqueActorAuraState? State)
{
    public static UniqueActorAuraSaveResult Accept(UniqueActorAuraState state) => new(true, null, state);
    public static UniqueActorAuraSaveResult Refuse(string reason) => new(false, reason, null);
}

public sealed partial class RpgStore
{
    void EnsureUniqueActorAuraSchemaUnlocked(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS rpg_unique_actor_auras (
              instance_id           TEXT    PRIMARY KEY,
              active_aura_ids_json  TEXT    NOT NULL,
              revision              INTEGER NOT NULL,
              updated_utc           TEXT    NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>The actor's persisted aura state (revision 0 + empty when no row yet); null when the
    /// actor itself does not exist.</summary>
    public UniqueActorAuraState? GetUniqueActorAuraState(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return null;
        var id = instanceId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            if (ReadUniqueActorUnlocked(db, id) is null) return null;
            return ReadUniqueActorAuraStateUnlocked(db, id)
                ?? new UniqueActorAuraState(id, Array.Empty<string>(), 0);
        }
    }

    /// <summary>Persist the actor's ordered active aura ids. Validates the actor exists, ids are
    /// non-empty/distinct, and (when supplied) expectedRevision equals the stored revision; a stale
    /// revision is refused, never silently overwritten.</summary>
    public UniqueActorAuraSaveResult SaveUniqueActorAuraState(
        string instanceId, IReadOnlyList<string> activeAuraIds, long? expectedRevision = null)
    {
        if (string.IsNullOrWhiteSpace(instanceId)) return UniqueActorAuraSaveResult.Refuse("not_found");
        if (activeAuraIds is null) return UniqueActorAuraSaveResult.Refuse("invalid_aura_ids");
        var ids = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in activeAuraIds)
        {
            if (string.IsNullOrWhiteSpace(raw)) return UniqueActorAuraSaveResult.Refuse("invalid_aura_ids");
            var auraId = raw.Trim();
            if (!seen.Add(auraId)) return UniqueActorAuraSaveResult.Refuse("duplicate_aura_id");
            ids.Add(auraId);
        }

        var id = instanceId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            if (ReadUniqueActorUnlocked(db, id) is null) return UniqueActorAuraSaveResult.Refuse("not_found");
            var existing = ReadUniqueActorAuraStateUnlocked(db, id);
            var currentRevision = existing?.Revision ?? 0;
            if (expectedRevision is long expected && expected != currentRevision)
                return UniqueActorAuraSaveResult.Refuse("stale_revision");
            var next = new UniqueActorAuraState(id, ids, currentRevision + 1);
            WriteUniqueActorAuraStateUnlocked(db, next);
            return UniqueActorAuraSaveResult.Accept(next);
        }
    }

    /// <summary>Migration/cleanup (AE-2B.2): withdraw every legacy player-scope aura binding
    /// (owner_kind = player, source = aura). Auras are actor-owned now; leaves no player-scope
    /// delivery behind. Returns how many bindings were withdrawn.</summary>
    public int WithdrawLegacyPlayerAuraBindings()
    {
        List<string> ids;
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT binding_id FROM effect_binding
                WHERE owner_kind = 'player' AND source = 'aura';
                """;
            ids = new List<string>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) ids.Add(r.GetString(0));
        }
        var count = 0;
        foreach (var bindingId in ids)
            if (Withdraw(bindingId)) count++;
        return count;
    }

    static UniqueActorAuraState? ReadUniqueActorAuraStateUnlocked(SqliteConnection db, string instanceId)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            SELECT active_aura_ids_json, revision
            FROM rpg_unique_actor_auras
            WHERE instance_id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", instanceId);
        using var reader = cmd.ExecuteReader();
        if (!reader.Read()) return null;
        var ids = JsonSerializer.Deserialize<List<string>>(reader.GetString(0), Json)
            ?? new List<string>();
        return new UniqueActorAuraState(instanceId, ids, reader.GetInt64(1));
    }

    static void WriteUniqueActorAuraStateUnlocked(SqliteConnection db, UniqueActorAuraState state)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            INSERT INTO rpg_unique_actor_auras (instance_id, active_aura_ids_json, revision, updated_utc)
            VALUES ($id, $ids, $rev, $utc)
            ON CONFLICT(instance_id) DO UPDATE SET
              active_aura_ids_json = excluded.active_aura_ids_json,
              revision = excluded.revision,
              updated_utc = excluded.updated_utc;
            """;
        cmd.Parameters.AddWithValue("$id", state.InstanceId);
        cmd.Parameters.AddWithValue("$ids", JsonSerializer.Serialize(state.ActiveAuraIds, Json));
        cmd.Parameters.AddWithValue("$rev", state.Revision);
        cmd.Parameters.AddWithValue("$utc", FusionRpg.Core.Time.ServerClock.UtcNowDateTime.ToString("o"));
        cmd.ExecuteNonQuery();
    }
}
