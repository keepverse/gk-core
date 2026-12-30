using FusionRpg.Contracts;
using System.Text.Json;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Items;
using FusionRpg.Core.Power;
using FusionRpg.Core.Time;
using Microsoft.Data.Sqlite;

namespace FusionRpg.Data;

public sealed record CharacterCreationOutcome(
    bool Ok,
    string? RefusalCode,
    string? RefusalMessage,
    bool Replayed,
    UniqueActorDto? Actor,
    CharacterAttributeState? Attributes);

public sealed partial class RpgStore
{
    void EnsureCharacterCreationSchemaUnlocked(SqliteConnection db)
    {
        Exec(db, """
            CREATE TABLE IF NOT EXISTS rpg_character_create_requests (
              request_id  TEXT NOT NULL PRIMARY KEY,
              actor_id    TEXT NOT NULL,
              created_utc TEXT NOT NULL
            );
            """);
    }

    /// <summary>
    /// AE-4.1 — one creation owner for unified characters. Creates the UniqueActor row, canonical
    /// twelve-attribute state (preset allocation applied against the creation/level budget), optional
    /// starting equipment bindings and action grants in one idempotent operation. A repeated
    /// <paramref name="requestId"/> returns the original actor + current state (replayed = true)
    /// and never creates a second actor.
    /// </summary>
    public CharacterCreationOutcome CreateUnifiedCharacter(
        long playerId, CharacterCreationPlan plan, string? requestId)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!CharacterAttributeRulesHub.IsConfigured)
            return new(false, "rules_unavailable", "character attribute rules are not configured", false, null, null);
        var rules = CharacterAttributeRulesHub.Rules;
        var reqId = string.IsNullOrWhiteSpace(requestId) ? null : requestId.Trim();
        var scopedReqId = reqId is null ? null : $"{playerId}:{reqId}";

        lock (_gate)
        {
            using var db = OpenUnlocked();
            if (GetPlayerUnlocked(db, playerId) is null)
                return new(false, "player_not_found", $"player {playerId} not found", false, null, null);

            if (scopedReqId is not null)
            {
                using var lookup = db.CreateCommand();
                lookup.CommandText = "SELECT actor_id FROM rpg_character_create_requests WHERE request_id = $rid;";
                lookup.Parameters.AddWithValue("$rid", scopedReqId);
                if (lookup.ExecuteScalar() is string existingActorId)
                {
                    var existing = ReadUniqueActorUnlocked(db, existingActorId);
                    var existingAttrs = existing is null ? null : ReadUniqueActorAttributesUnlocked(db, existingActorId);
                    return existing is null
                        ? new(false, "idempotency_actor_missing", "idempotent request points at a missing actor", true, null, null)
                        : new(true, null, null, true, existing, existingAttrs);
                }
            }

            // Validate starting gear and actions BEFORE writing the actor so a bad preset cannot
            // leave a half-created character.
            foreach (var gear in plan.Equipment)
            {
                if (!ItemRoles.TryParse(gear.Role, out _))
                    return new(false, "unknown_equipment_role", $"unknown equipment role '{gear.Role}'", false, null, null);
                if (GetContainer(gear.ContainerId) is null)
                    return new(false, "starting_equipment_missing", $"starting equipment container '{gear.ContainerId}' not found", false, null, null);
            }
            foreach (var actionId in plan.Actions)
            {
                var action = GetActionUnlocked(db, actionId);
                if (action is null || action.Kind != ActionKind.Skill)
                    return new(false, "starting_action_missing", $"starting action '{actionId}' not found or not a skill", false, null, null);
            }

            var now = ServerClock.UtcNowDateTime.ToString("o");
            var actorId = Guid.NewGuid().ToString("N");
            using (var tx = db.BeginTransaction())
            {
                using (var cmd = db.CreateCommand())
                {
                    cmd.Transaction = tx;
                    cmd.CommandText = """
                        INSERT INTO rpg_unique_actors(
                          instance_id, player_id, empire_id, display_name, side, type_id, phase, level, xp,
                          match_key, last_ptr, deploy_correlation_id, debug_seeded, revision, created_utc, updated_utc)
                        VALUES($id, $pid, $emp, $name, $side, $type, $phase, $lvl, $xp,
                               NULL, NULL, NULL, 0, 0, $now, $now);
                        """;
                    cmd.Parameters.AddWithValue("$id", actorId);
                    cmd.Parameters.AddWithValue("$pid", playerId);
                    cmd.Parameters.AddWithValue("$emp", (object?)HumanEmpireOfOrNull(db, playerId)?.Value ?? DBNull.Value);
                    cmd.Parameters.AddWithValue("$name", plan.DisplayName);
                    cmd.Parameters.AddWithValue("$side", plan.Side);
                    cmd.Parameters.AddWithValue("$type", plan.TypeId);
                    cmd.Parameters.AddWithValue("$phase", UniqueActorPhases.Roster);
                    cmd.Parameters.AddWithValue("$lvl", plan.StartingLevel);
                    cmd.Parameters.AddWithValue("$xp", plan.StartingXp);
                    cmd.Parameters.AddWithValue("$now", now);
                    cmd.ExecuteNonQuery();
                }

                var state = CharacterAttributeSheetEngine.Create(actorId, plan.StartingLevel, rules);
                foreach (var pair in plan.Allocation.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (pair.Value <= 0) continue;
                    var alloc = CharacterAttributeSheetEngine.Allocate(
                        state, pair.Key, pair.Value, expectedRevision: null, rules);
                    if (!alloc.Accepted || alloc.State is null)
                    {
                        tx.Rollback();
                        return new(false, alloc.Code,
                            alloc.Message, false, null, null);
                    }
                    state = alloc.State;
                }
                WriteUniqueActorAttributesUnlocked(db, state, tx);

                if (scopedReqId is not null)
                {
                    using var req = db.CreateCommand();
                    req.Transaction = tx;
                    req.CommandText = """
                        INSERT INTO rpg_character_create_requests(request_id, actor_id, created_utc)
                        VALUES($rid, $aid, $now);
                        """;
                    req.Parameters.AddWithValue("$rid", scopedReqId);
                    req.Parameters.AddWithValue("$aid", actorId);
                    req.Parameters.AddWithValue("$now", now);
                    req.ExecuteNonQuery();
                }
                tx.Commit();

                // Starting equipment binds through the canonical equip owner, and starting actions
                // grant through the canonical action-grant table — no parallel store.
                foreach (var gear in plan.Equipment)
                {
                    ItemRoles.TryParse(gear.Role, out var role);
                    var container = GetContainer(gear.ContainerId)!;
                    var owner = new OwnerScope(OwnerKind.UniqueActor, actorId);
                    var produce = ProduceAndBind(
                        container, _ => Array.Empty<string>(), rollSeed: 0, thetaContent: 40,
                        PowerTuningHub.Tuning, owner, ItemRoles.Id(role), priority: 0,
                        source: AtomBindingSources.UniqueEquip, out var instanceId, out _,
                        origin: InstanceOrigin.Grant);
                    if (!produce.IsOk || string.IsNullOrEmpty(instanceId))
                        return new(false, "starting_equipment_failed", $"could not produce '{gear.ContainerId}' for role '{gear.Role}'", false, ReadUniqueActorUnlocked(db, actorId), state);
                    using var assign = db.CreateCommand();
                    assign.CommandText = """
                        INSERT INTO rpg_item_assignment (specimen_id, role, ref_kind, ref_id, assigned_utc)
                        VALUES ($sid, $role, $rk, $rid, $utc)
                        ON CONFLICT(specimen_id, role) DO UPDATE SET
                          ref_kind = excluded.ref_kind, ref_id = excluded.ref_id, assigned_utc = excluded.assigned_utc;
                        """;
                    assign.Parameters.AddWithValue("$sid", actorId);
                    assign.Parameters.AddWithValue("$role", ItemRoles.Id(role));
                    assign.Parameters.AddWithValue("$rk", "rolled");
                    assign.Parameters.AddWithValue("$rid", instanceId);
                    assign.Parameters.AddWithValue("$utc", now);
                    assign.ExecuteNonQuery();
                }
                foreach (var actionId in plan.Actions)
                {
                    var grant = new ActionGrantRow(
                        OwnerKind.UniqueActor, actorId, actionId, Source: "character.create", GrantRole: "creation");
                    var grantResult = UpsertGrant(grant, grantId: $"create:{actorId}:{actionId}");
                    if (!grantResult.IsOk)
                        return new(false, "starting_action_failed", $"could not grant starting action '{actionId}'", false, ReadUniqueActorUnlocked(db, actorId), state);
                }

                return new(true, null, null, false, ReadUniqueActorUnlocked(db, actorId), state);
            }
        }
    }
}

public sealed partial class RpgStore
{
    /// <summary>AE-4.3/AE-4.4: a Studio session's actor is ensured when the Character tab first opens
    /// (default display name). If an explicit create arrives for that same session before any
    /// progression/equipment/action write, apply its display name to that fresh actor instead of
    /// leaving an unnamed auto-created row. Once written, the actor is no longer fresh and the
    /// rename is refused (existing character is kept).</summary>
    public bool TryNameFreshStudioActor(string actorId, string displayName)
    {
        if (string.IsNullOrWhiteSpace(actorId) || string.IsNullOrWhiteSpace(displayName)) return false;
        if (!CharacterAttributeRulesHub.IsConfigured) return false;
        var rules = CharacterAttributeRulesHub.Rules;
        var name = displayName.Trim();
        if (name.Length == 0 || name.Length > 80) return false;
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var actor = ReadUniqueActorUnlocked(db, actorId);
            if (actor is null) return false;
            if (actor.Level > 1 || actor.Xp != 0 || actor.Phase != UniqueActorPhases.Roster) return false;
            var attrs = ReadUniqueActorAttributesUnlocked(db, actorId);
            if (attrs is null || attrs.Revision != 1) return false;
            if (attrs.UnspentPoints != rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, (int)actor.Level - 1)) return false;
            if (attrs.Scores.Values.Any(v => v != rules.BaseScore)) return false;
            using (var assigns = db.CreateCommand())
            {
                assigns.CommandText = "SELECT COUNT(1) FROM rpg_item_assignment WHERE specimen_id = $id;";
                assigns.Parameters.AddWithValue("$id", actorId);
                if (Convert.ToInt64(assigns.ExecuteScalar()) > 0) return false;
            }
            using (var grants = db.CreateCommand())
            {
                grants.CommandText = "SELECT COUNT(1) FROM rpg_action_grant WHERE owner_kind = 'UniqueActor' AND owner_key = $id;";
                grants.Parameters.AddWithValue("$id", actorId);
                if (Convert.ToInt64(grants.ExecuteScalar()) > 0) return false;
            }
            using var cmd = db.CreateCommand();
            cmd.CommandText = "UPDATE rpg_unique_actors SET display_name = $name, updated_utc = $now WHERE instance_id = $id;";
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$now", ServerClock.UtcNowDateTime.ToString("o"));
            cmd.Parameters.AddWithValue("$id", actorId);
            return cmd.ExecuteNonQuery() > 0;
        }
    }
}


public sealed partial class RpgStore
{
    /// <summary>Delete a session actor that is still pristine because an explicit preset create
    /// replaced it. Refuses any actor with progression/equipment/action writes or another binding.</summary>
    public bool TryDeleteFreshStudioActor(string actorId)
    {
        if (string.IsNullOrWhiteSpace(actorId) || !CharacterAttributeRulesHub.IsConfigured) return false;
        var rules = CharacterAttributeRulesHub.Rules;
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var actor = ReadUniqueActorUnlocked(db, actorId);
            if (actor is null) return false;
            if (actor.Level > 1 || actor.Xp != 0 || actor.Phase != UniqueActorPhases.Roster) return false;
            var attrs = ReadUniqueActorAttributesUnlocked(db, actorId);
            if (attrs is null || attrs.Revision != 1) return false;
            if (attrs.UnspentPoints != rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, (int)actor.Level - 1)) return false;
            if (attrs.Scores.Values.Any(v => v != rules.BaseScore)) return false;
            using (var assigns = db.CreateCommand())
            {
                assigns.CommandText = "SELECT COUNT(1) FROM rpg_item_assignment WHERE specimen_id = $id;";
                assigns.Parameters.AddWithValue("$id", actorId);
                if (Convert.ToInt64(assigns.ExecuteScalar()) > 0) return false;
            }
            using (var grants = db.CreateCommand())
            {
                grants.CommandText = "SELECT COUNT(1) FROM rpg_action_grant WHERE owner_key = $id;";
                grants.Parameters.AddWithValue("$id", actorId);
                if (Convert.ToInt64(grants.ExecuteScalar()) > 0) return false;
            }
            using (var sessions = db.CreateCommand())
            {
                sessions.CommandText = "SELECT COUNT(1) FROM rpg_studio_session_actor WHERE actor_id = $id;";
                sessions.Parameters.AddWithValue("$id", actorId);
                if (Convert.ToInt64(sessions.ExecuteScalar()) > 1) return false;
            }
            using (var bags = db.CreateCommand())
            {
                bags.CommandText = "SELECT COUNT(1) FROM rpg_studio_bags WHERE actor_id = $id AND items_json <> '[]';";
                bags.Parameters.AddWithValue("$id", actorId);
                if (Convert.ToInt64(bags.ExecuteScalar()) > 0) return false;
            }
            using var tx = db.BeginTransaction();
            foreach (var sql in new[]
            {
                "DELETE FROM rpg_character_create_requests WHERE actor_id = $id;",
                "DELETE FROM rpg_unique_actor_attributes WHERE instance_id = $id;",
                "DELETE FROM rpg_studio_bags WHERE actor_id = $id;",
                "DELETE FROM rpg_unique_actors WHERE instance_id = $id;",
            })
            {
                using var cmd = db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = sql;
                cmd.Parameters.AddWithValue("$id", actorId);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
            return true;
        }
    }
}


public sealed partial class RpgStore
{
    public string? GetCharacterCreateRequestActor(long playerId, string? requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId)) return null;
        lock (_gate)
        {
            using var db = OpenUnlocked();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "SELECT actor_id FROM rpg_character_create_requests WHERE request_id = $rid;";
            cmd.Parameters.AddWithValue("$rid", $"{playerId}:{requestId.Trim()}");
            var value = cmd.ExecuteScalar();
            return value is null or DBNull ? null : Convert.ToString(value);
        }
    }

    /// <summary>AE-4.3/CP4 re-audit: apply an explicit creation preset (allocation/level/HP/gear/actions)
    /// IN PLACE to a still-pristine Studio session actor, preserving its instance id so session/party
    /// references never point at a deleted actor. Refuses non-fresh actors by name.</summary>
    public CharacterCreationOutcome ApplyCreationPlanToFreshStudioActor(
        string actorId, CharacterCreationPlan plan, long playerId, string? requestId = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (string.IsNullOrWhiteSpace(actorId))
            return new(false, "not_found", "actor not found", false, null, null);
        if (!CharacterAttributeRulesHub.IsConfigured)
            return new(false, "rules_unavailable", "character attribute rules are not configured", false, null, null);
        var rules = CharacterAttributeRulesHub.Rules;
        var reqId = string.IsNullOrWhiteSpace(requestId) ? null : requestId.Trim();
        lock (_gate)
        {
            using var db = OpenUnlocked();
            var actor = ReadUniqueActorUnlocked(db, actorId);
            if (actor is null)
                return new(false, "not_found", "actor not found", false, null, null);
            if (actor.PlayerId != playerId)
                return new(false, "player_mismatch", "actor belongs to another player", false, actor, null);
            if (reqId is not null)
            {
                var scopedId = $"{playerId}:{reqId}";
                using var lookup = db.CreateCommand();
                lookup.CommandText = "SELECT actor_id FROM rpg_character_create_requests WHERE request_id = $rid;";
                lookup.Parameters.AddWithValue("$rid", scopedId);
                if (lookup.ExecuteScalar() is string priorActorId)
                {
                    if (!string.Equals(priorActorId, actorId, StringComparison.Ordinal))
                        return new(false, "request_id_conflict", "request id already created another actor", true, actor, ReadUniqueActorAttributesUnlocked(db, actorId));
                    return new(true, null, null, true, actor, ReadUniqueActorAttributesUnlocked(db, actorId));
                }
            }
            if (!IsFreshStudioActorUnlocked(db, actorId, rules, actor))
                return new(false, "preset_not_applicable", "session actor already has progression or creation state", false, actor, ReadUniqueActorAttributesUnlocked(db, actorId));
            foreach (var gear in plan.Equipment)
            {
                if (!ItemRoles.TryParse(gear.Role, out _))
                    return new(false, "unknown_equipment_role", $"unknown equipment role '{gear.Role}'", false, actor, null);
                if (GetContainer(gear.ContainerId) is null)
                    return new(false, "starting_equipment_missing", $"starting equipment container '{gear.ContainerId}' not found", false, actor, null);
            }
            foreach (var actionId in plan.Actions)
            {
                var action = GetActionUnlocked(db, actionId);
                if (action is null || action.Kind != ActionKind.Skill)
                    return new(false, "starting_action_missing", $"starting action '{actionId}' not found or not a skill", false, actor, null);
            }

            var now = ServerClock.UtcNowDateTime.ToString("o");
            CharacterAttributeState state;
            using (var tx = db.BeginTransaction())
            {
                using (var upd = db.CreateCommand())
                {
                    upd.Transaction = tx;
                    upd.CommandText = """
                        UPDATE rpg_unique_actors SET display_name = $name, level = $lvl, xp = $xp,
                          updated_utc = $now WHERE instance_id = $id;
                        """;
                    upd.Parameters.AddWithValue("$name", plan.DisplayName);
                    upd.Parameters.AddWithValue("$lvl", plan.StartingLevel);
                    upd.Parameters.AddWithValue("$xp", plan.StartingXp);
                    upd.Parameters.AddWithValue("$now", now);
                    upd.Parameters.AddWithValue("$id", actorId);
                    upd.ExecuteNonQuery();
                }
                state = CharacterAttributeSheetEngine.Create(actorId, plan.StartingLevel, rules);
                foreach (var pair in plan.Allocation.OrderBy(p => p.Key, StringComparer.Ordinal))
                {
                    if (pair.Value <= 0) continue;
                    var alloc = CharacterAttributeSheetEngine.Allocate(state, pair.Key, pair.Value, null, rules);
                    if (!alloc.Accepted || alloc.State is null)
                    {
                        tx.Rollback();
                        return new(false, "allocation_failed", alloc.Message, false, actor, state);
                    }
                    state = alloc.State;
                }
                WriteUniqueActorAttributesUnlocked(db, state, tx);
                if (reqId is not null)
                {
                    using var reqInsert = db.CreateCommand();
                    reqInsert.Transaction = tx;
                    reqInsert.CommandText = "INSERT OR IGNORE INTO rpg_character_create_requests(request_id, actor_id, created_utc) VALUES($rid, $aid, $now);";
                    reqInsert.Parameters.AddWithValue("$rid", $"{playerId}:{reqId}");
                    reqInsert.Parameters.AddWithValue("$aid", actorId);
                    reqInsert.Parameters.AddWithValue("$now", now);
                    reqInsert.ExecuteNonQuery();
                }
                tx.Commit();
            }
            foreach (var gear in plan.Equipment)
            {
                ItemRoles.TryParse(gear.Role, out var role);
                var container = GetContainer(gear.ContainerId)!;
                var owner = new OwnerScope(OwnerKind.UniqueActor, actorId);
                var produce = ProduceAndBind(
                    container, _ => Array.Empty<string>(), rollSeed: 0, thetaContent: 40,
                    PowerTuningHub.Tuning, owner, ItemRoles.Id(role), priority: 0,
                    source: AtomBindingSources.UniqueEquip, out var instanceId, out _,
                    origin: InstanceOrigin.Grant);
                if (!produce.IsOk || string.IsNullOrEmpty(instanceId))
                    return new(false, "starting_equipment_failed", $"could not produce '{gear.ContainerId}' for role '{gear.Role}'", false, ReadUniqueActorUnlocked(db, actorId), state);
                using var assign = db.CreateCommand();
                assign.CommandText = """
                    INSERT INTO rpg_item_assignment (specimen_id, role, ref_kind, ref_id, assigned_utc)
                    VALUES ($sid, $role, $rk, $rid, $utc)
                    ON CONFLICT(specimen_id, role) DO UPDATE SET
                      ref_kind = excluded.ref_kind, ref_id = excluded.ref_id, assigned_utc = excluded.assigned_utc;
                    """;
                assign.Parameters.AddWithValue("$sid", actorId);
                assign.Parameters.AddWithValue("$role", ItemRoles.Id(role));
                assign.Parameters.AddWithValue("$rk", "rolled");
                assign.Parameters.AddWithValue("$rid", instanceId);
                assign.Parameters.AddWithValue("$utc", now);
                assign.ExecuteNonQuery();
            }
            foreach (var actionId in plan.Actions)
            {
                var grant = new ActionGrantRow(
                    OwnerKind.UniqueActor, actorId, actionId, Source: "character.create", GrantRole: "creation");
                var grantResult = UpsertGrant(grant, grantId: $"create:{actorId}:{actionId}");
                if (!grantResult.IsOk)
                    return new(false, "starting_action_failed", $"could not grant starting action '{actionId}'", false, ReadUniqueActorUnlocked(db, actorId), state);
            }
            return new(true, null, null, false, ReadUniqueActorUnlocked(db, actorId), state);
        }
    }

    static bool IsFreshStudioActorUnlocked(SqliteConnection db, string actorId, CharacterAttributeRules rules, UniqueActorDto actor)
    {
        if (actor.Level > 1 || actor.Xp != 0 || actor.Phase != UniqueActorPhases.Roster) return false;
        var attrs = ReadUniqueActorAttributesUnlocked(db, actorId);
        if (attrs is null || attrs.Revision != 1) return false;
        if (attrs.UnspentPoints != rules.CreationPoints + rules.PointsPerLevel * Math.Max(0, (int)actor.Level - 1)) return false;
        if (attrs.Scores.Values.Any(v => v != rules.BaseScore)) return false;
        using (var assigns = db.CreateCommand())
        {
            assigns.CommandText = "SELECT COUNT(1) FROM rpg_item_assignment WHERE specimen_id = $id;";
            assigns.Parameters.AddWithValue("$id", actorId);
            if (Convert.ToInt64(assigns.ExecuteScalar()) > 0) return false;
        }
        using (var grants = db.CreateCommand())
        {
            grants.CommandText = "SELECT COUNT(1) FROM rpg_action_grant WHERE owner_key = $id;";
            grants.Parameters.AddWithValue("$id", actorId);
            if (Convert.ToInt64(grants.ExecuteScalar()) > 0) return false;
        }
        return true;
    }
}
