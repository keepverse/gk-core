using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>Foundation parity (T5.3 first slice): fixture pack, catalog, canonical digest.</summary>
public class ContentFoundationTests
{
    [Fact]
    public void Fixture_pack_builds_with_expected_document_count()
    {
        var store = new ContentStore();
        var snapshot = store.CurrentSnapshot;
        // base 36 (items4 currency1 ancestry3 class4 background4 monster4 npc1 battlefield4 loot4 policy3 preset4)
        // + world 24 (definitions11 zones6 biomes4 mapProfiles3) = 60.
        Assert.Equal(60, snapshot.Documents.Count);
        Assert.Equal(ContentFixtures.FixturePackId, snapshot.Id);
        Assert.Equal("0.1.0", snapshot.Version);
        Assert.StartsWith("sha256:", snapshot.Digest);
        Assert.StartsWith("sha256-", snapshot.Integrity);
    }

    [Fact]
    public async Task Catalog_lists_filters_and_resolves_documents()
    {
        var store = new ContentStore();
        var catalog = new ContentCatalogService(store);

        var all = await catalog.ListDocumentsAsync(new ContentListQuery());
        Assert.True(all.Ok);
        Assert.Equal(50, all.Value!.Count); // default limit 50 of 60

        var biomes = await catalog.ListDocumentsAsync(new ContentListQuery(Kind: "biome", Limit: 10));
        Assert.Equal(4, biomes.Value!.Count);
        Assert.All(biomes.Value, info => Assert.Equal("biome", info.Ref.Kind));

        var found = await catalog.ResolveDocumentAsync(new ContentRef("biome", "biome:temperate_forest", "0.1.0"));
        Assert.True(found.Ok, found.Refusal?.Message);
        Assert.Equal("Temperate Forest", found.Value!.Title);

        var doc = await catalog.ReadDocumentAsync(new ContentRef("biome", "biome:temperate_forest", "0.1.0"));
        Assert.True(doc.Ok);
        Assert.Equal("low", ((JsonObject)doc.Value!.Data!)["defaultDangerTier"]!.GetValue<string>());

        var missing = await catalog.ResolveDocumentAsync(new ContentRef("biome", "biome:nope", "0.1.0"));
        Assert.False(missing.Ok);
        Assert.Equal("document_not_found", missing.Refusal!.Code);
    }

    [Fact]
    public void Digest_matches_blueprint_canonical_vector()
    {
        // Blueprint canonicalJson({b:1,a:[2,3]}) == {"a":[2,3],"b":1}; sha256 of that (cross-checked with node).
        var node = new JsonObject { ["b"] = 1, ["a"] = new JsonArray(2, 3) };
        Assert.Equal(
            "sha256:" + ContentDigest.Sha256Hex("{\"a\":[2,3],\"b\":1}"),
            ContentDigest.DigestJson(node));
        Assert.Equal("2aae3bfa", ContentDigest.ShortHash(node)); // verified against node crypto
    }

    [Fact]
    public void Fixture_documents_validate_clean()
    {
        var snapshot = new ContentStore().CurrentSnapshot;
        foreach (var doc in snapshot.Documents.Values)
        {
            var errors = ContentValidation.ValidateDocument(doc.Kind, doc.Id, doc.Data);
            Assert.True(errors.Count == 0, $"{doc.Kind}/{doc.Id}: {string.Join("; ", errors)}");
        }
    }

    [Fact]
    public void Snapshot_serialize_roundtrip_and_tamper_refusal()
    {
        var snapshot = new ContentStore().CurrentSnapshot;
        var serialized = ContentModel.SerializeSnapshot(snapshot);

        var restored = ContentModel.DeserializeSnapshot(serialized);
        Assert.True(restored.Ok, restored.Refusal?.Message);
        Assert.Equal(snapshot.Digest, restored.Value!.Digest);
        Assert.Equal(snapshot.Integrity, restored.Value.Integrity);
        Assert.Equal(snapshot.Documents.Count, restored.Value.Documents.Count);

        // Tamper one document body: integrity verification must refuse by name.
        var tampered = (JsonObject)JsonNode.Parse(serialized.ToJsonString())!;
        var biome = (JsonObject)((JsonObject)tampered["documents"]!)["biome"]!;
        var forest = (JsonObject)biome["biome:temperate_forest"]!;
        ((JsonObject)forest["data"]!)["defaultDangerTier"] = "extreme";
        var refused = ContentModel.DeserializeSnapshot(tampered);
        Assert.False(refused.Ok);
        Assert.Equal("snapshot_integrity_mismatch", refused.Refusal!.Code);

        // Unknown kind also refuses.
        var wrongKind = (JsonObject)JsonNode.Parse(serialized.ToJsonString())!;
        ((JsonObject)wrongKind["documents"]!)["bogusKind"] = new JsonObject();
        Assert.False(ContentModel.DeserializeSnapshot(wrongKind).Ok);
    }

    [Fact]
    public void Forge_random_is_deterministic_and_seed_derivation_stable()
    {
        var rng = new HashDeterministicRandom("seed:abc");
        var first = rng.Roll01("world.biomes", "pick:0");
        var second = new HashDeterministicRandom("seed:abc").Roll01("world.biomes", "pick:0");
        Assert.Equal(first, second);
        Assert.InRange(first, 0, 1);
        Assert.Equal(first, new HashDeterministicRandom("seed:abc").Roll01("world.biomes", "pick:0"));

        var seedRef = ForgeRandom.DeriveSeedRef(new string?[] { "camp-1", "req-1" });
        Assert.StartsWith("seed:", seedRef);
        Assert.Equal(29, seedRef.Length); // "seed:" + 24 hex
    }
}
