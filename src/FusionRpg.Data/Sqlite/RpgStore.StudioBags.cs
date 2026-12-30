using System.Text.Json;
using FusionRpg.Core.StudioBag;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

public sealed partial class RpgStore
{
    void EnsureStudioBagSchemaUnlocked(SqliteConnection db)
    {
        Exec(db, """
            CREATE TABLE IF NOT EXISTS rpg_studio_bags (
              session_id  TEXT    NOT NULL,
              actor_id    TEXT    NOT NULL,
              revision    INTEGER NOT NULL,
              items_json  TEXT    NOT NULL,
              PRIMARY KEY (session_id, actor_id)
            );
            """);
    }

    public StudioBagState? GetStudioBag(string sessionId, string actorId)
    {
        if (string.IsNullOrWhiteSpace(sessionId) || string.IsNullOrWhiteSpace(actorId))
            return null;
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                SELECT session_id, actor_id, revision, items_json
                FROM rpg_studio_bags
                WHERE session_id = $session AND actor_id = $actor;
                """;
            cmd.Parameters.AddWithValue("$session", sessionId);
            cmd.Parameters.AddWithValue("$actor", actorId);
            using var reader = cmd.ExecuteReader();
            if (!reader.Read()) return null;
            var items = JsonSerializer.Deserialize<List<StudioBagItem>>(reader.GetString(3), Json)
                ?? new List<StudioBagItem>();
            return new StudioBagState
            {
                SessionId = reader.GetString(0),
                ActorId = reader.GetString(1),
                Revision = reader.GetInt32(2),
                Items = items,
            };
        }
    }

    public void SaveStudioBag(StudioBagState bag)
    {
        ArgumentNullException.ThrowIfNull(bag);
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = """
                INSERT INTO rpg_studio_bags (session_id, actor_id, revision, items_json)
                VALUES ($session, $actor, $revision, $items)
                ON CONFLICT(session_id, actor_id) DO UPDATE SET
                  revision = excluded.revision,
                  items_json = excluded.items_json;
                """;
            cmd.Parameters.AddWithValue("$session", bag.SessionId);
            cmd.Parameters.AddWithValue("$actor", bag.ActorId);
            cmd.Parameters.AddWithValue("$revision", bag.Revision);
            cmd.Parameters.AddWithValue("$items", JsonSerializer.Serialize(bag.Items, Json));
            cmd.ExecuteNonQuery();
        }
    }

    public void EnsureStudioBag(string sessionId, string actorId)
    {
        if (GetStudioBag(sessionId, actorId) is not null) return;
        SaveStudioBag(StudioBagEngine.Empty(sessionId, actorId));
    }
}
