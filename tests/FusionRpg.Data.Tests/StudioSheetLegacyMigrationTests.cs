using System.Text.Json;
using FusionRpg.Core.Characters;
using FusionRpg.Data.Tests;
using Microsoft.Data.Sqlite;
using Xunit;

namespace FusionRpg.Data.Tests;

// File-backed store (DataTestStore.CreateFileBacked + direct SQLite path): DiskSemantics by the
// substrate guard, so the local fast profile excludes it; CI/full still runs it.
[Trait("Category", "DiskSemantics")]
public class StudioSheetLegacyMigrationTests
{
    static CharacterAttributeRules Rules() =>
        new(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250);

    static void SeedLegacy(DataTestStore test, string sessionId, string actorId, string scoresJson,
        int level = 4, int xp = 350, int unspent = 7, int hp = 19, int revision = 5, string displayName = "Aria")
    {
        using var db = new SqliteConnection($"Data Source={test.Store.HotPath}"); db.Open();
        using (var create = db.CreateCommand())
        {
            create.CommandText = """
                CREATE TABLE IF NOT EXISTS rpg_studio_sheets (
                  session_id TEXT NOT NULL, actor_id TEXT NOT NULL, display_name TEXT NOT NULL,
                  kind TEXT NOT NULL, level INTEGER NOT NULL, xp INTEGER NOT NULL,
                  unspent_points INTEGER NOT NULL, hp_current INTEGER NOT NULL,
                  revision INTEGER NOT NULL, scores_json TEXT NOT NULL,
                  PRIMARY KEY (session_id, actor_id));
                """;
            create.ExecuteNonQuery();
        }
        using (var row = db.CreateCommand())
        {
            row.CommandText = """
                INSERT INTO rpg_studio_sheets(session_id, actor_id, display_name, kind, level, xp,
                  unspent_points, hp_current, revision, scores_json)
                VALUES($s, $a, $name, 'pc', $lvl, $xp, $unspent, $hp, $rev, $scores);
                """;
            row.Parameters.AddWithValue("$s", sessionId);
            row.Parameters.AddWithValue("$a", actorId);
            row.Parameters.AddWithValue("$name", displayName);
            row.Parameters.AddWithValue("$lvl", level);
            row.Parameters.AddWithValue("$xp", xp);
            row.Parameters.AddWithValue("$unspent", unspent);
            row.Parameters.AddWithValue("$hp", hp);
            row.Parameters.AddWithValue("$rev", revision);
            row.Parameters.AddWithValue("$scores", scoresJson);
            row.ExecuteNonQuery();
        }
    }

    static string Scores()
    {
        var map = CharacterAttributeIds.All.ToDictionary(id => id, _ => 1, StringComparer.Ordinal);
        map["Might"] = 3;
        map["Vigor"] = 2;
        map["Precision"] = 2;
        return JsonSerializer.Serialize(map);
    }

    [Fact]
    public void DryRun_reports_without_writing_and_actual_migrates_scores_points_hp_level_xp_and_bag()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.CreateFileBacked();
        SeedLegacy(test, "session-a", "pc:session-a", Scores());
        test.Store.EnsureStudioBag("session-a", "pc:session-a");
        test.Store.SaveStudioBag(new FusionRpg.Core.StudioBag.StudioBagState
        {
            SessionId = "session-a", ActorId = "pc:session-a", Revision = 2,
            Items = [new FusionRpg.Core.StudioBag.StudioBagItem { ItemId = "keepverse.item.qi-vial", Quantity = 2 }],
        });

        var dry = test.Store.MigrateLegacyStudioSheets(dryRun: true);
        Assert.True(dry.DryRun);
        Assert.True(dry.LegacyTablePresent);
        Assert.Equal(1, dry.LegacyRows);
        Assert.Equal(1, dry.Migrated);
        Assert.Equal(1, dry.RemovedLegacyRows);
        Assert.Null(test.Store.GetStudioSessionActor("session-a"));
        using (var db = new SqliteConnection($"Data Source={test.Store.HotPath}"))
        {
            db.Open();
            using var count = db.CreateCommand();
            count.CommandText = "SELECT COUNT(1) FROM rpg_studio_sheets;";
            Assert.Equal(1L, Convert.ToInt64(count.ExecuteScalar()));
        }

        var actual = test.Store.MigrateLegacyStudioSheets(dryRun: false);
        Assert.False(actual.DryRun);
        Assert.Equal(1, actual.Migrated);
        Assert.Equal(1, actual.RemovedLegacyRows);
        Assert.Equal(1, actual.RemappedBags);
        Assert.Empty(actual.Errors);

        var actorId = test.Store.GetStudioSessionActor("session-a");
        Assert.NotNull(actorId);
        Assert.NotEqual("pc:session-a", actorId);
        var actor = test.Store.GetUniqueActor(actorId!)!;
        Assert.Equal("Aria", actor.DisplayName);
        Assert.Equal(4, actor.Level);
        Assert.Equal(350, actor.Xp);
        var attrs = test.Store.GetUniqueActorAttributes(actorId!)!;
        Assert.Equal(12, attrs.Scores.Count);
        Assert.Equal(3, attrs.Score("Might"));
        Assert.Equal(2, attrs.Score("Vigor"));
        Assert.Equal(2, attrs.Score("Precision"));
        Assert.Equal(7, attrs.UnspentPoints);
        Assert.Equal(19, attrs.HpCurrent);
        Assert.Equal(24, attrs.HpMax);
        Assert.Equal(5, attrs.Revision);

        var bag = test.Store.GetStudioBag("session-a", actorId!)!;
        Assert.Equal("keepverse.item.qi-vial", bag.Items.Single().ItemId);
        Assert.Equal(2, bag.Items.Single().Quantity);
        Assert.Null(test.Store.GetStudioBag("session-a", "pc:session-a"));

        using var reopened = test.Reopen();
        Assert.Equal(actorId, reopened.GetStudioSessionActor("session-a"));
        Assert.Equal(7, reopened.GetUniqueActorAttributes(actorId!)!.UnspentPoints);
        using (var db = new SqliteConnection($"Data Source={reopened.HotPath}"))
        {
            db.Open();
            using var count = db.CreateCommand();
            count.CommandText = "SELECT COUNT(1) FROM rpg_studio_sheets;";
            Assert.Equal(0L, Convert.ToInt64(count.ExecuteScalar()));
        }
    }

    [Fact]
    public void Invalid_legacy_rows_are_reported_and_left_untouched()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        SeedLegacy(test, "session-bad", "pc:bad", "{\"Might\":1}");
        var report = test.Store.MigrateLegacyStudioSheets(dryRun: false);
        Assert.Equal(1, report.LegacyRows);
        Assert.Equal(0, report.Migrated);
        Assert.Single(report.Errors);
        Assert.Null(test.Store.GetStudioSessionActor("session-bad"));
    }

    [Fact]
    public void DryRun_matches_actual_for_multi_row_and_prebound_sessions_without_orphans()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.CreateFileBacked();
        var primaryScores = Scores();
        var guardScores = CharacterAttributeIds.All.ToDictionary(id => id, _ => 1, StringComparer.Ordinal);
        guardScores["Vigor"] = 2;
        guardScores["Fortitude"] = 2;
        SeedLegacy(test, "session-multi", "pc:session-multi", primaryScores, level: 4, xp: 350, unspent: 7, hp: 19, revision: 5, displayName: "Aria");
        SeedLegacy(test, "session-multi", "npc:session-multi", JsonSerializer.Serialize(guardScores), level: 2, xp: 40, unspent: 10, hp: 16, revision: 2, displayName: "Guard");
        test.Store.EnsureStudioBag("session-multi", "pc:session-multi");
        test.Store.SaveStudioBag(new FusionRpg.Core.StudioBag.StudioBagState
        {
            SessionId = "session-multi", ActorId = "pc:session-multi", Revision = 2,
            Items = [new FusionRpg.Core.StudioBag.StudioBagItem { ItemId = "keepverse.item.qi-vial", Quantity = 2 }],
        });
        test.Store.EnsureStudioBag("session-multi", "npc:session-multi");
        test.Store.SaveStudioBag(new FusionRpg.Core.StudioBag.StudioBagState
        {
            SessionId = "session-multi", ActorId = "npc:session-multi", Revision = 1,
            Items = [new FusionRpg.Core.StudioBag.StudioBagItem { ItemId = "keepverse.item.earth-tablet", Quantity = 1 }],
        });

        var boundActorId = test.Store.CreateUniqueActor(test.Store.GetCurrentPlayerId(), "plant", 0).InstanceId;
        Assert.True(test.Store.BindStudioSessionActor("session-bound", boundActorId));
        SeedLegacy(test, "session-bound", "pc:session-bound", primaryScores, level: 3, xp: 100, unspent: 6, hp: 18, revision: 3, displayName: "Old Bound");
        SeedLegacy(test, "session-bound", "npc:session-bound", JsonSerializer.Serialize(guardScores), level: 1, xp: 0, unspent: 12, hp: 22, revision: 1, displayName: "Old Extra");
        test.Store.EnsureStudioBag("session-bound", "pc:session-bound");
        test.Store.SaveStudioBag(new FusionRpg.Core.StudioBag.StudioBagState
        {
            SessionId = "session-bound", ActorId = "pc:session-bound", Revision = 2,
            Items = [new FusionRpg.Core.StudioBag.StudioBagItem { ItemId = "keepverse.item.qi-vial", Quantity = 3 }],
        });
        test.Store.EnsureStudioBag("session-bound", "npc:session-bound");

        var dry = test.Store.MigrateLegacyStudioSheets(dryRun: true);
        Assert.True(dry.DryRun);
        Assert.Equal(4, dry.LegacyRows);
        Assert.Equal(2, dry.Migrated);
        Assert.Equal(1, dry.MigratedUnbound);
        Assert.Equal(2, dry.SkippedAlreadyBound);
        Assert.Equal(4, dry.RemovedLegacyRows);
        Assert.Equal(3, dry.RemappedBags);
        Assert.Equal(1, dry.DeletedBags);
        Assert.Empty(dry.Errors);
        Assert.Null(test.Store.GetStudioSessionActor("session-multi"));
        using (var db = new SqliteConnection($"Data Source={test.Store.HotPath}"))
        {
            db.Open();
            using var count = db.CreateCommand();
            count.CommandText = "SELECT COUNT(1) FROM rpg_studio_sheets;";
            Assert.Equal(4L, Convert.ToInt64(count.ExecuteScalar()));
        }

        var actual = test.Store.MigrateLegacyStudioSheets(dryRun: false);
        Assert.Equal(dry.LegacyRows, actual.LegacyRows);
        Assert.Equal(dry.Migrated, actual.Migrated);
        Assert.Equal(dry.MigratedUnbound, actual.MigratedUnbound);
        Assert.Equal(dry.SkippedAlreadyBound, actual.SkippedAlreadyBound);
        Assert.Equal(dry.RemovedLegacyRows, actual.RemovedLegacyRows);
        Assert.Equal(dry.RemappedBags, actual.RemappedBags);
        Assert.Equal(dry.DeletedBags, actual.DeletedBags);
        Assert.Empty(actual.Errors);

        var multiPrimaryId = test.Store.GetStudioSessionActor("session-multi");
        Assert.NotNull(multiPrimaryId);
        var primary = test.Store.GetUniqueActor(multiPrimaryId!)!;
        Assert.Equal("Aria", primary.DisplayName);
        Assert.Equal(4, primary.Level);
        Assert.Equal(7, test.Store.GetUniqueActorAttributes(multiPrimaryId!)!.UnspentPoints);
        var primaryBag = test.Store.GetStudioBag("session-multi", multiPrimaryId!)!;
        Assert.Equal("keepverse.item.qi-vial", primaryBag.Items.Single().ItemId);
        Assert.Equal(2, primaryBag.Items.Single().Quantity);

        // Extra named actor is preserved as an unbound unified actor with its own attributes + bag.
        var allActors = test.Store.ListUniqueActors(test.Store.GetCurrentPlayerId()).Items;
        var guard = allActors.Single(a => a.DisplayName == "Guard");
        Assert.Equal(2, guard.Level);
        var guardAttrs = test.Store.GetUniqueActorAttributes(guard.InstanceId)!;
        Assert.Equal(2, guardAttrs.Score("Vigor"));
        Assert.Equal(10, guardAttrs.UnspentPoints);
        Assert.Equal(16, guardAttrs.HpCurrent);
        var guardBag = test.Store.GetStudioBag("session-multi", guard.InstanceId)!;
        Assert.Equal("keepverse.item.earth-tablet", guardBag.Items.Single().ItemId);

        Assert.Equal(boundActorId, test.Store.GetStudioSessionActor("session-bound"));
        var boundBag = test.Store.GetStudioBag("session-bound", boundActorId)!;
        Assert.Equal("keepverse.item.qi-vial", boundBag.Items.Single().ItemId);
        Assert.Equal(3, boundBag.Items.Single().Quantity);

        using (var db = new SqliteConnection($"Data Source={test.Store.HotPath}"))
        {
            db.Open();
            using (var count = db.CreateCommand())
            {
                count.CommandText = "SELECT COUNT(1) FROM rpg_studio_sheets;";
                Assert.Equal(0L, Convert.ToInt64(count.ExecuteScalar()));
            }
            using (var orphans = db.CreateCommand())
            {
                orphans.CommandText = "SELECT COUNT(1) FROM rpg_studio_bags WHERE actor_id LIKE 'pc:%' OR actor_id LIKE 'npc:%' OR actor_id LIKE 'pc-%' OR actor_id LIKE 'npc-%';";
                Assert.Equal(0L, Convert.ToInt64(orphans.ExecuteScalar()));
            }
        }
    }

    [Fact]
    public void Missing_legacy_table_is_a_noop_report()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        var report = test.Store.MigrateLegacyStudioSheets(dryRun: false);
        Assert.False(report.LegacyTablePresent);
        Assert.Equal(0, report.LegacyRows);
        Assert.Empty(report.Errors);
    }

    [Fact]
    public void Invalid_legacy_row_error_is_reported_and_actual_keeps_it_untouched()
    {
        CharacterAttributeRulesHub.Configure(Rules());
        using var test = DataTestStore.Create();
        SeedLegacy(test, "session-bad", "pc:bad", "{\"Might\":1}");
        var report = test.Store.MigrateLegacyStudioSheets(dryRun: false);
        Assert.Equal(1, report.LegacyRows);
        Assert.Equal(0, report.Migrated);
        Assert.Single(report.Errors);
        Assert.Null(test.Store.GetStudioSessionActor("session-bad"));
        using (var db = new SqliteConnection($"Data Source={test.Store.HotPath}"))
        {
            db.Open();
            using var count = db.CreateCommand();
            count.CommandText = "SELECT COUNT(1) FROM rpg_studio_sheets;";
            Assert.Equal(1L, Convert.ToInt64(count.ExecuteScalar()));
        }
    }

}
