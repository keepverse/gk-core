using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// Parity with blueprint `world-resolution.test.ts`: deterministic compile,
/// auto-fill audit, fallback profile, readable refusals, authoring receipts.
/// </summary>
public class WorldResolutionTests
{
    static OperationContext OpCtx(string requestId) => new(requestId, OperationSource.GmMachine);

    [Fact]
    public async Task ResolveWorld_compiles_fully_specified_preset_deterministically()
    {
        var engine = WorldForgeContentEngine.Create();
        var context = new ContentResolutionContext("req:world-1", CampaignId: "campaign:1", SeedRef: "seed:world-1");
        var preset = new WorldPreset(
            "Ashwood March", "temperate forest frontier",
            new[] { "temperate forest", "temperate hills" }, DangerTier.Moderate, WorldScale.Medium);

        var result = await engine.ResolveWorldAsync(preset, context);
        Assert.True(result.Ok, result.Refusal?.Message);
        var world = result.Value!;
        Assert.Matches(@"^world:ashwood-march-[0-9a-f]{8}$", world.WorldId);
        Assert.Equal("world", world.ContentRef.Kind);
        Assert.Equal(world.WorldId, world.ContentRef.Id);
        Assert.Equal(ContentStore.FixturePackPin.Version, world.ContentRef.Version);
        Assert.Equal(world.ContentDigest, world.ContentRef.Digest);
        Assert.Matches(@"^sha256:[0-9a-f]{64}$", world.ContentDigest);
        Assert.Equal(new[] { ContentStore.FixturePackPin }, world.ContentPackPins);
        Assert.Equal(new[] { "mapProfile:all_for_one" }, world.MapProfileRefs.Select(r => r.Id));
        Assert.Empty(world.AutoFilled);

        var read = await engine.ReadDocumentAsync(world.ContentRef);
        Assert.True(read.Ok, read.Refusal?.Message);
        var data = (JsonObject)read.Value!.Data!;
        Assert.Equal("Ashwood March", data["name"]!.GetValue<string>());
        Assert.Equal("temperate forest frontier", data["theme"]!.GetValue<string>());
        Assert.Equal("moderate", data["dangerTier"]!.GetValue<string>());
        Assert.Equal("medium", data["scale"]!.GetValue<string>());
        Assert.Equal(
            new[] { "biome:temperate_forest", "biome:temperate_hills" },
            ((JsonArray)data["biomeIds"]!).Select(n => n!.GetValue<string>()));
        Assert.Equal("seed:world-1", data["seedRef"]!.GetValue<string>());

        var replay = await engine.ResolveWorldAsync(preset, context);
        Assert.True(replay.Ok);
        Assert.Equal(world.WorldId, replay.Value!.WorldId);
        Assert.Equal(world.ContentDigest, replay.Value.ContentDigest);
        Assert.Equal(world.ContentRef, replay.Value.ContentRef);
    }

    [Fact]
    public async Task ResolveWorld_auto_fills_missing_fields()
    {
        var engine = WorldForgeContentEngine.Create();
        var context = new ContentResolutionContext("req:world-2", CampaignId: "campaign:2");
        var result = await engine.ResolveWorldAsync(new WorldPreset("Wildwood", "temperate forest"), context);
        Assert.True(result.Ok, result.Refusal?.Message);
        var world = result.Value!;
        var paths = world.AutoFilled.Select(a => a.Path).ToArray();
        Assert.Contains("seedRef", paths);
        Assert.Contains("biomeHints", paths);
        Assert.Contains("dangerTierHint", paths);
        Assert.Contains("scale", paths);
        Assert.Contains(world.MapProfileRefs, r => r.Id == "mapProfile:all_for_one");
        Assert.Equal(ContentStore.FixturePackPin.Id, world.ContentPackPins[0].Id);

        var replay = await engine.ResolveWorldAsync(new WorldPreset("Wildwood", "temperate forest"), context);
        Assert.Equal(world.WorldId, replay.Value!.WorldId);
        Assert.Equal(world.ContentDigest, replay.Value.ContentDigest);
    }

    [Fact]
    public async Task ResolveWorld_uses_generic_fallback_with_policy_audit()
    {
        var engine = WorldForgeContentEngine.Create();
        var result = await engine.ResolveWorldAsync(
            new WorldPreset("Deep Delve", "underground caverns", DangerTierHint: DangerTier.High, Scale: WorldScale.Small),
            new ContentResolutionContext("req:world-3", CampaignId: "campaign:1", SeedRef: "seed:world-3"));
        Assert.True(result.Ok, result.Refusal?.Message);
        var world = result.Value!;
        Assert.Contains(world.MapProfileRefs, r => r.Id == "mapProfile:generic_fallback");
        var fallbackEntry = world.AutoFilled.First(a => a.Path == "mapProfileRefs");
        Assert.Equal(AutoFillStrategy.PolicyFallback, fallbackEntry.Strategy);
        Assert.Matches(@"^sha256:", fallbackEntry.Digest ?? "");

        var read = await engine.ReadDocumentAsync(world.ContentRef);
        var data = (JsonObject)read.Value!.Data!;
        Assert.Equal(new[] { "biome:underground" },
            ((JsonArray)data["biomeIds"]!).Select(n => n!.GetValue<string>()));
        Assert.Equal("high", data["dangerTier"]!.GetValue<string>());
    }

    [Fact]
    public async Task ResolveWorld_refuses_invalid_shapes_readably()
    {
        var engine = WorldForgeContentEngine.Create();
        var context = new ContentResolutionContext("req:world-4", CampaignId: "campaign:1");

        var unnamed = await engine.ResolveWorldAsync(new WorldPreset("  ", "forest"), context);
        Assert.False(unnamed.Ok);
        Assert.Equal("world_name_required", unnamed.Refusal!.Code);

        var unknownBiome = await engine.ResolveWorldAsync(
            new WorldPreset("Badlands", "forest", BiomeHints: new[] { "candyland" }), context);
        Assert.False(unknownBiome.Ok);
        Assert.Equal("unknown_biome_hint", unknownBiome.Refusal!.Code);
        Assert.Contains("candyland", unknownBiome.Refusal.Message);

        var badContext = await engine.ResolveWorldAsync(
            new WorldPreset("X", "forest"), new ContentResolutionContext(""));
        Assert.Equal("invalid_resolution_context", badContext.Refusal!.Code);

        var badPin = await engine.ResolveWorldAsync(
            new WorldPreset("X", "forest"),
            new ContentResolutionContext("req:world-4", CampaignId: "campaign:1",
                PackPins: new[] { ContentStore.FixturePackPin with { Digest = "sha256:" + new string('0', 64) } }));
        Assert.Equal("pack_pin_mismatch", badPin.Refusal!.Code);
    }

    [Fact]
    public async Task CreateWorldPreset_receipt_replay_and_conflict()
    {
        var engine = WorldForgeContentEngine.Create();
        var preset = new WorldPreset(
            "Kingsmarch", "temperate hills", new[] { "temperate hills" }, DangerTier.Moderate, WorldScale.Small);
        var context = OpCtx("req:world-auth-1");

        var committed = await engine.CreateWorldPresetAsync(preset, context);
        Assert.True(committed.Ok, committed.Refusal?.Message);
        Assert.Equal(MutationStatus.Committed, committed.Status);
        Assert.Equal("req:world-auth-1", committed.Receipt!.RequestId);
        Assert.Matches(@"^receipt:", committed.Receipt.ReceiptId);
        Assert.Equal("world", committed.Value!.ContentRef.Kind);

        var read = await engine.ReadDocumentAsync(committed.Value.ContentRef);
        Assert.True(read.Ok);

        var replay = await engine.CreateWorldPresetAsync(preset, context);
        Assert.Equal(MutationStatus.Replayed, replay.Status);
        Assert.Equal(committed.Value, replay.Value);
        Assert.Equal(committed.Receipt.ReceiptId, replay.Receipt!.ReceiptId);

        var conflict = await engine.CreateWorldPresetAsync(preset with { Name = "Other March" }, context);
        Assert.False(conflict.Ok);
        Assert.Equal("idempotency_conflict", conflict.Refusal!.Code);
        Assert.NotNull(conflict.Receipt);
        Assert.Equal(committed.Receipt.ReceiptId, conflict.Receipt!.ReceiptId);

        var invalid = await engine.CreateWorldPresetAsync(
            new WorldPreset("", "forest"), OpCtx("req:world-auth-2"));
        Assert.False(invalid.Ok);
        Assert.Equal("world_name_required", invalid.Refusal!.Code);
        Assert.Null(invalid.Receipt);
    }
}
