using System.Text.Json.Nodes;
using FusionRpg.Contracts;

namespace FusionRpg.Data.Kernel;

/// <summary>
/// W11 T11.5b durable creation-provenance adapter over the canonical DataKernel
/// (kind characterProvenance, owner rpg, keyed by actor id). No second sheet or
/// gateway store; projection reads the stored provenance by actor id.
/// </summary>
public sealed class CharacterProvenanceStore : CharacterProvenanceStorePort
{
    public const string Owner = "rpg";
    public const string KindName = "characterProvenance";
    public const int SchemaVersion = 1;

    readonly DataKernel _kernel;

    public CharacterProvenanceStore(DataKernel kernel)
    {
        _kernel = kernel ?? throw new ArgumentNullException(nameof(kernel));
        if (_kernel.ListKinds().All(k => k.Kind != KindName))
            _kernel.RegisterKind(new KindDefinition(KindName, Owner, SchemaVersion, (data, _) => ValidatePayload(data)));
    }

    public Task<MutationResult<CharacterProvenanceSnapshot>> SaveAsync(
        string actorId, CharacterProvenanceSnapshot snapshot, OperationContext context)
    {
        if (string.IsNullOrWhiteSpace(actorId))
            return Task.FromResult(MutationResult<CharacterProvenanceSnapshot>.Refused(
                new Refusal("invalid_request", "actorId is required for provenance")));
        if (snapshot is null)
            return Task.FromResult(MutationResult<CharacterProvenanceSnapshot>.Refused(
                new Refusal("invalid_payload", "provenance snapshot is required")));
        var payload = ToPayload(actorId.Trim(), snapshot);
        var commit = _kernel.Commit(new CommitRequest(
            Owner,
            $"characterProvenance:{actorId.Trim()}",
            CanonicalJson.ComputeIntentHash(payload),
            new KernelOperation[] { new PutOperation(KindName, actorId.Trim(), SchemaVersion, payload, 0) }));
        switch (commit)
        {
            case CommitResult.Committed committed:
                return Task.FromResult(MutationResult<CharacterProvenanceSnapshot>.Committed(
                    snapshot, ReceiptRefOf(actorId.Trim(), committed.Receipt)));
            case CommitResult.Replayed replayed:
                var stored = ReadSync(actorId.Trim()) ?? snapshot;
                return Task.FromResult(MutationResult<CharacterProvenanceSnapshot>.Replayed(
                    stored, ReceiptRefOf(actorId.Trim(), replayed.Receipt)));
            case CommitResult.Refused refused:
                return Task.FromResult(MutationResult<CharacterProvenanceSnapshot>.Refused(
                    refused.RefusalDetail ?? new Refusal("invalid_request", "provenance commit refused"),
                    refused.Receipt is null ? null : ReceiptRefOf(actorId.Trim(), refused.Receipt)));
            default:
                return Task.FromResult(MutationResult<CharacterProvenanceSnapshot>.Refused(
                    new Refusal("invalid_request", "unknown kernel commit result")));
        }
    }

    public Task<CharacterProvenanceSnapshot?> ReadAsync(string actorId) =>
        Task.FromResult(ReadSync(actorId));

    CharacterProvenanceSnapshot? ReadSync(string? actorId)
    {
        if (string.IsNullOrWhiteSpace(actorId)) return null;
        var record = _kernel.GetRecord(KindName, actorId.Trim());
        if (record?.Data is not JsonObject data) return null;
        var auto = data["autoFilled"] is JsonArray arr ? AutoFilledFrom(arr) : null;
        var refs = data["selectedContentRefs"] is JsonArray sel ? RefsFrom(sel) : null;
        return new CharacterProvenanceSnapshot(
            data["contentRef"] is JsonObject cr ? RefFrom(cr) : null,
            data["contentDigest"] is JsonValue dv && dv.TryGetValue<string>(out var digest) ? digest : null,
            auto,
            refs);
    }

    static ReceiptRef ReceiptRefOf(string actorId, Receipt receipt) =>
        new(receipt.ReceiptId, receipt.RequestId, receipt.IntentHash, receipt.Profile);

    static IReadOnlyList<string>? ValidatePayload(JsonNode? node)
    {
        if (node is not JsonObject data) return new[] { "provenance payload must be an object" };
        var issues = new List<string>();
        if (data["actorId"] is not JsonValue av || !av.TryGetValue<string>(out var actorId) || string.IsNullOrWhiteSpace(actorId))
            issues.Add("provenance requires actorId");
        if (data["contentDigest"] is not null && data["contentDigest"] is not JsonValue dv)
            issues.Add("contentDigest must be a string");
        else if (data["contentDigest"] is JsonValue dv2 && !dv2.TryGetValue<string>(out _))
            issues.Add("contentDigest must be a string");
        if (data["autoFilled"] is not null && data["autoFilled"] is not JsonArray)
            issues.Add("autoFilled must be an array");
        if (data["selectedContentRefs"] is not null && data["selectedContentRefs"] is not JsonArray)
            issues.Add("selectedContentRefs must be an array");
        return issues.Count == 0 ? null : issues;
    }

    static JsonObject ToPayload(string actorId, CharacterProvenanceSnapshot s)
    {
        var payload = new JsonObject
        {
            ["actorId"] = actorId,
            ["contentRef"] = s.ContentRef is null ? null : RefToJson(s.ContentRef),
            ["contentDigest"] = s.ContentDigest,
            ["autoFilled"] = s.AutoFilled is null ? null : new JsonArray(s.AutoFilled.Select(f => (JsonNode?)AutoToJson(f)).ToArray()),
            ["selectedContentRefs"] = s.SelectedContentRefs is null ? null : new JsonArray(s.SelectedContentRefs.Select(r => (JsonNode?)RefToJson(r)).ToArray()),
        };
        return payload;
    }

    static JsonObject RefToJson(ContentRef r)
    {
        var o = new JsonObject { ["kind"] = r.Kind, ["id"] = r.Id, ["version"] = r.Version };
        if (r.Digest is not null) o["digest"] = r.Digest;
        return o;
    }
    static ContentRef RefFrom(JsonObject o) => new(
        o["kind"]?.GetValue<string>() ?? "",
        o["id"]?.GetValue<string>() ?? "",
        o["version"]?.GetValue<string>() ?? "",
        o["digest"] is JsonValue dv && dv.TryGetValue<string>(out var d) ? d : null);

    static JsonObject AutoToJson(AutoFilledField f)
    {
        var o = new JsonObject
        {
            ["path"] = f.Path,
            ["strategy"] = (int)f.Strategy,
        };
        if (f.SourceRef is not null) o["sourceRef"] = RefToJson(f.SourceRef);
        if (f.Digest is not null) o["digest"] = f.Digest;
        return o;
    }
    static List<AutoFilledField> AutoFilledFrom(JsonArray arr)
    {
        var list = new List<AutoFilledField>();
        foreach (var node in arr)
        {
            if (node is not JsonObject o) continue;
            var path = o["path"]?.GetValue<string>() ?? "";
            var strategy = o["strategy"] is JsonValue sv && sv.TryGetValue<int>(out var si) ? (AutoFillStrategy)si : AutoFillStrategy.PolicyFallback;
            var source = o["sourceRef"] is JsonObject sr ? RefFrom(sr) : null;
            var digest = o["digest"] is JsonValue dv && dv.TryGetValue<string>(out var d) ? d : null;
            list.Add(new AutoFilledField(path, strategy, source, digest));
        }
        return list;
    }
    static List<ContentRef> RefsFrom(JsonArray arr)
    {
        var list = new List<ContentRef>();
        foreach (var node in arr)
            if (node is JsonObject o) list.Add(RefFrom(o));
        return list;
    }
}
