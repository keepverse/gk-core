using System.Text.Json;
using FusionRpg.Contracts;
using FusionRpg.Core.Characters;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

public sealed record StudioSheetMigrationReport(
    bool DryRun,
    bool LegacyTablePresent,
    int LegacyRows,
    int Migrated,
    int MigratedUnbound,
    int SkippedAlreadyBound,
    int RemovedLegacyRows,
    int RemappedBags,
    int DeletedBags,
    IReadOnlyList<string> Errors);

/// <summary>AE-5.4 / CP5-P1-1 — one-off migration of legacy `rpg_studio_sheets` rows into
/// unified UniqueActors + canonical attribute rows + `rpg_studio_session_actor` bindings,
/// remapping session bags to unified actor ids. The legacy table is keyed (session_id, actor_id)
/// while the unified binding table holds ONE actor per session: the first legacy row (preferring
/// `pc:{session}`) binds to the session, additional named actors in the same session are migrated
/// as unbound unified actors so no score/level/XP/HP/bag data is destroyed. Pre-bound sessions are
/// skipped (binding untouched) but their legacy row and old-actor bag are cleaned up/remapped so
/// no orphan remains. Dry-run performs the same branch decisions/counts without writing.
/// Idempotent; no legacy sheet is created or written by any current path.</summary>
public sealed partial class RpgStore
{
    public StudioSheetMigrationReport MigrateLegacyStudioSheets(bool dryRun)
    {
        var errors = new List<string>();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var tablePresent = TableExistsUnlocked(db, "rpg_studio_sheets");
            if (!tablePresent)
                return new StudioSheetMigrationReport(dryRun, false, 0, 0, 0, 0, 0, 0, 0, errors);
            if (!CharacterAttributeRulesHub.IsConfigured)
            {
                errors.Add("character attribute rules are not configured");
                return new StudioSheetMigrationReport(dryRun, true, 0, 0, 0, 0, 0, 0, 0, errors);
            }
            var rules = CharacterAttributeRulesHub.Rules;

            var legacyRows = new List<LegacyRow>();
            using (var cmd = db.CreateCommand())
            {
                cmd.CommandText = """
                    SELECT session_id, actor_id, display_name, kind, level, xp, unspent_points,
                           hp_current, revision, scores_json
                    FROM rpg_studio_sheets ORDER BY session_id, actor_id;
                    """;
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    legacyRows.Add(new LegacyRow(
                        r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3),
                        r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetString(9)));
                }
            }

            var preBound = new Dictionary<string, string>(StringComparer.Ordinal);
            using (var bind = db.CreateCommand())
            {
                bind.CommandText = "SELECT session_id, actor_id FROM rpg_studio_session_actor;";
                using var r = bind.ExecuteReader();
                while (r.Read()) preBound[r.GetString(0)] = r.GetString(1);
            }

            int migrated = 0, migratedUnbound = 0, skipped = 0, removed = 0, remappedBags = 0, deletedBags = 0;
            var playerId = GetCurrentPlayerId();
            var now = FusionRpg.Core.Time.ServerClock.UtcNowDateTime.ToString("o");
            var groups = legacyRows.GroupBy(row => row.SessionId, StringComparer.Ordinal)
                .OrderBy(g => g.Key, StringComparer.Ordinal)
                .ToList();
            foreach (var group in groups)
            {
                var sessionId = group.Key;
                // Primary row: the session's conventional pc actor first, then stable actor_id order.
                var rows = group.OrderBy(row => row.ActorId == $"pc:{sessionId}" ? 0 : 1)
                    .ThenBy(row => row.ActorId, StringComparer.Ordinal)
                    .ToList();
                var preBoundActor = preBound.TryGetValue(sessionId, out var boundActor) ? boundActor : null;
                var boundBagState = preBoundActor is not null && BagExistsUnlocked(db, sessionId, preBoundActor);
                var primaryAssigned = false;
                foreach (var row in rows)
                {
                    if (sessionId.Length == 0 || row.ActorId.Length == 0 || row.DisplayName.Trim().Length == 0)
                    {
                        errors.Add($"legacy row {sessionId}/{row.ActorId}: missing session, actor or displayName");
                        continue;
                    }
                    if (row.Level < 1)
                    {
                        errors.Add($"{sessionId}/{row.ActorId}: level {row.Level} is invalid");
                        continue;
                    }
                    Dictionary<string, int>? scores;
                    try { scores = JsonSerializer.Deserialize<Dictionary<string, int>>(row.ScoresJson, Json); }
                    catch { scores = null; }
                    if (scores is null || CharacterAttributeIds.All.Any(id => !scores.ContainsKey(id)))
                    {
                        errors.Add($"{sessionId}/{row.ActorId}: scores_json must list the twelve absolute ids");
                        continue;
                    }
                    if (scores.Values.Any(v => v < 1))
                    {
                        errors.Add($"{sessionId}/{row.ActorId}: scores must be >= 1");
                        continue;
                    }
                    if (row.UnspentPoints < 0 || row.HpCurrent < 0)
                    {
                        errors.Add($"{sessionId}/{row.ActorId}: negative unspent/hp is invalid");
                        continue;
                    }

                    if (preBoundActor is not null)
                    {
                        // Already bound: keep the binding; remove legacy row and remap/delete old bag
                        // so no legacy actor-id bag leaks.
                        skipped++;
                        var oldBagExists = BagExistsUnlocked(db, sessionId, row.ActorId);
                        var boundBagExists = boundBagState;
                        if (oldBagExists)
                        {
                            if (!boundBagExists)
                            {
                                remappedBags++;
                                boundBagState = true;
                            }
                            else deletedBags++;
                        }
                        using (var cleanup = db.CreateCommand())
                        {
                            cleanup.CommandText = "DELETE FROM rpg_studio_sheets WHERE session_id = $s AND actor_id = $a;";
                            cleanup.Parameters.AddWithValue("$s", sessionId);
                            cleanup.Parameters.AddWithValue("$a", row.ActorId);
                            if (dryRun) removed++;
                            else removed += cleanup.ExecuteNonQuery();
                        }
                        if (!dryRun && oldBagExists)
                        {
                            if (!boundBagExists)
                            {
                                using var remap = db.CreateCommand();
                                remap.CommandText = "UPDATE rpg_studio_bags SET actor_id = $new WHERE session_id = $s AND actor_id = $old;";
                                remap.Parameters.AddWithValue("$new", preBoundActor);
                                remap.Parameters.AddWithValue("$s", sessionId);
                                remap.Parameters.AddWithValue("$old", row.ActorId);
                                remap.ExecuteNonQuery();
                            }
                            else
                            {
                                using var drop = db.CreateCommand();
                                drop.CommandText = "DELETE FROM rpg_studio_bags WHERE session_id = $s AND actor_id = $a;";
                                drop.Parameters.AddWithValue("$s", sessionId);
                                drop.Parameters.AddWithValue("$a", row.ActorId);
                                drop.ExecuteNonQuery();
                            }
                        }
                        continue;
                    }

                    // Unbound session: every valid legacy row is preserved as a unified actor. The
                    // first row binds to the session; additional named actors migrate unbound.
                    var bindsSession = !primaryAssigned;
                    primaryAssigned = true;
                    var oldBagExistsForRow = BagExistsUnlocked(db, sessionId, row.ActorId);
                    if (dryRun)
                    {
                        migrated++;
                        if (!bindsSession) migratedUnbound++;
                        removed++;
                        if (oldBagExistsForRow) remappedBags++;
                        continue;
                    }

                    var newActorId = Guid.NewGuid().ToString("N");
                    var hpMax = rules.MaxHp(scores["Vigor"]);
                    using var tx = db.BeginTransaction();
                    using (var insertActor = db.CreateCommand())
                    {
                        insertActor.Transaction = tx;
                        insertActor.CommandText = """
                            INSERT INTO rpg_unique_actors(
                              instance_id, player_id, empire_id, display_name, side, type_id, phase, level, xp,
                              match_key, last_ptr, deploy_correlation_id, debug_seeded, revision, created_utc, updated_utc)
                            VALUES($id, $pid, $emp, $name, 'plant', 0, $phase, $lvl, $xp,
                                   NULL, NULL, NULL, 0, 0, $now, $now);
                            """;
                        insertActor.Parameters.AddWithValue("$id", newActorId);
                        insertActor.Parameters.AddWithValue("$pid", playerId);
                        insertActor.Parameters.AddWithValue("$emp", (object?)HumanEmpireOfOrNull(db, playerId)?.Value ?? DBNull.Value);
                        insertActor.Parameters.AddWithValue("$name", row.DisplayName.Trim());
                        insertActor.Parameters.AddWithValue("$phase", UniqueActorPhases.Roster);
                        insertActor.Parameters.AddWithValue("$lvl", row.Level);
                        insertActor.Parameters.AddWithValue("$xp", row.Xp);
                        insertActor.Parameters.AddWithValue("$now", now);
                        insertActor.ExecuteNonQuery();
                    }
                    var state = new CharacterAttributeState
                    {
                        InstanceId = newActorId,
                        Scores = new Dictionary<string, int>(scores, StringComparer.Ordinal),
                        UnspentPoints = row.UnspentPoints,
                        HpCurrent = row.HpCurrent,
                        HpMax = hpMax,
                        Revision = Math.Max(1, row.Revision),
                    };
                    WriteUniqueActorAttributesUnlocked(db, state, tx);

                    if (bindsSession)
                    {
                        using var bindInsert = db.CreateCommand();
                        bindInsert.Transaction = tx;
                        bindInsert.CommandText = """
                            INSERT INTO rpg_studio_session_actor (session_id, actor_id, created_utc)
                            VALUES ($s, $a, $now);
                            """;
                        bindInsert.Parameters.AddWithValue("$s", sessionId);
                        bindInsert.Parameters.AddWithValue("$a", newActorId);
                        bindInsert.Parameters.AddWithValue("$now", now);
                        bindInsert.ExecuteNonQuery();
                    }
                    if (oldBagExistsForRow)
                    {
                        using var remap = db.CreateCommand();
                        remap.Transaction = tx;
                        remap.CommandText = "UPDATE rpg_studio_bags SET actor_id = $new WHERE session_id = $s AND actor_id = $old;";
                        remap.Parameters.AddWithValue("$new", newActorId);
                        remap.Parameters.AddWithValue("$s", sessionId);
                        remap.Parameters.AddWithValue("$old", row.ActorId);
                        remap.ExecuteNonQuery();
                        remappedBags++;
                    }
                    using (var ensureBag = db.CreateCommand())
                    {
                        ensureBag.Transaction = tx;
                        ensureBag.CommandText = """
                            INSERT OR IGNORE INTO rpg_studio_bags (session_id, actor_id, revision, items_json)
                            VALUES ($s, $a, 1, '[]');
                            """;
                        ensureBag.Parameters.AddWithValue("$s", sessionId);
                        ensureBag.Parameters.AddWithValue("$a", newActorId);
                        ensureBag.ExecuteNonQuery();
                    }
                    using (var deleteOld = db.CreateCommand())
                    {
                        deleteOld.Transaction = tx;
                        deleteOld.CommandText = "DELETE FROM rpg_studio_sheets WHERE session_id = $s AND actor_id = $a;";
                        deleteOld.Parameters.AddWithValue("$s", sessionId);
                        deleteOld.Parameters.AddWithValue("$a", row.ActorId);
                        removed += deleteOld.ExecuteNonQuery();
                    }
                    tx.Commit();
                    migrated++;
                    if (!bindsSession) migratedUnbound++;
                }
            }
            return new StudioSheetMigrationReport(
                dryRun, true, legacyRows.Count, migrated, migratedUnbound, skipped,
                removed, remappedBags, deletedBags, errors);
        }
    }

    sealed record LegacyRow(
        string SessionId, string ActorId, string DisplayName, string Kind,
        int Level, int Xp, int UnspentPoints, int HpCurrent, int Revision, string ScoresJson);

    static bool TableExistsUnlocked(SqliteConnection db, string name)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = $name;";
        cmd.Parameters.AddWithValue("$name", name);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }

    static bool BagExistsUnlocked(SqliteConnection db, string sessionId, string actorId)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM rpg_studio_bags WHERE session_id = $s AND actor_id = $a;";
        cmd.Parameters.AddWithValue("$s", sessionId);
        cmd.Parameters.AddWithValue("$a", actorId);
        return Convert.ToInt64(cmd.ExecuteScalar()) > 0;
    }
}
