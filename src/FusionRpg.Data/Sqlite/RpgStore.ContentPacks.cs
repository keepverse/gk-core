using Microsoft.Data.Sqlite;
using FusionRpg.Core.Time;

namespace FusionRpg.Data;

/// <summary>
/// <c>content_pack</c> — which packs this save has already imported. The content imports run once per
/// save, so without this a pack added to the list later would be loaded and never reach the store.
/// </summary>
public sealed partial class RpgStore
{
    static void EnsureContentPackSchemaUnlocked(SqliteConnection db)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS content_pack (
              pack_id TEXT NOT NULL PRIMARY KEY,
              first_imported_utc TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();
    }

    /// <summary>The packs whose content this save has imported; empty for a save made before packs
    /// were recorded.</summary>
    public IReadOnlyList<string> ListImportedContentPacks()
    {
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT pack_id FROM content_pack ORDER BY pack_id;";
            using var r = cmd.ExecuteReader();
            var ids = new List<string>();
            while (r.Read()) ids.Add(r.GetString(0));
            return ids;
        }
    }

    public void RecordImportedContentPacks(IEnumerable<string> packIds)
    {
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var tx = db.BeginTransaction();
            foreach (var id in packIds)
            {
                using var cmd = db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText =
                    "INSERT OR IGNORE INTO content_pack (pack_id, first_imported_utc) VALUES ($id, $now);";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$now", ServerClock.UtcNowDateTime.ToString("O"));
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }
}
