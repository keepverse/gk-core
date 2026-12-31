using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Content kinds (blueprint `CONTENT_KINDS` verbatim).</summary>
public static class ContentKinds
{
    public static readonly IReadOnlyList<string> All = new[]
    {
        "biome", "encounterZone", "mapProfile", "monster", "npc", "encounterDefinition",
        "battlefieldTemplate", "lootTable", "resultPolicy", "characterPreset", "ancestry",
        "class", "background", "item", "currency", "world",
    };

    public static bool IsContentKind(string? kind) => kind is not null && All.Contains(kind, StringComparer.Ordinal);
}

/// <summary>Fixture seed document (blueprint `FixtureDocumentSeed`).</summary>
public sealed record FixtureDocumentSeed(string Kind, string Id, JsonNode? Data, string? Title = null, int? SchemaVersion = null);

/// <summary>Stored document (blueprint `StoredDocument`).</summary>
public sealed record StoredDocument(string Kind, string Id, int SchemaVersion, JsonNode? Data, string Digest, string? Title = null);

/// <summary>Editable document record (blueprint `EditableDocumentRecord`).</summary>
public sealed record EditableDocumentRecord(int SchemaVersion, JsonNode? Data, string? Title = null);

/// <summary>
/// Immutable pack snapshot (blueprint `ContentPackSnapshot`): digests are
/// derived from document bodies; authoring creates a new snapshot instead of
/// mutating, so pinned refs from earlier versions stay resolvable.
/// </summary>
public sealed class ContentPackSnapshot
{
    public int SchemaVersion { get; init; }
    public string Id { get; init; } = "";
    public string Version { get; init; } = "";
    public string Digest { get; init; } = "";
    public string Integrity { get; init; } = "";
    public string License { get; init; } = "";
    public string Provenance { get; init; } = "";
    public IReadOnlyDictionary<string, StoredDocument> Documents { get; init; } =
        new Dictionary<string, StoredDocument>();
}

/// <summary>Snapshot build input (blueprint `SnapshotBuildInput`).</summary>
public sealed record SnapshotBuildInput(
    int SchemaVersion, string Id, string Version, string License, string Provenance,
    IReadOnlyList<StoredDocument> Documents);

/// <summary>
/// Snapshot model + digest derivation, ported 1:1 from blueprint
/// `content-model.ts`. Digests use the W2 canonical JSON (sorted keys), the
/// same canonicalization as blueprint `digestJson`.
/// </summary>
public static class ContentModel
{
    public static string DocumentKey(string kind, string id) => $"{kind}/{id}";

    public static string DocumentDigestOf(string kind, string id, int schemaVersion, JsonNode? data, string? title = null) =>
        ContentDigest.DigestJson(new JsonObject
        {
            ["kind"] = kind,
            ["id"] = id,
            ["title"] = title is null ? null : JsonValue.Create(title),
            ["schemaVersion"] = schemaVersion,
            ["data"] = data is null ? null : CanonicalJson.DeepClone(data),
        });

    public static ContentDocumentInfo DocumentInfoOf(StoredDocument doc, string version) => new(
        new ContentRef(doc.Kind, doc.Id, version, doc.Digest),
        doc.SchemaVersion,
        doc.Digest,
        doc.Title);

    public static ContentPackPin SnapshotPin(ContentPackSnapshot snapshot) =>
        new(snapshot.Id, snapshot.Version, snapshot.Digest, snapshot.Integrity);

    public static ContentPackManifest SnapshotManifest(ContentPackSnapshot snapshot) => new(
        snapshot.SchemaVersion, snapshot.Id, snapshot.Version, snapshot.Digest,
        snapshot.Integrity, snapshot.License, snapshot.Provenance);

    public static ContentRef SnapshotRef(ContentPackSnapshot snapshot, StoredDocument doc) =>
        new(doc.Kind, doc.Id, snapshot.Version, doc.Digest);

    public static ContentPackSnapshot BuildSnapshot(SnapshotBuildInput input)
    {
        var sorted = input.Documents
            .OrderBy(d => d.Kind, StringComparer.Ordinal)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ToArray();
        var documents = new Dictionary<string, StoredDocument>(StringComparer.Ordinal);
        var serialized = new JsonObject();
        foreach (var doc in sorted)
        {
            documents[DocumentKey(doc.Kind, doc.Id)] = doc;
            var byKind = serialized[doc.Kind] as JsonObject ?? new JsonObject();
            byKind[doc.Id] = new JsonObject
            {
                ["title"] = doc.Title is null ? null : JsonValue.Create(doc.Title),
                ["schemaVersion"] = doc.SchemaVersion,
                ["digest"] = doc.Digest,
                ["data"] = doc.Data is null ? null : CanonicalJson.DeepClone(doc.Data),
            };
            serialized[doc.Kind] = byKind;
        }

        var payload = new JsonObject
        {
            ["schemaVersion"] = input.SchemaVersion,
            ["id"] = input.Id,
            ["version"] = input.Version,
            ["license"] = input.License,
            ["provenance"] = input.Provenance,
            ["documents"] = serialized,
        };
        var digest = ContentDigest.DigestJson(payload);
        return new ContentPackSnapshot
        {
            SchemaVersion = input.SchemaVersion,
            Id = input.Id,
            Version = input.Version,
            Digest = digest,
            Integrity = ContentDigest.IntegrityFromDigest(digest),
            License = input.License,
            Provenance = input.Provenance,
            Documents = documents,
        };
    }

    public static IReadOnlyList<StoredDocument> StoredDocumentsFromSeeds(
        IReadOnlyList<FixtureDocumentSeed> seeds, int schemaVersion) =>
        seeds.Select(seed =>
        {
            var version = seed.SchemaVersion ?? schemaVersion;
            return new StoredDocument(
                seed.Kind, seed.Id, version,
                seed.Data is null ? null : CanonicalJson.DeepClone(seed.Data),
                DocumentDigestOf(seed.Kind, seed.Id, version, seed.Data, seed.Title),
                seed.Title);
        }).ToArray();

    /// <summary>kind → id → editable record (blueprint `editableRecordsOf`); digests recomputed on rebuild.</summary>
    public static Dictionary<string, Dictionary<string, EditableDocumentRecord>> EditableRecordsOf(ContentPackSnapshot snapshot)
    {
        var result = new Dictionary<string, Dictionary<string, EditableDocumentRecord>>(StringComparer.Ordinal);
        foreach (var doc in snapshot.Documents.Values
                     .OrderBy(d => d.Kind, StringComparer.Ordinal)
                     .ThenBy(d => d.Id, StringComparer.Ordinal))
        {
            if (!result.TryGetValue(doc.Kind, out var byKind))
            {
                byKind = new Dictionary<string, EditableDocumentRecord>(StringComparer.Ordinal);
                result[doc.Kind] = byKind;
            }
            byKind[doc.Id] = new EditableDocumentRecord(
                doc.SchemaVersion,
                doc.Data is null ? null : CanonicalJson.DeepClone(doc.Data),
                doc.Title);
        }
        return result;
    }

    public static IReadOnlyList<StoredDocument> StoredDocumentsFromEditable(
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, EditableDocumentRecord>> editable)
    {
        var docs = new List<StoredDocument>();
        foreach (var kind in editable.Keys.OrderBy(k => k, StringComparer.Ordinal))
        {
            foreach (var id in editable[kind].Keys.OrderBy(k => k, StringComparer.Ordinal))
            {
                var record = editable[kind][id];
                docs.Add(new StoredDocument(
                    kind, id, record.SchemaVersion, record.Data,
                    DocumentDigestOf(kind, id, record.SchemaVersion, record.Data, record.Title),
                    record.Title));
            }
        }
        return docs;
    }

    /// <summary>JSON-safe snapshot shape for host tooling (blueprint `serializeSnapshot`).</summary>
    public static JsonObject SerializeSnapshot(ContentPackSnapshot snapshot)
    {
        var documents = new JsonObject();
        foreach (var doc in snapshot.Documents.Values
                     .OrderBy(d => d.Kind, StringComparer.Ordinal)
                     .ThenBy(d => d.Id, StringComparer.Ordinal))
        {
            var byKind = documents[doc.Kind] as JsonObject ?? new JsonObject();
            var record = new JsonObject
            {
                ["schemaVersion"] = doc.SchemaVersion,
                ["data"] = doc.Data is null ? null : CanonicalJson.DeepClone(doc.Data),
            };
            if (doc.Title is not null) record["title"] = doc.Title;
            byKind[doc.Id] = record;
            documents[doc.Kind] = byKind;
        }
        return new JsonObject
        {
            ["schemaVersion"] = snapshot.SchemaVersion,
            ["id"] = snapshot.Id,
            ["version"] = snapshot.Version,
            ["license"] = snapshot.License,
            ["provenance"] = snapshot.Provenance,
            ["digest"] = snapshot.Digest,
            ["integrity"] = snapshot.Integrity,
            ["documents"] = documents,
        };
    }

    /// <summary>
    /// Reconstructs an immutable snapshot from host-stored JSON, verifying
    /// document digests, pack digest and integrity (blueprint
    /// `deserializeSnapshot`); tampered state refuses.
    /// </summary>
    public static ReadResult<ContentPackSnapshot> DeserializeSnapshot(JsonNode? raw)
    {
        ReadResult<ContentPackSnapshot> Refuse(string code, string message, Dictionary<string, JsonNode?>? details = null) =>
            ReadResult<ContentPackSnapshot>.Refused(new Refusal(code, message, details));

        if (raw is not JsonObject obj)
            return Refuse("invalid_snapshot_state", "Snapshot state must be a JSON object.");
        foreach (var field in new[] { "id", "version", "license", "provenance", "digest", "integrity" })
        {
            if (string.IsNullOrWhiteSpace(StrOf(obj, field)))
            {
                return Refuse("invalid_snapshot_state",
                    $"Snapshot state field \"{field}\" must be a non-empty string.");
            }
        }
        var id = obj["id"]!.GetValue<string>();
        var version = obj["version"]!.GetValue<string>();
        var license = obj["license"]!.GetValue<string>();
        var provenance = obj["provenance"]!.GetValue<string>();
        var digest = obj["digest"]!.GetValue<string>();
        var integrity = obj["integrity"]!.GetValue<string>();
        if (!ContentGuards.IsPositiveInteger(obj["schemaVersion"]))
            return Refuse("invalid_snapshot_state", "Snapshot state schemaVersion must be a positive integer.");
        var schemaVersion = (int)ContentGuards.FiniteNumber(obj["schemaVersion"])!.Value;
        if (obj["documents"] is not JsonObject documents)
            return Refuse("invalid_snapshot_state", "Snapshot state documents must be an object keyed by content kind and document id.");

        var docs = new List<StoredDocument>();
        foreach (var kind in documents.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal))
        {
            if (!ContentKinds.IsContentKind(kind))
            {
                return Refuse("invalid_snapshot_state",
                    $"Snapshot state contains unknown content kind \"{kind}\".");
            }
            if (documents[kind] is not JsonObject byId)
            {
                return Refuse("invalid_snapshot_state",
                    $"Snapshot state documents.{kind} must be an object keyed by document id.");
            }
            foreach (var docId in byId.Select(kv => kv.Key).OrderBy(k => k, StringComparer.Ordinal))
            {
                if (byId[docId] is not JsonObject record
                    || !ContentGuards.IsPositiveInteger(record["schemaVersion"])
                    || !ContentGuards.IsJsonValue(record["data"]))
                {
                    return Refuse("invalid_snapshot_state",
                        $"Snapshot state document {kind}/{docId} requires schemaVersion and a JSON data body.",
                        new Dictionary<string, JsonNode?>
                        {
                            ["kind"] = JsonValue.Create(kind),
                            ["id"] = JsonValue.Create(docId),
                        });
                }
                var title = StrOf(record, "title");
                if (record["title"] is not null && string.IsNullOrWhiteSpace(title))
                {
                    return Refuse("invalid_snapshot_state",
                        $"Snapshot state document {kind}/{docId} title must be a non-empty string when present.",
                        new Dictionary<string, JsonNode?>
                        {
                            ["kind"] = JsonValue.Create(kind),
                            ["id"] = JsonValue.Create(docId),
                        });
                }
                var docSchemaVersion = (int)ContentGuards.FiniteNumber(record["schemaVersion"])!.Value;
                docs.Add(new StoredDocument(
                    kind, docId, docSchemaVersion,
                    CanonicalJson.DeepClone(record["data"]),
                    DocumentDigestOf(kind, docId, docSchemaVersion, record["data"], title),
                    title));
            }
        }

        var snapshot = BuildSnapshot(new SnapshotBuildInput(schemaVersion, id, version, license, provenance, docs));
        if (snapshot.Digest != digest || snapshot.Integrity != integrity)
        {
            return Refuse("snapshot_integrity_mismatch",
                $"Snapshot {id} {version} digest/integrity does not match its documents; the stored pack state may be edited or corrupted.",
                new Dictionary<string, JsonNode?>
                {
                    ["expectedDigest"] = JsonValue.Create(snapshot.Digest),
                    ["actualDigest"] = JsonValue.Create(digest),
                });
        }
        return ReadResult<ContentPackSnapshot>.Success(snapshot);
    }

    static string? StrOf(JsonObject node, string field)
    {
        var value = node[field];
        return value is not null && CanonicalJson.KindOfPublic(value) == System.Text.Json.JsonValueKind.String
            ? value.GetValue<string>()
            : null;
    }

    /// <summary>Patch bump (blueprint `bumpPatchVersion`): `x.y.z` → `x.y.z+1`, else append `.1`.</summary>
    public static string BumpPatchVersion(string version)
    {
        var parts = version.Split('.');
        if (parts.Length == 3
            && int.TryParse(parts[0], out var major)
            && int.TryParse(parts[1], out var minor)
            && int.TryParse(parts[2], out var patch))
        {
            return $"{major}.{minor}.{patch + 1}";
        }
        return $"{version}.1";
    }
}
