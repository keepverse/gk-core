using FusionRpg.Core.Commanders;
using FusionRpg.Data;

namespace FusionRpg.Server;

/// <summary>Result of resolving one actor reference. Refusals are named (code + message), never
/// silent nulls or an HTML/404 confusion (Q3, AE-2.7).</summary>
public sealed record ActorRefResolution(bool Ok, string? InstanceId, string? ErrorCode, string? Message)
{
    public static ActorRefResolution Accept(string instanceId) =>
        new(true, instanceId, null, null);

    public static ActorRefResolution Refuse(string code, string message) =>
        new(false, null, code, message);
}

/// <summary>
/// The ONE server-side actor-reference resolver (Q3, AE-2.7). Context refs resolve to the canonical
/// UniqueActor <c>instanceId</c>:
/// <list type="bullet">
/// <item><c>commander:unique:{instanceId}</c> — the role-holder stable id; strips the prefix.</item>
/// <item><c>studio:{sessionId}</c> (aliases <c>studio-session:</c> / <c>session:</c>) — resolves through
/// the Keepverse-owned <c>rpg_studio_session_actor</c> binding.</item>
/// <item>a plain instanceId — accepted when the UniqueActor exists.</item>
/// </list>
/// <c>/api/actors/{id}/sheet</c> and <c>/derived</c> call <see cref="RequireNormalized"/>, so a caller
/// must resolve through this one resolver first; raw prefixed refs are refused by name instead of being
/// silently parsed in the frontend or returned as HTML/404.
/// </summary>
public static class ActorRefs
{
    public const string CommanderUniquePrefix = UniqueCommanderSource.UniquePrefix;
    public const string StudioSessionPrefix = "studio:";
    public const string StudioSessionAliasPrefix = "studio-session:";
    public const string SessionAliasPrefix = "session:";

    public const string ErrInvalidRef = "actor_ref.invalid";
    public const string ErrInvalidScheme = "actor_ref.unknown_scheme";
    public const string ErrActorNotFound = "actor_ref.actor_not_found";
    public const string ErrSessionNotBound = "actor_ref.studio_session_not_bound";
    public const string ErrNotNormalized = "actor_ref.not_normalized";

    /// <summary>Resolve a context reference to the canonical UniqueActor instanceId.</summary>
    public static ActorRefResolution Normalize(RpgStore store, string? rawRef)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrWhiteSpace(rawRef))
            return ActorRefResolution.Refuse(ErrInvalidRef, "actor reference is required");
        var raw = rawRef.Trim();

        string instanceId;
        if (raw.StartsWith(CommanderUniquePrefix, StringComparison.Ordinal))
        {
            instanceId = raw[CommanderUniquePrefix.Length..].Trim();
            if (instanceId.Length == 0)
                return ActorRefResolution.Refuse(ErrInvalidRef,
                    "commander:unique: reference is missing its instanceId");
        }
        else if (TrySessionId(raw, out var sessionId))
        {
            if (sessionId.Length == 0)
                return ActorRefResolution.Refuse(ErrInvalidRef, "studio session reference is missing its session id");
            var bound = store.GetStudioSessionActor(sessionId);
            if (string.IsNullOrWhiteSpace(bound))
                return ActorRefResolution.Refuse(ErrSessionNotBound,
                    $"studio session '{sessionId}' is not bound to an actor");
            instanceId = bound.Trim();
        }
        else if (raw.Contains(':', StringComparison.Ordinal))
        {
            return ActorRefResolution.Refuse(ErrInvalidScheme,
                $"unknown actor reference scheme in '{raw}'");
        }
        else
        {
            instanceId = raw;
        }

        if (store.GetUniqueActor(instanceId) is null)
            return ActorRefResolution.Refuse(ErrActorNotFound, $"actor '{instanceId}' not found");
        return ActorRefResolution.Accept(instanceId);
    }

    /// <summary>Strict gate for actor endpoints: only an already-normalised instanceId is accepted.
    /// Prefixed refs are refused by name so callers cannot bypass <see cref="Normalize"/> and the
    /// frontend never learns to parse prefixes.</summary>
    public static ActorRefResolution RequireNormalized(RpgStore store, string? rawId)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrWhiteSpace(rawId))
            return ActorRefResolution.Refuse(ErrInvalidRef, "actor id is required");
        var id = rawId.Trim();
        if (id.Contains(':', StringComparison.Ordinal))
            return ActorRefResolution.Refuse(ErrNotNormalized,
                $"'{id}' is not a normalised instanceId; resolve it with ActorRefs.Normalize first");
        if (store.GetUniqueActor(id) is null)
            return ActorRefResolution.Refuse(ErrActorNotFound, $"actor '{id}' not found");
        return ActorRefResolution.Accept(id);
    }

    static bool TrySessionId(string raw, out string sessionId)
    {
        foreach (var prefix in new[] { StudioSessionPrefix, StudioSessionAliasPrefix, SessionAliasPrefix })
            if (raw.StartsWith(prefix, StringComparison.Ordinal))
            {
                sessionId = raw[prefix.Length..].Trim();
                return true;
            }
        sessionId = "";
        return false;
    }
}
