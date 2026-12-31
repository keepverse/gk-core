using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Zone selection (blueprint `encounter-zone.ts`): explicit hint, object
/// bindings, biome hints/observation, terrain tags, profile defaults.
/// </summary>
public static class EncounterZoneSelector
{
    public static string Normalize(string value) => value.Trim().ToLowerInvariant();

    static string Loose(string value) =>
        System.Text.RegularExpressions.Regex.Replace(Normalize(value), "[_\\-]+", " ");

    public static ReadResult<(StoredDocument Doc, bool FallbackUsed)> FindProfileForMap(
        SnapshotLookup lookup, string? mapRef)
    {
        var profiles = lookup.DocsOfKind("mapProfile");
        if (profiles.Count == 0)
        {
            return ReadResult<(StoredDocument, bool)>.Refused(new Refusal(
                "no_map_profiles", "The active content pack contains no map profiles."));
        }
        if (mapRef is not null)
        {
            var target = Normalize(mapRef);
            foreach (var profile in profiles)
            {
                var data = SnapshotLookup.DocData(profile);
                if (data["fallback"]?.GetValue<bool>() == true) continue;
                var candidates = new List<string?> { ContentGuards.Str(data, "mapRef") };
                if (ContentGuards.IsStringArray(data["mapRefAliases"]))
                    candidates.AddRange(ContentGuards.StringArray(data["mapRefAliases"]));
                if (candidates.Any(c => c is not null && Normalize(c) == target))
                    return ReadResult<(StoredDocument, bool)>.Success((profile, false));
            }
        }
        var fallback = profiles.FirstOrDefault(p => SnapshotLookup.DocData(p)["fallback"]?.GetValue<bool>() == true);
        if (fallback is null)
        {
            return ReadResult<(StoredDocument, bool)>.Refused(new Refusal(
                "no_map_profile_fallback",
                $"No map profile matches \"{mapRef ?? "(missing mapRef)"}\" and no fallback profile exists.",
                new Dictionary<string, JsonNode?>
                {
                    ["mapRef"] = mapRef is null ? null : JsonValue.Create(mapRef),
                }));
        }
        return ReadResult<(StoredDocument, bool)>.Success((fallback, true));
    }

    public static ReadResult<StoredDocument> SelectZone(
        SnapshotLookup lookup, StoredDocument profileDoc, ParsedEncounterRequest req,
        HashDeterministicRandom rng, List<AutoFilledField> autoFilled)
    {
        var zones = lookup.DocsOfKind("encounterZone");
        if (zones.Count == 0)
        {
            return ReadResult<StoredDocument>.Refused(new Refusal(
                "no_encounter_zones", "The active content pack contains no encounter zones."));
        }
        var profileData = SnapshotLookup.DocData(profileDoc);
        var snapshot = lookup.Snapshot;

        if (req.ZoneHint is not null)
        {
            var matched = MatchZoneHint(req.ZoneHint, zones);
            if (matched is null)
            {
                var available = new JsonArray();
                foreach (var zone in zones) available.Add(zone.Id);
                return ReadResult<StoredDocument>.Refused(new Refusal(
                    "unknown_zone_hint",
                    $"Unknown zoneHint \"{req.ZoneHint}\". Use a zone id/title/tag from listDocuments({{ kind: \"encounterZone\" }}) or omit zoneHint.",
                    new Dictionary<string, JsonNode?>
                    {
                        ["hint"] = JsonValue.Create(req.ZoneHint),
                        ["available"] = available,
                    }));
            }
            return ReadResult<StoredDocument>.Success(matched);
        }

        var sourceObjectRef = req.SourceObjectRef ?? req.Observation?.SourceObjectRef;
        if (!string.IsNullOrWhiteSpace(sourceObjectRef))
        {
            if (profileData["objectZoneBindings"] is JsonArray bindings)
            {
                foreach (var binding in bindings)
                {
                    if (binding is not JsonObject b) continue;
                    var bindingRef = ContentGuards.Str(b, "sourceObjectRef");
                    if (bindingRef is null || Normalize(bindingRef) != Normalize(sourceObjectRef)) continue;
                    var resolved = lookup.Local(b["zoneRef"], new[] { "encounterZone" }, "map profile objectZoneBindings");
                    if (!resolved.Ok) return ReadResult<StoredDocument>.Refused(resolved.Refusal!);
                    var valid = lookup.Validate(resolved.Value!.Doc, $"Encounter zone {resolved.Value.Doc.Id}");
                    if (!valid.Ok) return ReadResult<StoredDocument>.Refused(valid.Refusal!);
                    autoFilled.Add(new AutoFilledField(
                        "zoneRef", AutoFillStrategy.ContentDefault,
                        resolved.Value.Ref, resolved.Value.Doc.Digest));
                    return ReadResult<StoredDocument>.Success(resolved.Value.Doc);
                }
            }
            foreach (var zone in zones)
            {
                var refs = SnapshotLookup.DocData(zone)["sourceObjectRefs"];
                if (!ContentGuards.IsStringArray(refs)) continue;
                if (!ContentGuards.StringArray(refs).Any(r => Normalize(r) == Normalize(sourceObjectRef))) continue;
                var valid = lookup.Validate(zone, $"Encounter zone {zone.Id}");
                if (!valid.Ok) return ReadResult<StoredDocument>.Refused(valid.Refusal!);
                autoFilled.Add(new AutoFilledField(
                    "zoneRef", AutoFillStrategy.ContentDefault,
                    ContentModel.SnapshotRef(snapshot, zone), zone.Digest));
                return ReadResult<StoredDocument>.Success(zone);
            }
        }

        var biomeChosen = TryBiomeHint(lookup, profileDoc, req.BiomeHint, rng, autoFilled, auditPath: "hints.biomeHint");
        if (biomeChosen is not null) return biomeChosen;

        var obsChosen = TryBiomeHint(lookup, profileDoc, req.Observation?.BiomeHint, rng, autoFilled, auditPath: "biomeHint");
        if (obsChosen is not null) return obsChosen;

        var terrainTags = req.Observation?.TerrainTags;
        if (terrainTags is { Count: > 0 } && profileData["zoneRefs"] is JsonArray profileZoneRefs)
        {
            foreach (var zoneRef in profileZoneRefs)
            {
                var resolved = lookup.Local(zoneRef, new[] { "encounterZone" }, "map profile zoneRefs");
                if (!resolved.Ok) continue;
                var tagsNode = SnapshotLookup.DocData(resolved.Value!.Doc)["tags"];
                if (!ContentGuards.IsStringArray(tagsNode)) continue;
                if (!ContentGuards.StringArray(tagsNode).Any(tag => terrainTags.Any(hint => Normalize(hint) == Normalize(tag)))) continue;
                autoFilled.Add(new AutoFilledField(
                    "zoneRef", AutoFillStrategy.ContentDefault,
                    resolved.Value.Ref, resolved.Value.Doc.Digest));
                return ReadResult<StoredDocument>.Success(resolved.Value.Doc);
            }
        }

        var defaults = new List<JsonNode?>();
        if (profileData["defaultZoneRef"] is not null) defaults.Add(profileData["defaultZoneRef"]);
        if (profileData["zoneRefs"] is JsonArray defaultsList)
            foreach (var item in defaultsList) defaults.Add(item);

        for (var index = 0; index < defaults.Count; index++)
        {
            var resolved = lookup.Local(defaults[index], new[] { "encounterZone" }, "map profile default zone");
            if (!resolved.Ok) continue;
            var valid = lookup.Validate(resolved.Value!.Doc, $"Encounter zone {resolved.Value.Doc.Id}");
            if (!valid.Ok) return ReadResult<StoredDocument>.Refused(valid.Refusal!);
            autoFilled.Add(new AutoFilledField(
                "zoneRef",
                index == 0 ? AutoFillStrategy.ContentDefault : AutoFillStrategy.PolicyFallback,
                resolved.Value.Ref, resolved.Value.Doc.Digest));
            return ReadResult<StoredDocument>.Success(resolved.Value.Doc);
        }

        return ReadResult<StoredDocument>.Refused(new Refusal(
            "no_encounter_zones",
            $"Map profile {profileDoc.Id} has no resolvable encounter zones.",
            new Dictionary<string, JsonNode?> { ["profileId"] = JsonValue.Create(profileDoc.Id) }));
    }

    static ReadResult<StoredDocument>? TryBiomeHint(
        SnapshotLookup lookup, StoredDocument profileDoc, string? hint,
        HashDeterministicRandom rng, List<AutoFilledField> autoFilled, string auditPath)
    {
        if (string.IsNullOrWhiteSpace(hint)) return null;
        var biome = MatchBiomeHint(hint, lookup.DocsOfKind("biome"));
        if (biome is null)
        {
            // Soft hint: unknown auto-fills from profile/observation/default.
            autoFilled.Add(new AutoFilledField(auditPath, AutoFillStrategy.PolicyFallback));
            return null;
        }
        var chosen = ChooseZoneForBiome(lookup, biome, profileDoc, rng);
        if (!chosen.Ok) return ReadResult<StoredDocument>.Refused(chosen.Refusal!);
        if (chosen.Value is null) return null;
        autoFilled.Add(new AutoFilledField(
            "zoneRef", AutoFillStrategy.ContentDefault,
            ContentModel.SnapshotRef(lookup.Snapshot, chosen.Value), chosen.Value.Digest));
        return ReadResult<StoredDocument>.Success(chosen.Value);
    }

    public static ReadResult<StoredDocument?> ChooseZoneForBiome(
        SnapshotLookup lookup, StoredDocument biomeDoc, StoredDocument profileDoc, HashDeterministicRandom rng)
    {
        var profileData = SnapshotLookup.DocData(profileDoc);
        var profileZones = new HashSet<string>(StringComparer.Ordinal);
        if (profileData["zoneRefs"] is JsonArray refs)
        {
            foreach (var r in refs)
            {
                if (r is JsonObject obj && ContentGuards.Str(obj, "id") is { } id) profileZones.Add(id);
            }
        }

        var candidateDocs = new List<StoredDocument>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var biomeRefs = SnapshotLookup.DocData(biomeDoc)["encounterZoneRefs"];
        if (biomeRefs is JsonArray arr)
        {
            foreach (var r in arr)
            {
                var resolved = lookup.Local(r, new[] { "encounterZone" }, $"biome {biomeDoc.Id} encounterZoneRefs");
                if (!resolved.Ok) return ReadResult<StoredDocument?>.Refused(resolved.Refusal!);
                var doc = resolved.Value!.Doc;
                if (!seen.Add(doc.Id)) continue;
                candidateDocs.Add(doc);
            }
        }
        if (candidateDocs.Count == 0)
        {
            foreach (var zone in lookup.DocsOfKind("encounterZone"))
            {
                var data = SnapshotLookup.DocData(zone);
                if (data["biomeRef"] is JsonObject br && ContentGuards.Str(br, "id") == biomeDoc.Id)
                    candidateDocs.Add(zone);
            }
        }

        var preferred = candidateDocs.Where(d => profileZones.Count == 0 || profileZones.Contains(d.Id)).ToList();
        var candidates = preferred.Count > 0 ? preferred : candidateDocs;
        if (candidates.Count == 0) return ReadResult<StoredDocument?>.Success(null);

        var roll = rng.Roll01("encounter.zone", $"biome:{biomeDoc.Id}");
        var index = Math.Min(candidates.Count - 1, (int)Math.Floor(roll * candidates.Count));
        var chosen = candidates[index];
        var valid = lookup.Validate(chosen, $"Encounter zone {chosen.Id}");
        if (!valid.Ok) return ReadResult<StoredDocument?>.Refused(valid.Refusal!);
        return ReadResult<StoredDocument?>.Success(chosen);
    }

    public static StoredDocument? MatchZoneHint(string hint, IReadOnlyList<StoredDocument> zones) =>
        MatchHint(hint, zones);

    public static StoredDocument? MatchBiomeHint(string hint, IReadOnlyList<StoredDocument> biomes) =>
        MatchHint(hint, biomes);

    static StoredDocument? MatchHint(string hint, IReadOnlyList<StoredDocument> docs)
    {
        var target = Normalize(hint);
        var loose = Loose(hint);
        foreach (var doc in docs)
        {
            var data = SnapshotLookup.DocData(doc);
            var tags = ContentGuards.IsStringArray(data["tags"]) ? ContentGuards.StringArray(data["tags"]) : Array.Empty<string>();
            var aliases = ContentGuards.IsStringArray(data["aliases"]) ? ContentGuards.StringArray(data["aliases"]) : Array.Empty<string>();
            var candidates = new List<string>
            {
                doc.Id,
                doc.Id.Contains(':') ? doc.Id[(doc.Id.IndexOf(':') + 1)..] : doc.Id,
                ContentGuards.Str(data, "title") ?? "",
            };
            candidates.AddRange(tags);
            candidates.AddRange(aliases);
            if (candidates.Any(c => Normalize(c) == target || Loose(c) == loose)) return doc;
        }
        return null;
    }
}
