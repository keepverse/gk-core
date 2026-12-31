using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// mapRef → static profile resolution (blueprint `map-profile.ts`): exact
/// profiles resolve directly; unknown mapRefs fall back with a
/// `policy-fallback` audit record. Also backs `resolveMapTimeScale`.
/// </summary>
public static class MapProfileResolver
{
    static string NormalizeRef(string value) => value.Trim().ToLowerInvariant().Replace('\\', '/');

    public static ReadResult<MapProfileResolution> ResolveMapProfileContent(
        ContentStore store, string mapRef, ContentResolutionContext context)
    {
        if (string.IsNullOrWhiteSpace(context.RequestId))
        {
            return ReadResult<MapProfileResolution>.Refused(new Refusal(
                "invalid_resolution_context",
                "resolveMapProfile requires a ContentResolutionContext with a non-empty requestId."));
        }
        if (string.IsNullOrWhiteSpace(mapRef))
        {
            return ReadResult<MapProfileResolution>.Refused(new Refusal(
                "invalid_map_ref",
                "resolveMapProfile requires a non-empty mapRef string (for example \"Maps/All for One\")."));
        }

        var pinned = ContentStore.ResolvePinnedSnapshot(store, context.PackPins);
        if (!pinned.Ok) return ReadResult<MapProfileResolution>.Refused(pinned.Refusal!);
        var (snapshot, _) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);

        var profiles = lookup.DocsOfKind("mapProfile");
        if (profiles.Count == 0)
        {
            return ReadResult<MapProfileResolution>.Refused(new Refusal(
                "no_map_profiles", "The active content pack contains no map profiles."));
        }

        var target = NormalizeRef(mapRef);
        foreach (var profile in profiles)
        {
            var data = SnapshotLookup.DocData(profile);
            if (ContentGuards.Bool(data, "fallback")) continue;
            var candidates = new List<string?>();
            if (ContentGuards.Str(data, "mapRef") is { } mr) candidates.Add(mr);
            if (ContentGuards.IsStringArray(data["mapRefAliases"]))
                candidates.AddRange(ContentGuards.StringArray(data["mapRefAliases"]));
            if (!candidates.Any(c => c is not null && NormalizeRef(c) == target)) continue;
            var valid = lookup.Validate(profile, $"Map profile {profile.Id}");
            if (!valid.Ok) return ReadResult<MapProfileResolution>.Refused(valid.Refusal!);
            return ReadResult<MapProfileResolution>.Success(new MapProfileResolution(
                mapRef,
                ContentModel.SnapshotRef(snapshot, profile),
                profile.Digest,
                Array.Empty<AutoFilledField>()));
        }

        var fallback = profiles.FirstOrDefault(p => ContentGuards.Bool(SnapshotLookup.DocData(p), "fallback"));
        if (fallback is null)
        {
            return ReadResult<MapProfileResolution>.Refused(new Refusal(
                "no_map_profile_fallback",
                $"No map profile matches \"{mapRef}\" and the active content pack has no fallback profile (fallback: true).",
                new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
                {
                    ["mapRef"] = System.Text.Json.Nodes.JsonValue.Create(mapRef),
                }));
        }
        var validFallback = lookup.Validate(fallback, $"Map profile {fallback.Id}");
        if (!validFallback.Ok) return ReadResult<MapProfileResolution>.Refused(validFallback.Refusal!);
        var fallbackRef = ContentModel.SnapshotRef(snapshot, fallback);
        return ReadResult<MapProfileResolution>.Success(new MapProfileResolution(
            mapRef,
            fallbackRef,
            fallback.Digest,
            new[] { new AutoFilledField("profileRef", AutoFillStrategy.PolicyFallback, fallbackRef, fallback.Digest) }));
    }

    /// <summary>Time scale declared on the resolved profile (default 1440).</summary>
    public static ReadResult<MapTimeScale> ResolveMapTimeScale(
        ContentStore store, string mapRef, ContentResolutionContext context)
    {
        var profile = ResolveMapProfileContent(store, mapRef, context);
        if (!profile.Ok) return ReadResult<MapTimeScale>.Refused(profile.Refusal!);
        // Read through the pinned snapshot the profile was resolved from, not current.
        var pinned = ContentStore.ResolvePinnedSnapshot(store, context.PackPins);
        var snapshot = pinned.Ok ? pinned.Value!.Snapshot : store.CurrentSnapshot;
        var doc = new SnapshotLookup(snapshot)
            .Document("mapProfile", profile.Value!.ProfileRef.Id);
        if (doc is null)
        {
            return ReadResult<MapTimeScale>.Refused(new Refusal(
                "invalid_map_profile", $"Map profile {profile.Value.ProfileRef.Id} data must be an object"));
        }
        return MapTimeScales.ResolveMapTimeScale(SnapshotLookup.DocData(doc));
    }
}
