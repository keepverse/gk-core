using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

/// <summary>Q3 (owner decision 2026-12-30): one Studio chat session binds to one unified UniqueActor.
/// Keepverse owns this table so cross-session access is refused server-side; Studio keeps only its
/// session binding ref. The actor id is the resolved UniqueActor instanceId (no second actor table).</summary>
public sealed partial class RpgStore
{
    void EnsureStudioSessionActorSchemaUnlocked(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS rpg_studio_session_actor (
              session_id  TEXT PRIMARY KEY,
              actor_id    TEXT NOT NULL,
              created_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>The actor bound to <paramref name="sessionId"/>, or null when the session is unbound.</summary>
    public string? GetStudioSessionActor(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return null;
        var id = sessionId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT actor_id FROM rpg_studio_session_actor WHERE session_id = $s;";
            cmd.Parameters.AddWithValue("$s", id);
            var value = cmd.ExecuteScalar();
            return value is null or DBNull ? null : Convert.ToString(value);
        }
    }

    /// <summary>Session ids currently bound to one actor (AE-3.8 context labels).</summary>
    public IReadOnlyList<string> ListStudioSessionIdsForActor(string actorId)
    {
        if (string.IsNullOrWhiteSpace(actorId)) return Array.Empty<string>();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT session_id FROM rpg_studio_session_actor WHERE actor_id = $a ORDER BY session_id;";
            cmd.Parameters.AddWithValue("$a", actorId.Trim());
            var list = new List<string>();
            using var r = cmd.ExecuteReader();
            while (r.Read()) list.Add(r.GetString(0));
            return list;
        }
    }

    /// <summary>Bind (or re-bind) a Studio session to an existing UniqueActor. Refuses a missing actor.</summary>
    public bool BindStudioSessionActor(string sessionId, string actorId, string? utc = null)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(actorId)) return false;
        var sid = sessionId.Trim();
        var aid = actorId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            if (ReadUniqueActorUnlocked(db, aid) is null) return false;
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO rpg_studio_session_actor (session_id, actor_id, created_utc)
                VALUES ($s, $a, $u)
                ON CONFLICT(session_id) DO UPDATE SET actor_id = excluded.actor_id, created_utc = excluded.created_utc;
                """;
            cmd.Parameters.AddWithValue("$s", sid);
            cmd.Parameters.AddWithValue("$a", aid);
            cmd.Parameters.AddWithValue("$u", utc ?? FusionRpg.Core.Time.ServerClock.UtcNowDateTime.ToString("o"));
            cmd.ExecuteNonQuery();
            return true;
        }
    }
}
