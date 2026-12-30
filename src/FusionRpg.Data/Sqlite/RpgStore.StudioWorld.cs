using System.Text.Json;
using FusionRpg.Core.StudioWorld;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

public sealed partial class RpgStore
{
    void EnsureStudioWorldSchemaUnlocked(SqliteConnection db)
    {
        Exec(db, """
            CREATE TABLE IF NOT EXISTS rpg_studio_worlds (
              session_id  TEXT    NOT NULL PRIMARY KEY,
              revision    INTEGER NOT NULL,
              world_json  TEXT    NOT NULL
            );
            """);
    }

    public StudioWorldState? GetStudioWorld(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId)) return null;
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT world_json FROM rpg_studio_worlds WHERE session_id = $session;";
            cmd.Parameters.AddWithValue("$session", sessionId);
            var raw = cmd.ExecuteScalar() as string;
            return raw is null ? null : JsonSerializer.Deserialize<StudioWorldState>(raw, Json);
        }
    }

    public void SaveStudioWorld(StudioWorldState world)
    {
        ArgumentNullException.ThrowIfNull(world);
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO rpg_studio_worlds (session_id, revision, world_json)
                VALUES ($session, $revision, $json)
                ON CONFLICT(session_id) DO UPDATE SET
                  revision = excluded.revision,
                  world_json = excluded.world_json;
                """;
            cmd.Parameters.AddWithValue("$session", world.SessionId);
            cmd.Parameters.AddWithValue("$revision", world.Revision);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(world, Json));
            cmd.ExecuteNonQuery();
        }
    }
}
