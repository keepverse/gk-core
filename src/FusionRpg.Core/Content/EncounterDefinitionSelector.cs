using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Definition selection + default battlefield/policy/loot refs (blueprint `encounter-definition.ts`).</summary>
public static class EncounterDefinitionSelector
{
    public static ReadResult<StoredDocument> SelectDefinition(
        SnapshotLookup lookup, ContentPackSnapshot snapshot,
        StoredDocument zoneDoc, StoredDocument biomeDoc,
        ParsedEncounterRequest req, List<AutoFilledField> autoFilled)
    {
        ReadResult<StoredDocument> Refuse(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
            ReadResult<StoredDocument>.Refused(new Refusal(code, message, details));

        if (req.DefinitionRefRaw is not null)
        {
            var forced = lookup.Forced(req.DefinitionRefRaw, new[] { "encounterDefinition" },
                contextLabel: "definitionRef", notFoundCode: "unknown_encounter_definition", kindCode: "invalid_encounter_definition");
            if (!forced.Ok) return ReadResult<StoredDocument>.Refused(forced.Refusal!);
            var validForced = lookup.Validate(forced.Value!.Doc, $"Encounter definition {forced.Value.Doc.Id}");
            return validForced.Ok
                ? ReadResult<StoredDocument>.Success(validForced.Value!)
                : ReadResult<StoredDocument>.Refused(validForced.Refusal!);
        }

        var definitions = lookup.DocsOfKind("encounterDefinition");
        if (definitions.Count == 0)
            return Refuse("no_encounter_definitions", "The active content pack contains no encounter definitions.");

        if (req.DefinitionHint is not null)
        {
            var target = EncounterZoneSelector.Normalize(req.DefinitionHint);
            var looseTarget = System.Text.RegularExpressions.Regex.Replace(target, "[_\\-]+", " ");
            var matched = definitions.FirstOrDefault(doc =>
            {
                var data = SnapshotLookup.DocData(doc);
                var tags = ContentGuards.IsStringArray(data["tags"]) ? ContentGuards.StringArray(data["tags"]) : Array.Empty<string>();
                var candidates = new List<string>
                {
                    doc.Id,
                    doc.Id.Contains(':') ? doc.Id[(doc.Id.IndexOf(':') + 1)..] : doc.Id,
                    ContentGuards.Str(data, "title") ?? "",
                };
                candidates.AddRange(tags);
                return candidates.Any(c =>
                    EncounterZoneSelector.Normalize(c) == target
                    || System.Text.RegularExpressions.Regex.Replace(EncounterZoneSelector.Normalize(c), "[_\\-]+", " ") == looseTarget);
            });
            if (matched is null)
            {
                var available = new JsonArray();
                foreach (var doc in definitions) available.Add(doc.Id);
                return Refuse("unknown_encounter_definition",
                    $"Unknown definitionHint \"{req.DefinitionHint}\". Use an encounterDefinition id/title/tag or omit it.",
                    new Dictionary<string, JsonNode?>
                    {
                        ["hint"] = JsonValue.Create(req.DefinitionHint),
                        ["available"] = available,
                    });
            }
            var validHint = lookup.Validate(matched, $"Encounter definition {matched.Id}");
            return validHint.Ok
                ? ReadResult<StoredDocument>.Success(validHint.Value!)
                : ReadResult<StoredDocument>.Refused(validHint.Refusal!);
        }

        var scored = new List<(StoredDocument Doc, int Score, double Weight)>();
        var zoneId = zoneDoc.Id;
        var biomeId = biomeDoc.Id;
        foreach (var doc in definitions)
        {
            var data = SnapshotLookup.DocData(doc);
            int score;
            if (data["zoneRefs"] is JsonArray zoneRefs)
            {
                if (!zoneRefs.Any(r => r is JsonObject ro && ContentGuards.Str(ro, "id") == zoneId)) continue;
                score = 100;
            }
            else if (data["biomeRefs"] is JsonArray biomeRefs)
            {
                if (!biomeRefs.Any(r => r is JsonObject ro && ContentGuards.Str(ro, "id") == biomeId)) continue;
                score = 50;
            }
            else
            {
                score = 10;
            }
            var weightNode = ContentGuards.FiniteNumber(data["weight"]);
            var weight = weightNode is > 0 ? weightNode.Value : 0;
            scored.Add((doc, score, weight));
        }
        if (scored.Count == 0)
        {
            return Refuse("no_encounter_definitions",
                $"No encounter definition applies to zone {zoneId} / biome {biomeId}.");
        }

        var candidates = scored;
        var intentFallback = false;
        if (req.Intent is not null)
        {
            var withIntent = scored.Where(e => ContentGuards.Str(SnapshotLookup.DocData(e.Doc), "intent") == req.Intent).ToList();
            if (withIntent.Count > 0) candidates = withIntent;
            else intentFallback = true;
        }
        else
        {
            var zoneDefault = SnapshotLookup.DocData(zoneDoc)["defaultEncounterDefinitionRef"];
            if (zoneDefault is JsonObject zd && ContentGuards.Str(zd, "id") is { } defaultId)
            {
                var preferred = scored.FirstOrDefault(e => e.Doc.Id == defaultId);
                if (preferred.Doc is not null) candidates = new List<(StoredDocument, int, double)> { preferred };
            }
        }

        candidates.Sort((a, b) =>
        {
            if (a.Score != b.Score) return b.Score.CompareTo(a.Score);
            if (a.Weight != b.Weight) return b.Weight.CompareTo(a.Weight);
            return string.CompareOrdinal(a.Doc.Id, b.Doc.Id);
        });
        var chosen = candidates[0];
        var valid = lookup.Validate(chosen.Doc, $"Encounter definition {chosen.Doc.Id}");
        if (!valid.Ok) return ReadResult<StoredDocument>.Refused(valid.Refusal!);
        if (intentFallback)
            autoFilled.Add(new AutoFilledField("encounter.intent", AutoFillStrategy.PolicyFallback));
        autoFilled.Add(new AutoFilledField(
            "definitionRef",
            chosen.Score >= 50 ? AutoFillStrategy.ContentDefault : AutoFillStrategy.PolicyFallback,
            ContentModel.SnapshotRef(snapshot, chosen.Doc),
            chosen.Doc.Digest));
        return ReadResult<StoredDocument>.Success(chosen.Doc);
    }

    public static ReadResult<(ContentRef Ref, StoredDocument Doc)> ResolveDefinitionRef(
        SnapshotLookup lookup, ContentPackSnapshot snapshot, string kind,
        JsonNode? fromDefinition, JsonNode? fromZone, JsonNode? fromBiome,
        string path, List<AutoFilledField> autoFilled, string fallbackId)
    {
        var candidates = new[]
        {
            (Value: fromDefinition, Source: "definition"),
            (Value: fromZone, Source: "zone"),
            (Value: fromBiome, Source: "biome"),
        };
        foreach (var (value, source) in candidates)
        {
            if (value is null) continue;
            var resolved = lookup.Local(value, new[] { kind }, $"{path} ({source})");
            if (!resolved.Ok) return ReadResult<(ContentRef, StoredDocument)>.Refused(resolved.Refusal!);
            var valid = lookup.Validate(resolved.Value!.Doc, $"{kind} {resolved.Value.Doc.Id}");
            if (!valid.Ok) return ReadResult<(ContentRef, StoredDocument)>.Refused(valid.Refusal!);
            if (source != "definition")
            {
                autoFilled.Add(new AutoFilledField(
                    path, AutoFillStrategy.ContentDefault,
                    resolved.Value.Ref, resolved.Value.Doc.Digest));
            }
            return ReadResult<(ContentRef, StoredDocument)>.Success((resolved.Value.Ref, resolved.Value.Doc));
        }

        var fallback = lookup.Document(kind, fallbackId) ?? lookup.DocsOfKind(kind).FirstOrDefault();
        if (fallback is null)
        {
            return ReadResult<(ContentRef, StoredDocument)>.Refused(new Refusal(
                $"no_{kind}", $"No {kind} is available for encounter resolution and no fallback exists."));
        }
        var validFallback = lookup.Validate(fallback, $"{kind} {fallback.Id}");
        if (!validFallback.Ok) return ReadResult<(ContentRef, StoredDocument)>.Refused(validFallback.Refusal!);
        var fallbackRef = ContentModel.SnapshotRef(snapshot, fallback);
        autoFilled.Add(new AutoFilledField(
            path, AutoFillStrategy.PolicyFallback, fallbackRef, fallback.Digest));
        return ReadResult<(ContentRef, StoredDocument)>.Success((fallbackRef, fallback));
    }

    public static ReadResult<IReadOnlyList<ContentRef>> ResolveLootRefs(
        SnapshotLookup lookup, ContentPackSnapshot snapshot,
        JsonNode? fromDefinition, JsonNode? fromZone,
        List<AutoFilledField> autoFilled, string fallbackId)
    {
        ReadResult<IReadOnlyList<ContentRef>> ResolveList(JsonNode? raw, string label)
        {
            if (raw is not JsonArray arr || arr.Count == 0)
                return ReadResult<IReadOnlyList<ContentRef>>.Success(Array.Empty<ContentRef>());
            var refs = new List<ContentRef>();
            foreach (var item in arr)
            {
                var resolved = lookup.Local(item, new[] { "lootTable" }, label);
                if (!resolved.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(resolved.Refusal!);
                var valid = lookup.Validate(resolved.Value!.Doc, $"Loot table {resolved.Value.Doc.Id}");
                if (!valid.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(valid.Refusal!);
                if (refs.All(r => r.Id != resolved.Value.Ref.Id)) refs.Add(resolved.Value.Ref);
            }
            return ReadResult<IReadOnlyList<ContentRef>>.Success(refs);
        }

        var defList = ResolveList(fromDefinition, "encounter definition lootTableRefs");
        if (!defList.Ok) return defList;
        if (defList.Value!.Count > 0) return defList;

        var zoneList = ResolveList(fromZone, "encounter zone lootTableRefs");
        if (!zoneList.Ok) return zoneList;
        if (zoneList.Value!.Count > 0)
        {
            autoFilled.Add(new AutoFilledField("lootTableRefs", AutoFillStrategy.ContentDefault));
            return zoneList;
        }

        var fallback = lookup.Document("lootTable", fallbackId) ?? lookup.DocsOfKind("lootTable").FirstOrDefault();
        if (fallback is null)
        {
            return ReadResult<IReadOnlyList<ContentRef>>.Refused(new Refusal(
                "no_loot_tables", "No loot table is available for encounter resolution and no fallback exists."));
        }
        var validFallback = lookup.Validate(fallback, $"Loot table {fallback.Id}");
        if (!validFallback.Ok) return ReadResult<IReadOnlyList<ContentRef>>.Refused(validFallback.Refusal!);
        var fallbackRef = ContentModel.SnapshotRef(snapshot, fallback);
        autoFilled.Add(new AutoFilledField(
            "lootTableRefs", AutoFillStrategy.PolicyFallback, fallbackRef, fallback.Digest));
        return ReadResult<IReadOnlyList<ContentRef>>.Success(new[] { fallbackRef });
    }

    public static string FindDefaultPolicyId(SnapshotLookup lookup, string outcome)
    {
        var policies = lookup.DocsOfKind("resultPolicy");
        var matching = policies.FirstOrDefault(doc => ContentGuards.Str(SnapshotLookup.DocData(doc), "outcome") == outcome);
        return matching?.Id ?? policies.FirstOrDefault()?.Id ?? "resultPolicy:standard_victory";
    }
}
