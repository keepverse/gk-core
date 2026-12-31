using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>Resolved document + rebound ref (blueprint `ResolvedDocument`).</summary>
public sealed record ResolvedDocument(StoredDocument Doc, ContentRef Ref);

/// <summary>
/// Snapshot-scoped lookup (blueprint `content-lookup.ts`): content-local refs
/// bind by kind/id to the active snapshot (re-bound on resolution);
/// caller-supplied forced refs must match snapshot version/digest.
/// </summary>
public sealed class SnapshotLookup
{
    readonly ContentPackSnapshot _snapshot;

    public SnapshotLookup(ContentPackSnapshot snapshot) => _snapshot = snapshot;

    public ContentPackSnapshot Snapshot => _snapshot;
    public string Version => _snapshot.Version;

    public StoredDocument? Document(string kind, string id) =>
        _snapshot.Documents.GetValueOrDefault(ContentModel.DocumentKey(kind, id));

    public IReadOnlyList<StoredDocument> DocsOfKind(string kind) =>
        _snapshot.Documents.Values
            .Where(d => d.Kind == kind)
            .OrderBy(d => d.Id, StringComparer.Ordinal)
            .ToArray();

    public ReadResult<ResolvedDocument> Local(JsonNode? node, IReadOnlyList<string>? allowedKinds = null, string contextLabel = "content reference")
    {
        if (!ContentGuards.IsContentRefShape(node, out var r))
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                "invalid_content_reference", $"{contextLabel} must be a content ref with kind, id and version."));
        }
        if (allowedKinds is not null && !allowedKinds.Contains(r!.Kind, StringComparer.Ordinal))
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                "invalid_content_reference",
                $"{contextLabel} has kind \"{r.Kind}\"; expected {string.Join(" or ", allowedKinds)}.",
                ContentStore.ContentResultDetails(("kind", r.Kind), ("expected", string.Join(",", allowedKinds)))));
        }
        var doc = Document(r!.Kind, r.Id);
        if (doc is null)
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                "invalid_content_reference",
                $"{contextLabel} points to missing content document {r.Kind}/{r.Id}.",
                ContentStore.ContentResultDetails(("kind", r.Kind), ("id", r.Id))));
        }
        return ReadResult<ResolvedDocument>.Success(new ResolvedDocument(doc, ContentModel.SnapshotRef(_snapshot, doc)));
    }

    public ReadResult<ResolvedDocument> Forced(
        JsonNode? node, IReadOnlyList<string> allowedKinds,
        string contextLabel = "content reference", string? notFoundCode = null, string? kindCode = null)
    {
        if (!ContentGuards.IsContentRefShape(node, out var r)
            || string.IsNullOrWhiteSpace(r!.Kind) || string.IsNullOrWhiteSpace(r.Id) || string.IsNullOrWhiteSpace(r.Version))
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                "invalid_content_ref", $"{contextLabel} must be a content ref with non-empty kind, id and version."));
        }
        if (!allowedKinds.Contains(r.Kind, StringComparer.Ordinal))
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                kindCode ?? "content_ref_kind_mismatch",
                $"{contextLabel} has kind \"{r.Kind}\"; expected {string.Join(" or ", allowedKinds)}.",
                ContentStore.ContentResultDetails(("kind", r.Kind), ("expected", string.Join(",", allowedKinds)))));
        }
        if (r.Version != _snapshot.Version)
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                "content_ref_version_mismatch",
                $"{contextLabel} targets pack version \"{r.Version}\" but the active snapshot is \"{_snapshot.Version}\". Re-resolve content or pin the matching pack version in contentPackPins.",
                ContentStore.ContentResultDetails(("expected", _snapshot.Version), ("actual", r.Version))));
        }
        var doc = Document(r.Kind, r.Id);
        if (doc is null)
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                notFoundCode ?? "unknown_content_ref",
                $"{contextLabel} references unknown {r.Kind}/{r.Id} in pack version \"{_snapshot.Version}\". Use listDocuments() to discover valid ids.",
                ContentStore.ContentResultDetails(("kind", r.Kind), ("id", r.Id), ("version", r.Version))));
        }
        if (r.Digest is not null && r.Digest != doc.Digest)
        {
            return ReadResult<ResolvedDocument>.Refused(new Refusal(
                "digest_mismatch",
                $"{contextLabel} digest for {r.Kind}/{r.Id} does not match the active snapshot document.",
                ContentStore.ContentResultDetails(("expected", doc.Digest), ("actual", r.Digest))));
        }
        return ReadResult<ResolvedDocument>.Success(new ResolvedDocument(doc, ContentModel.SnapshotRef(_snapshot, doc)));
    }

    public ReadResult<StoredDocument> Validate(StoredDocument doc, string? label = null)
    {
        var errors = ContentValidation.ValidateDocument(doc.Kind, doc.Id, doc.Data);
        if (errors.Count > 0)
        {
            var diagnostics = new JsonArray();
            foreach (var error in errors) diagnostics.Add(error);
            var details = new Dictionary<string, JsonNode?>(StringComparer.Ordinal)
            {
                ["kind"] = JsonValue.Create(doc.Kind),
                ["id"] = JsonValue.Create(doc.Id),
                ["diagnostics"] = diagnostics,
            };
            return ReadResult<StoredDocument>.Refused(new Refusal(
                "invalid_content_document",
                $"{label ?? $"Content document {doc.Kind}/{doc.Id}"} is malformed: {errors[0]}. Fix the pack via previewEdit/applyEdit before resolving.",
                details));
        }
        return ReadResult<StoredDocument>.Success(doc);
    }

    /// <summary>Document body as object (blueprint `docData`); non-object bodies read as empty.</summary>
    public static JsonObject DocData(StoredDocument doc) => doc.Data as JsonObject ?? new JsonObject();
}
