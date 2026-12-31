using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Core.Content;

/// <summary>
/// In-memory content pack store (blueprint `content-store.ts`): immutable
/// snapshots plus a derived-world overlay for compiled `world` documents.
/// No filesystem/DB/network access.
/// </summary>
public sealed class ContentStore
{
    readonly List<ContentPackSnapshot> _snapshots = new List<ContentPackSnapshot>();
    readonly List<(string Version, StoredDocument Doc)> _overlayWorlds = new List<(string Version, StoredDocument Doc)>();

    /// <summary>Default starts at fixture pack v0; host tooling may restore a snapshot history.</summary>
    public ContentStore(IReadOnlyList<ContentPackSnapshot>? initialSnapshots = null)
    {
        if (initialSnapshots is { Count: > 0 })
        {
            _snapshots.AddRange(initialSnapshots);
        }
        else
        {
            _snapshots.Add(BuildFixtureSnapshot());
        }
    }

    static ContentPackSnapshot BuildFixtureSnapshot() => ContentModel.BuildSnapshot(new SnapshotBuildInput(
        1,
        ContentFixtures.FixturePackId,
        ContentFixtures.FixturePackVersion,
        ContentFixtures.FixturePackLicense,
        ContentFixtures.FixturePackProvenance,
        ContentModel.StoredDocumentsFromSeeds(ContentFixtures.CreateFixturePackSeeds(), 1)));

    public ContentPackSnapshot CurrentSnapshot =>
        _snapshots.Count == 0 ? throw new InvalidOperationException("ContentStore has no snapshot") : _snapshots[^1];

    public IReadOnlyList<ContentPackSnapshot> Snapshots => _snapshots;

    /// <summary>Deterministic pin of the built-in fixture pack v0 (blueprint `FIXTURE_PACK_PIN`).</summary>
    public static ContentPackPin FixturePackPin { get; } =
        ContentModel.SnapshotPin(new ContentStore().CurrentSnapshot);

    public ContentPackSnapshot? FindSnapshotByIdVersion(string id, string version) =>
        _snapshots.FirstOrDefault(s => s.Id == id && s.Version == version);

    public void CommitSnapshot(ContentPackSnapshot snapshot) => _snapshots.Add(snapshot);

    /// <summary>Pops the last committed authoring snapshot; undefined when only the base pack remains.</summary>
    public ContentPackSnapshot? UndoLastSnapshot()
    {
        if (_snapshots.Count <= 1) return null;
        _snapshots.RemoveAt(_snapshots.Count - 1);
        return CurrentSnapshot;
    }

    public void RegisterWorldDocument(string version, StoredDocument doc)
    {
        var exists = _overlayWorlds.Any(item =>
            item.Version == version
            && item.Doc.Kind == doc.Kind
            && item.Doc.Id == doc.Id
            && item.Doc.Digest == doc.Digest
            && item.Doc.Title == doc.Title
            && CanonicalJson.Serialize(item.Doc.Data) == CanonicalJson.Serialize(doc.Data));
        if (!exists) _overlayWorlds.Add((version, doc));
    }

    public StoredDocument? FindOverlayDocument(string kind, string id, string version, string? digest = null)
    {
        StoredDocument? last = null;
        foreach (var entry in _overlayWorlds)
        {
            if (entry.Doc.Kind == kind && entry.Doc.Id == id && entry.Version == version
                && (digest is null || entry.Doc.Digest == digest))
            {
                last = entry.Doc;
            }
        }
        return last;
    }

    public StoredDocument? FindDocumentInSnapshot(ContentPackSnapshot snapshot, string kind, string id) =>
        snapshot.Documents.GetValueOrDefault(ContentModel.DocumentKey(kind, id));

    /// <summary>
    /// Resolves pinned snapshot (blueprint `resolvePinnedSnapshot`): absent or
    /// empty pins choose the current snapshot; mismatches refuse by name.
    /// </summary>
    public static ReadResult<(ContentPackSnapshot Snapshot, ContentPackPin Pin)> ResolvePinnedSnapshot(
        ContentStore store, IReadOnlyList<ContentPackPin>? pins)
    {
        if (pins is null || pins.Count == 0)
        {
            var current = store.CurrentSnapshot;
            return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Success((current, ContentModel.SnapshotPin(current)));
        }

        ContentPackSnapshot? chosen = null;
        foreach (var pin in pins)
        {
            if (string.IsNullOrWhiteSpace(pin.Id) || string.IsNullOrWhiteSpace(pin.Version) || string.IsNullOrWhiteSpace(pin.Digest))
            {
                return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Refused(new Refusal(
                    "invalid_pack_pin",
                    "Each content pack pin must have non-empty string id, version and digest (optional string integrity)."));
            }
            var snapshot = store.FindSnapshotByIdVersion(pin.Id, pin.Version);
            if (snapshot is null)
            {
                return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Refused(new Refusal(
                    "unknown_content_pack",
                    $"Content pack \"{pin.Id}\" version \"{pin.Version}\" is not available in this in-memory catalog.",
                    ContentResultDetails(("packId", pin.Id), ("version", pin.Version))));
            }
            if (snapshot.Digest != pin.Digest)
            {
                return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Refused(new Refusal(
                    "pack_pin_mismatch",
                    $"Content pack pin digest does not match pack \"{pin.Id}\" {pin.Version}; use the digest returned by resolvePack/previewEdit.",
                    ContentResultDetails(("packId", pin.Id), ("version", pin.Version), ("expected", snapshot.Digest), ("actual", pin.Digest))));
            }
            if (pin.Integrity is not null && pin.Integrity != snapshot.Integrity)
            {
                return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Refused(new Refusal(
                    "pack_pin_mismatch",
                    $"Content pack pin integrity does not match pack \"{pin.Id}\" {pin.Version}.",
                    ContentResultDetails(("packId", pin.Id), ("version", pin.Version), ("expected", snapshot.Integrity), ("actual", pin.Integrity))));
            }
            if (chosen is null)
            {
                chosen = snapshot;
            }
            else if (chosen.Digest != snapshot.Digest)
            {
                return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Refused(new Refusal(
                    "contradicted_pack_pins",
                    "contentPackPins reference two different snapshots of the same content pack.",
                    ContentResultDetails(("first", chosen.Digest), ("second", snapshot.Digest))));
            }
        }

        var result = chosen ?? store.CurrentSnapshot;
        return ReadResult<(ContentPackSnapshot, ContentPackPin)>.Success((result, ContentModel.SnapshotPin(result)));
    }

    internal static Dictionary<string, JsonNode?> ContentResultDetails(
        params (string Key, string? Value)[] entries)
    {
        var result = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var (key, value) in entries)
            result[key] = value is null ? null : JsonValue.Create(value);
        return result;
    }
}
