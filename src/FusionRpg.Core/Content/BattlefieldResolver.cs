using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// Deterministic battlefield resolution (blueprint `battlefield-resolver.ts`):
/// template from explicit ref/zone/biome/terrain tags, generic fallback, grid
/// grown to fit counts at the 5 ft default cell size.
/// </summary>
public static class BattlefieldResolver
{
    public const int DefaultCellSizeFeet = 5;

    static JsonObject RefNode(ContentRef r)
    {
        var node = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) node["digest"] = r.Digest;
        return node;
    }

    public static ReadResult<BattlefieldResolution> ResolveBattlefieldContent(
        ContentStore store, BattlefieldResolutionRequest request)
    {
        ReadResult<BattlefieldResolution> Refuse(string code, string message) =>
            ReadResult<BattlefieldResolution>.Refused(new Refusal(code, message));

        if (string.IsNullOrWhiteSpace(request.RequestId))
            return Refuse("invalid_battlefield_request", "BattlefieldResolutionRequest.requestId is required.");
        if (request.PartyCount < 0 || request.EnemyCount < 0)
        {
            return Refuse("invalid_battlefield_request",
                "BattlefieldResolutionRequest.partyCount and enemyCount must be non-negative integers.");
        }
        if (request.PartyCount + request.EnemyCount == 0)
            return Refuse("empty_battlefield", "Battlefield resolution needs at least one party or enemy combatant.");
        if (request.SeedRef is not null && string.IsNullOrWhiteSpace(request.SeedRef))
            return Refuse("invalid_seed_ref", "BattlefieldResolutionRequest.seedRef must be a non-empty string.");

        var pinned = ContentStore.ResolvePinnedSnapshot(store, request.ContentPackPins);
        if (!pinned.Ok) return ReadResult<BattlefieldResolution>.Refused(pinned.Refusal!);
        var (snapshot, _) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);
        var autoFilled = new List<AutoFilledField>();

        var seedRef = !string.IsNullOrWhiteSpace(request.SeedRef)
            ? request.SeedRef!
            : ForgeRandom.DeriveSeedRef(new string?[]
            {
                request.EncounterId ?? request.MapInstanceId ?? "battlefield",
                request.RequestId,
            });
        if (string.IsNullOrWhiteSpace(request.SeedRef))
            autoFilled.Add(new AutoFilledField("seedRef", AutoFillStrategy.SeededChoice));

        StoredDocument? zoneDoc = null;
        if (request.ZoneRef is not null)
        {
            var resolved = lookup.Forced(RefNode(request.ZoneRef), new[] { "encounterZone" },
                contextLabel: "BattlefieldResolutionRequest.zoneRef",
                notFoundCode: "unknown_zone_ref", kindCode: "invalid_zone_ref");
            if (!resolved.Ok) return ReadResult<BattlefieldResolution>.Refused(resolved.Refusal!);
            var valid = lookup.Validate(resolved.Value!.Doc, $"Encounter zone {resolved.Value.Doc.Id}");
            if (!valid.Ok) return ReadResult<BattlefieldResolution>.Refused(valid.Refusal!);
            zoneDoc = resolved.Value.Doc;
        }
        StoredDocument? biomeDoc = null;
        if (request.BiomeRef is not null)
        {
            var resolved = lookup.Forced(RefNode(request.BiomeRef), new[] { "biome" },
                contextLabel: "BattlefieldResolutionRequest.biomeRef",
                notFoundCode: "unknown_biome_ref", kindCode: "invalid_biome_ref");
            if (!resolved.Ok) return ReadResult<BattlefieldResolution>.Refused(resolved.Refusal!);
            var valid = lookup.Validate(resolved.Value!.Doc, $"Biome {resolved.Value.Doc.Id}");
            if (!valid.Ok) return ReadResult<BattlefieldResolution>.Refused(valid.Refusal!);
            biomeDoc = resolved.Value.Doc;
        }
        if (request.ZoneRef is null && request.BiomeRef is null)
            autoFilled.Add(new AutoFilledField("zoneRef", AutoFillStrategy.PolicyFallback));

        var observationTags = request.MapObservation?.Terrain?.Tags;
        var observationBiomeHint = request.MapObservation?.Terrain?.BiomeHint;

        var templateResult = SelectTemplate(lookup, snapshot, request, zoneDoc, biomeDoc,
            observationTags, observationBiomeHint, autoFilled);
        if (!templateResult.Ok) return ReadResult<BattlefieldResolution>.Refused(templateResult.Refusal!);
        var templateDoc = templateResult.Value!;
        var templateRef = ContentModel.SnapshotRef(snapshot, templateDoc);
        var validTemplate = lookup.Validate(templateDoc, $"Battlefield template {templateDoc.Id}");
        if (!validTemplate.Ok) return ReadResult<BattlefieldResolution>.Refused(validTemplate.Refusal!);
        var templateData = SnapshotLookup.DocData(templateDoc);

        if (templateData["grid"] is not JsonObject gridData)
        {
            return Refuse("invalid_content_document",
                $"Battlefield template {templateDoc.Id} is missing grid data.");
        }
        var baseWidth = ContentGuards.IsPositiveInteger(gridData["width"])
            ? (int)ContentGuards.FiniteNumber(gridData["width"])!.Value : 10;
        var baseHeight = ContentGuards.IsPositiveInteger(gridData["height"])
            ? (int)ContentGuards.FiniteNumber(gridData["height"])!.Value : 10;
        var rawCellSize = ContentGuards.FiniteNumber(gridData["cellSizeFeet"]);
        var resolvedCellSize = rawCellSize is > 0 ? rawCellSize.Value : DefaultCellSizeFeet;
        if (rawCellSize is not > 0)
        {
            autoFilled.Add(new AutoFilledField(
                "grid.cellSizeFeet", AutoFillStrategy.RulesDefault, templateRef, templateDoc.Digest));
        }

        int capacity;
        if (ContentGuards.IsPositiveInteger(templateData["capacity"]))
        {
            capacity = (int)ContentGuards.FiniteNumber(templateData["capacity"])!.Value;
        }
        else
        {
            capacity = Math.Max(1, (baseWidth * baseHeight) / 4);
            autoFilled.Add(new AutoFilledField(
                "capacity", AutoFillStrategy.RulesDefault, templateRef, templateDoc.Digest));
        }

        var totalCount = request.PartyCount + request.EnemyCount;
        var overflow = Math.Max(0, totalCount - capacity);
        var growth = (int)Math.Ceiling(overflow / 4.0) * 2;

        var gridNode = new JsonObject
        {
            ["width"] = baseWidth + growth,
            ["height"] = baseHeight + growth,
            ["cellSizeFeet"] = resolvedCellSize,
        };
        var resolvedCells = new List<BattlefieldCell>();
        if (gridData["cells"] is JsonArray rawCells)
        {
            var cellsNode = new JsonArray();
            foreach (var cell in rawCells)
            {
                if (cell is not JsonObject c) continue;
                var x = ContentGuards.FiniteNumber(c["x"]);
                var y = ContentGuards.FiniteNumber(c["y"]);
                if (x is null || y is null || x.Value != Math.Truncate(x.Value) || y.Value != Math.Truncate(y.Value)) continue;
                if (x < 0 || y < 0 || x >= baseWidth || y >= baseHeight) continue;
                var terrain = ContentGuards.Str(c, "terrain");
                var cover = ContentGuards.Str(c, "cover");
                var cellNode = new JsonObject { ["x"] = (int)x.Value, ["y"] = (int)y.Value };
                if (terrain is not null) cellNode["terrain"] = terrain;
                if (cover is not null) cellNode["cover"] = cover;
                cellsNode.Add(cellNode);
                resolvedCells.Add(new BattlefieldCell((int)x.Value, (int)y.Value, terrain, cover));
            }
            if (cellsNode.Count > 0) gridNode["cells"] = cellsNode;
        }

        var autoFilledNode = new JsonArray();
        foreach (var entry in autoFilled)
        {
            var node = new JsonObject
            {
                ["path"] = entry.Path,
                ["strategy"] = entry.Strategy switch
                {
                    AutoFillStrategy.ContentDefault => "content-default",
                    AutoFillStrategy.RulesDefault => "rules-default",
                    AutoFillStrategy.PartyScaling => "party-scaling",
                    AutoFillStrategy.SeededChoice => "seeded-choice",
                    _ => "policy-fallback",
                },
            };
            if (entry.SourceRef is not null) node["sourceRef"] = RefNode(entry.SourceRef);
            if (entry.Digest is not null) node["digest"] = entry.Digest;
            autoFilledNode.Add(node);
        }

        var digest = ContentDigest.DigestJson(new JsonObject
        {
            ["templateRef"] = RefNode(templateRef),
            ["grid"] = gridNode,
            ["seedRef"] = seedRef,
            ["zoneRef"] = request.ZoneRef is null ? null : RefNode(request.ZoneRef),
            ["biomeRef"] = request.BiomeRef is null ? null : RefNode(request.BiomeRef),
            ["partyCount"] = request.PartyCount,
            ["enemyCount"] = request.EnemyCount,
            ["autoFilled"] = autoFilledNode,
        });

        return ReadResult<BattlefieldResolution>.Success(new BattlefieldResolution(
            new BattlefieldGrid(baseWidth + growth, baseHeight + growth, resolvedCellSize,
                resolvedCells.Count > 0 ? resolvedCells : null),
            digest,
            autoFilled,
            templateRef,
            seedRef));
    }

    static ReadResult<StoredDocument> SelectTemplate(
        SnapshotLookup lookup, ContentPackSnapshot snapshot, BattlefieldResolutionRequest request,
        StoredDocument? zoneDoc, StoredDocument? biomeDoc,
        IReadOnlyList<string>? observationTags, string? observationBiomeHint,
        List<AutoFilledField> autoFilled)
    {
        if (request.TemplateRef is not null)
        {
            var explicitRef = RefNode(request.TemplateRef);
            var resolved = lookup.Forced(explicitRef, new[] { "battlefieldTemplate" },
                contextLabel: "battlefieldTemplateRef",
                notFoundCode: "unknown_battlefield_template", kindCode: "invalid_battlefield_template");
            if (!resolved.Ok) return ReadResult<StoredDocument>.Refused(resolved.Refusal!);
            return ReadResult<StoredDocument>.Success(resolved.Value!.Doc);
        }
        if (zoneDoc is not null)
        {
            var fromZone = SnapshotLookup.DocData(zoneDoc)["battlefieldTemplateRef"];
            if (fromZone is not null)
            {
                var resolved = lookup.Local(fromZone, new[] { "battlefieldTemplate" },
                    $"zone {zoneDoc.Id} battlefieldTemplateRef");
                if (!resolved.Ok) return ReadResult<StoredDocument>.Refused(resolved.Refusal!);
                autoFilled.Add(new AutoFilledField(
                    "templateRef", AutoFillStrategy.ContentDefault,
                    resolved.Value!.Ref, resolved.Value.Doc.Digest));
                return ReadResult<StoredDocument>.Success(resolved.Value.Doc);
            }
        }
        if (biomeDoc is not null)
        {
            var fromBiome = SnapshotLookup.DocData(biomeDoc)["battlefieldTemplateRef"];
            if (fromBiome is not null)
            {
                var resolved = lookup.Local(fromBiome, new[] { "battlefieldTemplate" },
                    $"biome {biomeDoc.Id} battlefieldTemplateRef");
                if (!resolved.Ok) return ReadResult<StoredDocument>.Refused(resolved.Refusal!);
                autoFilled.Add(new AutoFilledField(
                    "templateRef", AutoFillStrategy.ContentDefault,
                    resolved.Value!.Ref, resolved.Value.Doc.Digest));
                return ReadResult<StoredDocument>.Success(resolved.Value.Doc);
            }
        }

        var hintTags = new List<string>();
        if (request.Hints?.TerrainTags is not null) hintTags.AddRange(request.Hints.TerrainTags);
        if (observationTags is not null) hintTags.AddRange(observationTags);
        if (!string.IsNullOrWhiteSpace(observationBiomeHint)) hintTags.Add(observationBiomeHint);
        hintTags = hintTags
            .Select(t => t.Trim().ToLowerInvariant())
            .Where(t => t.Length > 0)
            .ToList();

        if (hintTags.Count > 0)
        {
            var templates = lookup.DocsOfKind("battlefieldTemplate");
            StoredDocument? best = null;
            var bestScore = 0;
            foreach (var doc in templates)
            {
                var tagsNode = SnapshotLookup.DocData(doc)["tags"];
                if (!ContentGuards.IsStringArray(tagsNode)) continue;
                var score = ContentGuards.StringArray(tagsNode)
                    .Count(tag => hintTags.Contains(tag.Trim().ToLowerInvariant()));
                if (score <= 0) continue;
                if (best is null || score > bestScore || (score == bestScore && string.CompareOrdinal(doc.Id, best.Id) < 0))
                {
                    best = doc;
                    bestScore = score;
                }
            }
            if (best is not null)
            {
                autoFilled.Add(new AutoFilledField(
                    "templateRef", AutoFillStrategy.ContentDefault,
                    ContentModel.SnapshotRef(snapshot, best), best.Digest));
                return ReadResult<StoredDocument>.Success(best);
            }
            autoFilled.Add(new AutoFilledField("templateRef.terrainTags", AutoFillStrategy.PolicyFallback));
        }

        var fallback = lookup.Document("battlefieldTemplate", "battlefieldTemplate:generic_field")
            ?? lookup.DocsOfKind("battlefieldTemplate").FirstOrDefault();
        if (fallback is null)
        {
            return ReadResult<StoredDocument>.Refused(new Refusal(
                "no_battlefield_templates",
                "The active content pack contains no battlefield templates."));
        }
        autoFilled.Add(new AutoFilledField(
            "templateRef", AutoFillStrategy.PolicyFallback,
            ContentModel.SnapshotRef(snapshot, fallback), fallback.Digest));
        return ReadResult<StoredDocument>.Success(fallback);
    }
}
