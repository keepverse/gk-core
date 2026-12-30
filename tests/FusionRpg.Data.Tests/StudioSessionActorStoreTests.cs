using Xunit;

namespace FusionRpg.Data.Tests;

/// <summary>Q3 / AE-2.7: rpg_studio_session_actor is the Keepverse-owned Studio session ↔ unified
/// actor binding; one row per session, durable across reopen, refuses a missing actor.</summary>
public class StudioSessionActorStoreTests
{
    [Fact]
    public void Bind_and_read_survive_reopen_and_missing_actor_is_refused()
    {
        using var test = DataTestStore.Create();
        var store = test.Store;
        var playerId = store.GetCurrentPlayerId();
        var actor = store.CreateUniqueActor(playerId, "plant", 1);

        Assert.Null(store.GetStudioSessionActor("session-1"));
        Assert.False(store.BindStudioSessionActor("session-1", "missing-actor"));
        Assert.True(store.BindStudioSessionActor("session-1", actor.InstanceId));
        Assert.Equal(actor.InstanceId, store.GetStudioSessionActor("session-1"));

        using var reopened = test.Reopen();
        Assert.Equal(actor.InstanceId, reopened.GetStudioSessionActor("session-1"));

        // One actor per session: re-binding replaces the session's single row.
        var actor2 = store.CreateUniqueActor(playerId, "zombie", 2);
        Assert.True(store.BindStudioSessionActor("session-1", actor2.InstanceId));
        Assert.Equal(actor2.InstanceId, reopened.GetStudioSessionActor("session-1"));
    }
}
