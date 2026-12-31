using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// WorldPreset → WorldResolution deterministic compiler (blueprint
/// `world-resolution.ts`): missing fields auto-filled from content defaults
/// or seeded choices with an `autoFilled` audit trail; invalid shapes are
/// readable refusals.
/// </summary>
public static class WorldResolver
{
    static ReadResult<WorldResolution> Refused(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
        ReadResult<WorldResolution>.Refused(new Refusal(code, message, details));

    public static ReadResult<WorldResolution> ResolveWorldContent(
        ContentStore store, WorldPreset preset, ContentResolutionContext context)
    {
        if (string.IsNullOrWhiteSpace(context.RequestId))
        {
            return Refused("invalid_resolution_context",
                "resolveWorld requires a ContentResolutionContext with a non-empty requestId.");
        }

        var pinned = ContentStore.ResolvePinnedSnapshot(store, context.PackPins);
        if (!pinned.Ok) return ReadResult<WorldResolution>.Refused(pinned.Refusal!);
        var (snapshot, pin) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);
        var autoFilled = new List<AutoFilledField>();

        if (string.IsNullOrWhiteSpace(preset.Name))
        {
            return Refused("world_name_required",
                "WorldPreset.name is required so the compiled world has a stable ref/title; provide a non-empty name.");
        }
        if (preset.Theme is not null && string.IsNullOrWhiteSpace(preset.Theme))
        {
            return Refused("invalid_world_preset", "WorldPreset.theme must be a string when provided.");
        }
        if (preset.BiomeHints is not null && preset.BiomeHints.Any(h => h is null))
        {
            return Refused("invalid_world_preset",
                "WorldPreset.biomeHints must be an array of biome hint strings when provided.");
        }
        if (preset.DangerTierHint is not null && DangerTiers.NameOf(preset.DangerTierHint.Value) is null)
        {
            return Refused("invalid_world_preset",
                $"WorldPreset.dangerTierHint \"{preset.DangerTierHint}\" is not a valid danger tier.");
        }
        if (preset.Scale is not null && WorldScales.NameOf(preset.Scale.Value) is null)
        {
            return Refused("invalid_world_scale",
                $"WorldPreset.scale \"{preset.Scale}\" must be small, medium or large.");
        }

        string seedRef;
        if (!string.IsNullOrWhiteSpace(context.SeedRef))
        {
            seedRef = context.SeedRef!;
        }
        else
        {
            seedRef = ForgeRandom.DeriveSeedRef(new string?[] { context.CampaignId, context.RequestId });
            autoFilled.Add(new AutoFilledField("seedRef", AutoFillStrategy.SeededChoice));
        }
        var rng = new HashDeterministicRandom(seedRef);

        var theme = preset.Theme;
        if (string.IsNullOrWhiteSpace(theme))
        {
            theme = "generic-fantasy";
            autoFilled.Add(new AutoFilledField("theme", AutoFillStrategy.RulesDefault));
        }

        var scale = preset.Scale ?? WorldScale.Medium;
        if (preset.Scale is null) autoFilled.Add(new AutoFilledField("scale", AutoFillStrategy.RulesDefault));

        var biomeDocs = lookup.DocsOfKind("biome");
        if (biomeDocs.Count == 0)
            return Refused("no_biomes", "The active content pack contains no biome documents.");

        var biomeHints = preset.BiomeHints ?? Array.Empty<string>();
        var selectedBiomes = new List<StoredDocument>();

        if (biomeHints.Count > 0)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var hint in biomeHints)
            {
                var matched = MatchBiomeHint(hint, biomeDocs);
                if (matched is null)
                {
                    var available = new JsonArray();
                    foreach (var doc in biomeDocs) available.Add(doc.Id);
                    return Refused("unknown_biome_hint",
                        $"Unknown biome hint \"{hint}\". Use a biome id/title/alias/tag from listDocuments({{ kind: \"biome\" }}) or omit biomeHints to auto-fill.",
                        new Dictionary<string, JsonNode?>
                        {
                            ["hint"] = JsonValue.Create(hint),
                            ["available"] = available,
                        });
                }
                if (seen.Add(matched.Id)) selectedBiomes.Add(matched);
            }
        }
        else
        {
            var desired = WorldScales.BiomeCount(scale);
            var themeMatched = biomeDocs.Where(doc => BiomeMatchesText(doc, theme!)).ToList();
            if (themeMatched.Count > 0)
                selectedBiomes.AddRange(themeMatched.Take(desired));
            if (selectedBiomes.Count < desired)
            {
                var remaining = biomeDocs.Where(d => selectedBiomes.All(s => s.Id != d.Id)).ToList();
                while (selectedBiomes.Count < desired && remaining.Count > 0)
                {
                    var roll = rng.Roll01("world.biomes", $"pick:{selectedBiomes.Count}");
                    var index = Math.Min(remaining.Count - 1, (int)Math.Floor(roll * remaining.Count));
                    var picked = remaining[index];
                    selectedBiomes.Add(picked);
                    remaining.RemoveAt(index);
                }
                var firstBiome = selectedBiomes.FirstOrDefault() ?? biomeDocs.FirstOrDefault();
                if (firstBiome is not null)
                {
                    autoFilled.Add(new AutoFilledField(
                        "biomeHints",
                        themeMatched.Count > 0 ? AutoFillStrategy.ContentDefault : AutoFillStrategy.SeededChoice,
                        ContentModel.SnapshotRef(snapshot, firstBiome),
                        firstBiome.Digest));
                }
            }
            else if (themeMatched.Count > 0)
            {
                var firstBiome = selectedBiomes.FirstOrDefault() ?? biomeDocs.FirstOrDefault();
                if (firstBiome is not null)
                {
                    autoFilled.Add(new AutoFilledField(
                        "biomeHints", AutoFillStrategy.ContentDefault,
                        ContentModel.SnapshotRef(snapshot, firstBiome),
                        firstBiome.Digest));
                }
            }
        }

        foreach (var biome in selectedBiomes)
        {
            var valid = lookup.Validate(biome, $"Biome {biome.Id}");
            if (!valid.Ok) return ReadResult<WorldResolution>.Refused(valid.Refusal!);
        }

        var dangerTier = preset.DangerTierHint ?? ContentVocab.DefaultDangerTier;
        if (preset.DangerTierHint is null)
        {
            StoredDocument? highestDoc = null;
            var highestRank = -1;
            foreach (var biome in selectedBiomes)
            {
                var data = SnapshotLookup.DocData(biome);
                var tierRaw = ContentGuards.Str(data, "defaultDangerTier");
                if (ContentGuards.IsDangerTier(tierRaw) && DangerTiers.TryParse(tierRaw, out var tier))
                {
                    var rank = DangerTiers.Rank(tier);
                    if (rank > highestRank)
                    {
                        highestRank = rank;
                        dangerTier = tier;
                        highestDoc = biome;
                    }
                }
            }
            autoFilled.Add(new AutoFilledField(
                "dangerTierHint",
                highestDoc is null ? AutoFillStrategy.PolicyFallback : AutoFillStrategy.ContentDefault,
                highestDoc is null ? null : ContentModel.SnapshotRef(snapshot, highestDoc),
                highestDoc?.Digest));
        }

        var profileRefs = new List<ContentRef>();
        void AddProfile(StoredDocument doc)
        {
            if (doc.Kind != "mapProfile") return;
            if (profileRefs.Any(r => r.Id == doc.Id)) return;
            profileRefs.Add(ContentModel.SnapshotRef(snapshot, doc));
        }

        foreach (var biome in selectedBiomes)
        {
            var data = SnapshotLookup.DocData(biome);
            if (data["mapProfileRefs"] is not JsonArray refs) continue;
            foreach (var r in refs)
            {
                var resolved = lookup.Local(r, new[] { "mapProfile" }, $"biome {biome.Id} mapProfileRefs");
                if (!resolved.Ok) return ReadResult<WorldResolution>.Refused(resolved.Refusal!);
                AddProfile(resolved.Value!.Doc);
            }
        }

        var selectedBiomeIds = selectedBiomes.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var profile in lookup.DocsOfKind("mapProfile"))
        {
            var data = SnapshotLookup.DocData(profile);
            if (data["fallback"]?.GetValue<bool>() == true) continue;
            if (data["biomeRefs"] is not JsonArray refs) continue;
            if (refs.Any(r => r is JsonObject ro && selectedBiomeIds.Contains(ContentGuards.Str(ro, "id") ?? "")))
                AddProfile(profile);
        }

        if (profileRefs.Count == 0)
        {
            var fallback = lookup.DocsOfKind("mapProfile")
                .FirstOrDefault(p => SnapshotLookup.DocData(p)["fallback"]?.GetValue<bool>() == true);
            if (fallback is null)
            {
                var biomeIds = new JsonArray();
                foreach (var id in selectedBiomeIds.OrderBy(x => x, StringComparer.Ordinal)) biomeIds.Add(id);
                return Refused("no_map_profile_fallback",
                    "No map profile binds to the selected biomes and the pack has no fallback map profile.",
                    new Dictionary<string, JsonNode?> { ["biomeIds"] = biomeIds });
            }
            AddProfile(fallback);
            autoFilled.Add(new AutoFilledField(
                "mapProfileRefs", AutoFillStrategy.PolicyFallback,
                ContentModel.SnapshotRef(snapshot, fallback),
                fallback.Digest));
        }

        foreach (var profileRef in profileRefs)
        {
            var profileDoc = lookup.Document("mapProfile", profileRef.Id);
            if (profileDoc is null)
            {
                return Refused("invalid_content_reference",
                    $"World map profile {profileRef.Id} is missing from the active pack snapshot.");
            }
            var valid = lookup.Validate(profileDoc, $"Map profile {profileDoc.Id}");
            if (!valid.Ok) return ReadResult<WorldResolution>.Refused(valid.Refusal!);
        }

        var biomeTags = selectedBiomes
            .SelectMany(b =>
            {
                var data = SnapshotLookup.DocData(b);
                return ContentGuards.IsStringArray(data["tags"]) ? ContentGuards.StringArray(data["tags"]) : Array.Empty<string>();
            })
            .Distinct(StringComparer.Ordinal)
            .OrderBy(t => t, StringComparer.Ordinal)
            .ToArray();

        var worldPayload = new JsonObject
        {
            ["name"] = preset.Name,
            ["theme"] = theme,
            ["scale"] = WorldScales.NameOf(scale),
            ["dangerTier"] = DangerTiers.NameOf(dangerTier),
            ["biomeIds"] = ToJsonArray(selectedBiomes.Select(b => b.Id)),
            ["mapProfileIds"] = ToJsonArray(profileRefs.Select(r => r.Id)),
        };
        var worldId = $"world:{Slugify(preset.Name)}-{ContentDigest.ShortHash(worldPayload, 8)}";

        var contentPackPinsNode = new JsonArray { PinNode(pin) };
        var autoFilledNode = new JsonArray();
        foreach (var entry in autoFilled)
        {
            var node = new JsonObject { ["path"] = entry.Path, ["strategy"] = StrategyName(entry.Strategy) };
            if (entry.SourceRef is not null) node["sourceRef"] = RefNode(entry.SourceRef);
            if (entry.Digest is not null) node["digest"] = entry.Digest;
            autoFilledNode.Add(node);
        }

        var worldData = new JsonObject
        {
            ["id"] = worldId,
            ["name"] = preset.Name,
            ["theme"] = theme,
            ["scale"] = WorldScales.NameOf(scale),
            ["dangerTier"] = DangerTiers.NameOf(dangerTier),
            ["biomeIds"] = ToJsonArray(selectedBiomes.Select(b => b.Id)),
            ["biomeTags"] = ToJsonArray(biomeTags),
            ["mapProfileIds"] = ToJsonArray(profileRefs.Select(r => r.Id)),
            ["contentPackPins"] = contentPackPinsNode,
            ["seedRef"] = seedRef,
            ["autoFilled"] = autoFilledNode,
        };

        var worldDigest = ContentModel.DocumentDigestOf("world", worldId, 1, worldData, preset.Name);
        var worldDoc = new StoredDocument("world", worldId, 1, worldData, worldDigest, preset.Name);
        store.RegisterWorldDocument(snapshot.Version, worldDoc);

        var contentRef = new ContentRef("world", worldId, snapshot.Version, worldDigest);
        return ReadResult<WorldResolution>.Success(new WorldResolution(
            worldId,
            contentRef,
            profileRefs,
            new[] { pin },
            worldDigest,
            autoFilled));
    }


    static string StrategyName(AutoFillStrategy strategy) => strategy switch
    {
        AutoFillStrategy.ContentDefault => "content-default",
        AutoFillStrategy.RulesDefault => "rules-default",
        AutoFillStrategy.PartyScaling => "party-scaling",
        AutoFillStrategy.SeededChoice => "seeded-choice",
        _ => "policy-fallback",
    };

    static JsonArray ToJsonArray(IEnumerable<string> values)
    {
        var arr = new JsonArray();
        foreach (var value in values) arr.Add(value);
        return arr;
    }

    static JsonObject PinNode(ContentPackPin pin)
    {
        var node = new JsonObject { ["id"] = pin.Id, ["version"] = pin.Version, ["digest"] = pin.Digest };
        if (pin.Integrity is not null) node["integrity"] = pin.Integrity;
        return node;
    }

    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }

    static string Norm(string value) => value.Trim().ToLowerInvariant();

    static string NormLoose(string value) =>
        System.Text.RegularExpressions.Regex.Replace(Norm(value), "[_\\-]+", " ");

    static StoredDocument? MatchBiomeHint(string hint, IReadOnlyList<StoredDocument> biomeDocs)
    {
        if (string.IsNullOrWhiteSpace(hint)) return null;
        var target = Norm(hint);
        var looseTarget = NormLoose(hint);
        foreach (var doc in biomeDocs)
        {
            var data = SnapshotLookup.DocData(doc);
            var aliases = ContentGuards.IsStringArray(data["aliases"]) ? ContentGuards.StringArray(data["aliases"]) : Array.Empty<string>();
            var tags = ContentGuards.IsStringArray(data["tags"]) ? ContentGuards.StringArray(data["tags"]) : Array.Empty<string>();
            var candidates = new List<string>
            {
                doc.Id,
                doc.Id.Contains(':') ? doc.Id[(doc.Id.IndexOf(':') + 1)..] : doc.Id,
                ContentGuards.Str(data, "title") ?? "",
            };
            candidates.AddRange(aliases);
            candidates.AddRange(tags);
            if (candidates.Any(c => c.Length > 0 && (Norm(c) == target || NormLoose(c) == looseTarget)))
                return doc;
        }
        return null;
    }

    static bool BiomeMatchesText(StoredDocument doc, string text)
    {
        var data = SnapshotLookup.DocData(doc);
        var aliases = ContentGuards.IsStringArray(data["aliases"]) ? ContentGuards.StringArray(data["aliases"]) : Array.Empty<string>();
        var title = ContentGuards.Str(data, "title") ?? "";
        var haystack = $" {NormLoose(text)} ";
        var candidates = new List<string>
        {
            doc.Id.Contains(':') ? doc.Id[(doc.Id.IndexOf(':') + 1)..] : doc.Id,
            title,
        };
        candidates.AddRange(aliases);
        return candidates.Any(c =>
        {
            var needle = NormLoose(c);
            return needle.Length > 0 && (haystack.Contains($" {needle} ") || haystack.Contains(needle));
        });
    }

    /// <summary>Slug for world ids (blueprint `slugify`).</summary>
    public static string Slugify(string value)
    {
        var slug = System.Text.RegularExpressions.Regex.Replace(value.ToLowerInvariant(), "[^a-z0-9]+", "-")
            .Trim('-');
        return slug.Length > 0 ? slug : "world";
    }
}
