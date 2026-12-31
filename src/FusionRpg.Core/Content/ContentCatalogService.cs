using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>ContentCatalogPort over the in-memory snapshot store (blueprint `catalog.ts`).</summary>
public sealed class ContentCatalogService : ContentCatalogPort
{
    public const int DefaultListLimit = 50;
    public const int MaxListLimit = 200;

    readonly ContentStore _store;

    public ContentCatalogService(ContentStore store) => _store = store;

    public Task<ReadResult<ContentPackManifest>> ResolvePackAsync(ContentPackPin pin)
    {
        if (string.IsNullOrWhiteSpace(pin.Id) || string.IsNullOrWhiteSpace(pin.Version) || string.IsNullOrWhiteSpace(pin.Digest))
        {
            return Task.FromResult(ReadResult<ContentPackManifest>.Refused(new Refusal(
                "invalid_pack_pin",
                "resolvePack requires a pin with non-empty id, version and digest (optional integrity).")));
        }
        var snapshot = _store.FindSnapshotByIdVersion(pin.Id, pin.Version);
        if (snapshot is null)
        {
            return Task.FromResult(ReadResult<ContentPackManifest>.Refused(new Refusal(
                "unknown_content_pack",
                $"Content pack \"{pin.Id}\" version \"{pin.Version}\" is not loaded in this catalog.",
                ContentStore.ContentResultDetails(("packId", pin.Id), ("version", pin.Version)))));
        }
        if (pin.Digest != snapshot.Digest)
        {
            return Task.FromResult(ReadResult<ContentPackManifest>.Refused(new Refusal(
                "pack_pin_mismatch",
                $"Pin digest for \"{pin.Id}\" {pin.Version} does not match the loaded snapshot.",
                ContentStore.ContentResultDetails(("expected", snapshot.Digest), ("actual", pin.Digest)))));
        }
        if (pin.Integrity is not null && pin.Integrity != snapshot.Integrity)
        {
            return Task.FromResult(ReadResult<ContentPackManifest>.Refused(new Refusal(
                "pack_pin_mismatch",
                $"Pin integrity for \"{pin.Id}\" {pin.Version} does not match the loaded snapshot.",
                ContentStore.ContentResultDetails(("expected", snapshot.Integrity), ("actual", pin.Integrity)))));
        }
        return Task.FromResult(ReadResult<ContentPackManifest>.Success(ContentModel.SnapshotManifest(snapshot)));
    }

    public Task<ReadResult<ContentDocumentInfo>> ResolveDocumentAsync(ContentRef contentRef)
    {
        var found = FindDocument(contentRef);
        return Task.FromResult(found.Ok
            ? ReadResult<ContentDocumentInfo>.Success(found.Value!.Info)
            : ReadResult<ContentDocumentInfo>.Refused(found.Refusal!));
    }

    public Task<ReadResult<ContentDocument>> ReadDocumentAsync(ContentRef contentRef)
    {
        var found = FindDocument(contentRef);
        return Task.FromResult(found.Ok
            ? ReadResult<ContentDocument>.Success(new ContentDocument(
                found.Value!.Info,
                found.Value!.Doc.Data is null ? null : CanonicalJson.DeepClone(found.Value!.Doc.Data)))
            : ReadResult<ContentDocument>.Refused(found.Refusal!));
    }

    public Task<ReadResult<IReadOnlyList<ContentDocumentInfo>>> ListDocumentsAsync(ContentListQuery query)
    {
        if (query.Limit is < 0)
        {
            return Task.FromResult(ReadResult<IReadOnlyList<ContentDocumentInfo>>.Refused(new Refusal(
                "invalid_query", "listDocuments limit must be a non-negative integer (bounded to 200).")));
        }
        var limit = query.Limit is null ? DefaultListLimit : Math.Min(query.Limit.Value, MaxListLimit);
        var snapshot = _store.CurrentSnapshot;
        if (query.PackId is not null && query.PackId != snapshot.Id)
            return Task.FromResult(ReadResult<IReadOnlyList<ContentDocumentInfo>>.Success(Array.Empty<ContentDocumentInfo>()));

        var docs = snapshot.Documents.Values
            .Where(doc => query.Kind is null || doc.Kind == query.Kind)
            .OrderBy(d => d.Kind, StringComparer.Ordinal)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .Take(limit)
            .Select(doc => ContentModel.DocumentInfoOf(doc, snapshot.Version))
            .ToArray();
        return Task.FromResult(ReadResult<IReadOnlyList<ContentDocumentInfo>>.Success(docs));
    }

    ReadResult<(StoredDocument Doc, ContentDocumentInfo Info)> FindDocument(ContentRef contentRef)
    {
        if (string.IsNullOrWhiteSpace(contentRef.Kind) || string.IsNullOrWhiteSpace(contentRef.Id)
            || string.IsNullOrWhiteSpace(contentRef.Version))
        {
            return ReadResult<(StoredDocument, ContentDocumentInfo)>.Refused(new Refusal(
                "invalid_content_ref",
                "resolveDocument/readDocument require a ref with non-empty kind, id and version (optional digest)."));
        }

        var snapshot = _store.FindSnapshotByIdVersion(_store.CurrentSnapshot.Id, contentRef.Version);
        StoredDocument? doc = snapshot is null ? null : _store.FindDocumentInSnapshot(snapshot, contentRef.Kind, contentRef.Id);
        doc ??= _store.FindOverlayDocument(contentRef.Kind, contentRef.Id, contentRef.Version);
        if (doc is null)
        {
            if (snapshot is null)
            {
                return ReadResult<(StoredDocument, ContentDocumentInfo)>.Refused(new Refusal(
                    "unknown_content_version",
                    $"Content pack version \"{contentRef.Version}\" is not loaded in this catalog.",
                    ContentStore.ContentResultDetails(("version", contentRef.Version))));
            }
            return ReadResult<(StoredDocument, ContentDocumentInfo)>.Refused(new Refusal(
                "document_not_found",
                $"Content document {contentRef.Kind}/{contentRef.Id} was not found in pack version \"{contentRef.Version}\". Use listDocuments() to discover available documents.",
                ContentStore.ContentResultDetails(("kind", contentRef.Kind), ("id", contentRef.Id), ("version", contentRef.Version))));
        }
        if (contentRef.Digest is not null && contentRef.Digest != doc.Digest)
        {
            return ReadResult<(StoredDocument, ContentDocumentInfo)>.Refused(new Refusal(
                "digest_mismatch",
                $"Document {contentRef.Kind}/{contentRef.Id} digest does not match the pinned ref digest.",
                ContentStore.ContentResultDetails(("expected", doc.Digest), ("actual", contentRef.Digest))));
        }
        var version = snapshot?.Version ?? contentRef.Version;
        return ReadResult<(StoredDocument, ContentDocumentInfo)>.Success(
            (doc, ContentModel.DocumentInfoOf(doc, version)));
    }
}
