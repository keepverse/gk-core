using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// CharacterCreationContentResolverPort implementation (W10 T10.5b gap close):
/// deterministic pinned-content character preset resolution from <c>characterPreset</c>
/// documents, matching name/concept/ancestry/class/tone hints, seeded auto-fill/tie
/// break with audit trail, validating selected ancestry/class/background refs.
/// </summary>
public static class CharacterPresetResolver
{
    static ReadResult<ResolvedCharacterPreset> Refused(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
        ReadResult<ResolvedCharacterPreset>.Refused(new Refusal(code, message, details));

    static string? Str(JsonObject obj, string key) =>
        obj[key] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string? Trimmed(JsonObject obj, string key)
    {
        var s = Str(obj, key)?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    static IReadOnlyList<string> Strings(JsonObject obj, string key) =>
        obj[key] is JsonArray arr
            ? arr.OfType<JsonValue>().Select(v => v.TryGetValue<string>(out var s) ? s : null)
                .Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s!).ToArray()
            : Array.Empty<string>();

    static string Norm(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var text = value.Normalize(System.Text.NormalizationForm.FormKD);
        text = Regex.Replace(text, "[\u0300-\u036f]", "");
        text = text.ToLowerInvariant();
        text = Regex.Replace(text, @"[^\p{L}\p{N}]+", " ");
        return text.Trim();
    }

    static string NormId(string? id)
    {
        var norm = Norm(id);
        var colon = norm.IndexOf(':');
        return colon >= 0 ? norm[(colon + 1)..].Trim() : norm;
    }

    static bool ExactOrId(string hint, string? value) =>
        hint.Length > 0 && value is not null && (Norm(value) == hint || NormId(value) == hint);

    static bool ContainsPhrase(string haystack, string needle) =>
        needle.Length > 0 && (" " + haystack + " ").Contains(" " + needle + " ", StringComparison.Ordinal);

    static bool MatchesReferenceOption(string hint, string? refId, SnapshotLookup lookup)
    {
        if (string.IsNullOrEmpty(hint) || string.IsNullOrEmpty(refId)) return false;
        if (ExactOrId(hint, refId)) return true;
        var doc = lookup.Document(refId.Split(':')[0], refId);
        if (doc is null) return false;
        var data = SnapshotLookup.DocData(doc);
        var labels = new List<string>();
        if (Trimmed(data, "title") is string t) labels.Add(t);
        if (Trimmed(data, "name") is string n) labels.Add(n);
        if (Trimmed(data, "id") is string idValue) labels.Add(idValue);
        labels.AddRange(Strings(data, "aliases"));
        labels.AddRange(Strings(data, "tags"));
        return labels.Any(l => ExactOrId(hint, l));
    }

    static (int Score, bool MatchedName, bool MatchedConcept, bool MatchedAncestry, bool MatchedClass, bool MatchedTone) ScoreDoc(
        StoredDocument doc, JsonObject data, CharacterCreationPreset preset, SnapshotLookup lookup)
    {
        var nameN = Norm(preset.Name);
        var conceptN = Norm(preset.Concept);
        var ancestryN = Norm(preset.AncestryHint);
        var classN = Norm(preset.ClassHint);
        var toneN = Norm(preset.Tone);

        var labels = new List<string>();
        var title = Trimmed(data, "title");
        var name = Trimmed(data, "name");
        var id = Trimmed(data, "id");
        if (title is not null) labels.Add(title);
        if (name is not null) labels.Add(name);
        if (id is not null) labels.Add(id);
        if (Trimmed(data, "concept") is string concept) labels.Add(concept);
        labels.AddRange(Strings(data, "aliases"));
        labels.AddRange(Strings(data, "tones"));
        var docConcept = Trimmed(data, "concept") ?? "";
        var conceptNComp = Norm(docConcept);
        var aliasN = Strings(data, "aliases").Select(Norm).ToArray();
        var toneNComp = Strings(data, "tones").Select(Norm).ToArray();
        var ancestryId = Trimmed(data, "ancestryId");
        var classId = Trimmed(data, "classId");
        var backgroundId = Trimmed(data, "backgroundId");

        var score = 0;
        bool matchedName = false, matchedConcept = false, matchedAncestry = false, matchedClass = false, matchedTone = false;
        if (nameN.Length > 0)
        {
            if (ExactOrId(nameN, id) || ExactOrId(nameN, title) || ExactOrId(nameN, name) || aliasN.Any(a => a == nameN))
            {
                score += 100; matchedName = true;
            }
            else if (ContainsPhrase(conceptNComp, nameN) || aliasN.Any(a => a.Length > 0 && (ContainsPhrase(a, nameN) || ContainsPhrase(nameN, a))))
            {
                score += 30; matchedName = true;
            }
        }
        if (conceptN.Length > 0)
        {
            if (conceptN == conceptNComp || ExactOrId(conceptN, title) || ExactOrId(conceptN, name) || aliasN.Any(a => a == conceptN))
            {
                score += 50; matchedConcept = true;
            }
            else
            {
                var tokens = conceptN.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var overlap = tokens.Count(t => t.Length > 1 && (ContainsPhrase(conceptNComp, t) || aliasN.Any(a => ContainsPhrase(a, t))));
                if (overlap > 0) { score += Math.Min(40, overlap * 10); matchedConcept = true; }
            }
        }
        if (ancestryN.Length > 0)
        {
            if (MatchesReferenceOption(ancestryN, ancestryId, lookup) || ExactOrId(ancestryN, ancestryId))
            {
                score += 30; matchedAncestry = true;
            }
        }
        if (classN.Length > 0)
        {
            if (MatchesReferenceOption(classN, classId, lookup) || ExactOrId(classN, classId))
            {
                score += 30; matchedClass = true;
            }
        }
        if (toneN.Length > 0)
        {
            if (toneNComp.Any(t => t == toneN) || ContainsPhrase(conceptNComp, toneN) || aliasN.Any(a => ContainsPhrase(a, toneN)))
            {
                score += 20; matchedTone = true;
            }
        }
        _ = backgroundId;
        _ = labels;
        return (score, matchedName, matchedConcept, matchedAncestry, matchedClass, matchedTone);
    }

    static string StrategyName(AutoFillStrategy strategy) => strategy switch
    {
        AutoFillStrategy.ContentDefault => "content-default",
        AutoFillStrategy.RulesDefault => "rules-default",
        AutoFillStrategy.PartyScaling => "party-scaling",
        AutoFillStrategy.SeededChoice => "seeded-choice",
        _ => "policy-fallback",
    };

    public static ReadResult<ResolvedCharacterPreset> ResolveCharacterPresetContent(
        ContentStore store, CharacterCreationPreset preset, ContentResolutionContext context)
    {
        if (string.IsNullOrWhiteSpace(context.RequestId))
            return Refused("invalid_resolution_context",
                "resolveCharacterPreset requires a ContentResolutionContext with a non-empty requestId.");
        if (preset is null)
            return Refused("invalid_character_preset", "CharacterCreationPreset is required.");
        var pinned = ContentStore.ResolvePinnedSnapshot(store, context.PackPins);
        if (!pinned.Ok) return ReadResult<ResolvedCharacterPreset>.Refused(pinned.Refusal!);
        var (snapshot, pin) = pinned.Value!;
        var lookup = new SnapshotLookup(snapshot);
        var presetDocs = lookup.DocsOfKind("characterPreset");
        if (presetDocs.Count == 0)
            return Refused("no_character_presets", "The active content pack contains no characterPreset documents.");

        var displayInput = (preset.Name ?? "").Trim();
        var displayName = displayInput.Length > 0 ? displayInput : "Adventurer";
        var autoFilled = new List<AutoFilledField>();
        if (displayInput.Length == 0)
            autoFilled.Add(new AutoFilledField("displayName", AutoFillStrategy.RulesDefault));

        var scored = new List<(StoredDocument Doc, JsonObject Data, int Score, bool Name, bool Concept, bool Ancestry, bool Class, bool Tone)>();
        foreach (var doc in presetDocs)
        {
            var data = SnapshotLookup.DocData(doc);
            var s = ScoreDoc(doc, data, preset, lookup);
            scored.Add((doc, data, s.Score, s.MatchedName, s.MatchedConcept, s.MatchedAncestry, s.MatchedClass, s.MatchedTone));
        }

        var selectorFields = new List<(string Field, string Hint, bool AnyMatch)>();
        if (!string.IsNullOrWhiteSpace(preset.Concept) && Norm(preset.Concept).Length > 0)
            selectorFields.Add(("concept", preset.Concept!.Trim(), scored.Any(s => s.Concept)));
        if (!string.IsNullOrWhiteSpace(preset.AncestryHint) && Norm(preset.AncestryHint).Length > 0)
            selectorFields.Add(("ancestryHint", preset.AncestryHint!.Trim(), scored.Any(s => s.Ancestry)));
        if (!string.IsNullOrWhiteSpace(preset.ClassHint) && Norm(preset.ClassHint).Length > 0)
            selectorFields.Add(("classHint", preset.ClassHint!.Trim(), scored.Any(s => s.Class)));
        if (!string.IsNullOrWhiteSpace(preset.Tone) && Norm(preset.Tone).Length > 0)
            selectorFields.Add(("tone", preset.Tone!.Trim(), scored.Any(s => s.Tone)));
        var unknown = selectorFields.FirstOrDefault(f => !f.AnyMatch);
        if (unknown.Field is not null)
        {
            var available = new JsonArray();
            foreach (var doc in presetDocs) available.Add(doc.Id);
            return Refused("unknown_character_preset",
                $"No characterPreset matches {unknown.Field} \"{unknown.Hint}\". Use listDocuments({{ kind: \"characterPreset\" }}) or omit the hint to auto-fill.",
                new Dictionary<string, JsonNode?>
                {
                    ["field"] = JsonValue.Create(unknown.Field),
                    ["hint"] = JsonValue.Create(unknown.Hint),
                    ["available"] = available,
                });
        }

        var maxScore = scored.Max(s => s.Score);
        List<(StoredDocument Doc, JsonObject Data, int Score, bool Name, bool Concept, bool Ancestry, bool Class, bool Tone)> top;
        var selectedBySeed = false;
        if (maxScore <= 0)
        {
            // No hint or name matched any preset: deterministic seeded choice with audit.
            top = scored;
            selectedBySeed = true;
        }
        else
        {
            top = scored.Where(s => s.Score == maxScore).ToList();
            if (top.Count > 1) selectedBySeed = true;
        }

        var seedRef = !string.IsNullOrWhiteSpace(context.SeedRef)
            ? context.SeedRef!
            : ForgeRandom.DeriveSeedRef(new string?[] { context.CampaignId, context.RequestId });
        StoredDocument chosen;
        JsonObject chosenData;
        if (selectedBySeed)
        {
            var rng = new HashDeterministicRandom(seedRef);
            var topSorted = top.OrderBy(t => t.Doc.Id, StringComparer.Ordinal).ToList();
            var key = "pick:" + string.Join(",", topSorted.Select(t => t.Doc.Id));
            var roll = rng.Roll01("character.preset", key);
            var index = Math.Min(topSorted.Count - 1, (int)Math.Floor(roll * topSorted.Count));
            if (index < 0) index = 0;
            chosen = topSorted[index].Doc;
            chosenData = topSorted[index].Data;
        }
        else
        {
            chosen = top[0].Doc;
            chosenData = top[0].Data;
        }

        var valid = lookup.Validate(chosen, $"Character preset {chosen.Id}");
        if (!valid.Ok) return ReadResult<ResolvedCharacterPreset>.Refused(valid.Refusal!);

        if (selectedBySeed)
        {
            var chosenRef = ContentModel.SnapshotRef(snapshot, chosen);
            // The world resolver uses default seedRef audit only when derived; here the chosen
            // preset itself is the seeded pick, recorded in the same audit trail.
            autoFilled.Add(new AutoFilledField("presetRef", AutoFillStrategy.SeededChoice, chosenRef, chosen.Digest));
        }

        int level;
        if (chosenData["level"] is JsonValue lv && lv.TryGetValue<double>(out var ld) && double.IsFinite(ld) && ld >= 1 && ld == Math.Floor(ld))
        {
            level = (int)ld;
        }
        else
        {
            level = 1;
            autoFilled.Add(new AutoFilledField("level", AutoFillStrategy.RulesDefault));
        }

        var selectedRefs = new List<ContentRef>();
        if (chosenData["selectedContentRefs"] is JsonArray refArray && refArray.Count > 0)
        {
            foreach (var refNode in refArray)
            {
                var resolved = lookup.Local(refNode, new[] { "ancestry", "class", "background" }, "character preset selectedContentRefs");
                if (!resolved.Ok) return ReadResult<ResolvedCharacterPreset>.Refused(resolved.Refusal!);
                selectedRefs.Add(resolved.Value!.Ref);
            }
        }
        else
        {
            foreach (var (kind, field) in new[] { ("ancestry", "ancestryId"), ("class", "classId"), ("background", "backgroundId") })
            {
                if (Trimmed(chosenData, field) is not string id) continue;
                var resolved = lookup.Local(new JsonObject
                {
                    ["kind"] = kind, ["id"] = id, ["version"] = snapshot.Version,
                }, new[] { kind }, $"character preset {field}");
                if (!resolved.Ok) return ReadResult<ResolvedCharacterPreset>.Refused(resolved.Refusal!);
                selectedRefs.Add(resolved.Value!.Ref);
            }
        }

        var ancestryId = Trimmed(chosenData, "ancestryId");
        var classId = Trimmed(chosenData, "classId");
        var backgroundId = Trimmed(chosenData, "backgroundId");
        var digestParts = new JsonObject
        {
            ["kind"] = "resolvedCharacterPreset",
            ["displayName"] = displayName,
            ["preset"] = chosen.Id,
            ["presetDigest"] = chosen.Digest,
            ["level"] = level,
            ["ancestryId"] = ancestryId,
            ["classId"] = classId,
            ["backgroundId"] = backgroundId,
            ["selectedContentRefs"] = new JsonArray(selectedRefs.Select(r => (JsonNode?)new JsonObject
            {
                ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version, ["digest"] = r.Digest,
            }).ToArray()),
        };
        var contentDigest = ContentDigest.DigestJson(digestParts);
        return ReadResult<ResolvedCharacterPreset>.Success(new ResolvedCharacterPreset(
            DisplayName: displayName,
            Level: level,
            SelectedContentRefs: selectedRefs,
            ContentDigest: contentDigest,
            AutoFilled: autoFilled,
            PresetRef: ContentModel.SnapshotRef(snapshot, chosen),
            AncestryId: ancestryId,
            ClassId: classId,
            BackgroundId: backgroundId));
    }
}
