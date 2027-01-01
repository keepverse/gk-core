using FusionRpg.Contracts;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// W10 T10.5b — CharacterCreationContentResolverPort implementation over pinned
/// fixture content: hint/name selection, deterministic seeded auto-fill with
/// audit trail, selected ancestry/class/background refs and readable refusals.
/// </summary>
public class CharacterPresetResolutionTests
{
    static ContentResolutionContext Ctx(string requestId, string? seedRef = null, string? campaignId = null) =>
        new(requestId, CampaignId: campaignId, SeedRef: seedRef);

    [Fact]
    public async Task Resolver_implements_port_and_selects_preset_by_hint_refs()
    {
        var engine = WorldForgeContentEngine.Create();
        CharacterCreationContentResolverPort port = engine;
        var result = await port.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("Aragorn", Concept: "ranger"), Ctx("req:char-1"));
        Assert.True(result.Ok, result.Refusal?.Message);
        var preset = result.Value!;
        Assert.Equal("Aragorn", preset.DisplayName);
        Assert.Equal(1, preset.Level);
        Assert.Equal("characterPreset:ranger", preset.PresetRef!.Id);
        Assert.Equal("characterPreset", preset.PresetRef.Kind);
        Assert.Equal("ancestry:elf", preset.AncestryId);
        Assert.Equal("class:ranger", preset.ClassId);
        Assert.Equal("background:scout", preset.BackgroundId);
        Assert.Equal(new[] { "ancestry:elf", "class:ranger", "background:scout" },
            preset.SelectedContentRefs.Select(r => r.Id));
        Assert.All(preset.SelectedContentRefs, r => Assert.Equal(ContentStore.FixturePackPin.Version, r.Version));
        Assert.Empty(preset.AutoFilled);
        Assert.StartsWith("sha256:", preset.ContentDigest);

        var classHint = await engine.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("Mira", ClassHint: "wizard", Tone: "mystic"), Ctx("req:char-2"));
        Assert.True(classHint.Ok, classHint.Refusal?.Message);
        Assert.Equal("characterPreset:wizard", classHint.Value!.PresetRef!.Id);
        Assert.Equal("class:wizard", classHint.Value.ClassId);
        Assert.Equal("background:scholar", classHint.Value.BackgroundId);

        var ancestryHint = await engine.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("Borin", AncestryHint: "human", ClassHint: "fighter"), Ctx("req:char-3"));
        Assert.True(ancestryHint.Ok, ancestryHint.Refusal?.Message);
        Assert.Equal("characterPreset:fighter", ancestryHint.Value!.PresetRef!.Id);
        Assert.Equal("ancestry:human", ancestryHint.Value.AncestryId);

        var nameOnly = await engine.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("Ranger"), Ctx("req:char-4"));
        Assert.True(nameOnly.Ok, nameOnly.Refusal?.Message);
        Assert.Equal("characterPreset:ranger", nameOnly.Value!.PresetRef!.Id);
        Assert.Empty(nameOnly.Value.AutoFilled);
    }

    [Fact]
    public async Task Resolver_auto_fills_blank_display_name_and_unhinted_preset_deterministically()
    {
        var engine = WorldForgeContentEngine.Create();
        var ctx = Ctx("req:char-seed", seedRef: "seed:characters");
        var first = await engine.ResolveCharacterPresetAsync(new CharacterCreationPreset(""), ctx);
        Assert.True(first.Ok, first.Refusal?.Message);
        var preset = first.Value!;
        Assert.Equal("Adventurer", preset.DisplayName);
        var paths = preset.AutoFilled.Select(a => a.Path).ToArray();
        Assert.Contains("displayName", paths);
        Assert.Contains("presetRef", paths);
        var pick = preset.AutoFilled.First(a => a.Path == "presetRef");
        Assert.Equal(AutoFillStrategy.SeededChoice, pick.Strategy);
        Assert.Equal(preset.PresetRef, pick.SourceRef);
        Assert.NotNull(pick.Digest);
        Assert.NotEqual("", preset.PresetRef!.Id);

        var replay = await engine.ResolveCharacterPresetAsync(new CharacterCreationPreset(""), ctx);
        Assert.Equal(preset.PresetRef!.Id, replay.Value!.PresetRef!.Id);
        Assert.Equal(preset.ContentDigest, replay.Value.ContentDigest);
        Assert.Equal(preset.DisplayName, replay.Value.DisplayName);

        var otherSeed = await engine.ResolveCharacterPresetAsync(new CharacterCreationPreset(""), Ctx("req:char-seed", "seed:other"));
        Assert.True(otherSeed.Ok);
        Assert.Equal("Adventurer", otherSeed.Value!.DisplayName);
        Assert.NotEqual("", otherSeed.Value.PresetRef!.Id);
    }

    [Fact]
    public async Task Resolver_refuses_unknown_hints_and_invalid_context_or_pins()
    {
        var engine = WorldForgeContentEngine.Create();
        var unknown = await engine.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("X", Concept: "barbarian"), Ctx("req:char-unknown"));
        Assert.False(unknown.Ok);
        Assert.Equal("unknown_character_preset", unknown.Refusal!.Code);
        Assert.Contains("concept", unknown.Refusal.Message);

        var noContext = await engine.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("X"), new ContentResolutionContext(""));
        Assert.False(noContext.Ok);
        Assert.Equal("invalid_resolution_context", noContext.Refusal!.Code);

        var badPin = await engine.ResolveCharacterPresetAsync(
            new CharacterCreationPreset("X"),
            new ContentResolutionContext("req:pin", PackPins: new[]
            {
                new ContentPackPin(ContentStore.FixturePackPin.Id, ContentStore.FixturePackPin.Version, "sha256:" + new string('0', 64)),
            }));
        Assert.False(badPin.Ok);
        Assert.Equal("pack_pin_mismatch", badPin.Refusal!.Code);
    }
}
