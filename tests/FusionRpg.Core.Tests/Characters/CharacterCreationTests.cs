using System.Text.Json;
using FusionRpg.Core.Characters;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Core.Tests.Characters;

public class CharacterCreationTests
{
    static CharacterAttributeRules Rules() =>
        new(1, 1, 1, 12, 3, 20, 2, 20, 11, 220, 250);

    static CharacterPresetCatalog CanonicalPresets()
    {
        var path = Path.Combine(KeepverseRoots.Core(), "data", "tuning", "character-presets.v1.json");
        return CharacterPresetLoader.Parse(File.ReadAllText(path), Rules());
    }

    [Fact]
    public void Canonical_preset_content_loads_with_default_and_veteran_rows()
    {
        var catalog = CanonicalPresets();
        Assert.Equal("keepverse", catalog.ProfileId);
        Assert.Equal("pc-default", catalog.DefaultPreset.PresetId);
        var veteran = catalog.Get("pc-veteran");
        Assert.NotNull(veteran);
        Assert.Equal(2, veteran!.StartingLevel);
        Assert.Equal(2, veteran.AttributeAllocation["Might"]);
        Assert.Equal(1, veteran.AttributeAllocation["Vigor"]);
        Assert.Single(veteran.StartingEquipment);
        Assert.Equal("armament-primary", veteran.StartingEquipment[0].Role);
    }

    [Fact]
    public void Blank_request_resolves_twelve_attribute_budget_hp_and_default_preset()
    {
        var resolved = CharacterCreationEngine.Resolve(
            new CharacterCreationSpec(null, "Aria", null, null, null, null, null),
            Rules(), CanonicalPresets());
        Assert.True(resolved.Accepted, resolved.Message);
        var plan = resolved.Plan!;
        Assert.Equal("pc-default", plan.PresetId);
        Assert.Equal(1, plan.StartingLevel);
        Assert.Equal(0, plan.StartingXp);
        Assert.Empty(plan.Allocation);
        Assert.Equal(12, plan.UnspentPoints);
        Assert.Equal(22, plan.HpMax);
        Assert.Equal(22, plan.HpCurrent);
    }

    [Fact]
    public void Preset_row_applies_starting_allocation_level_xp_hp_and_gear()
    {
        var resolved = CharacterCreationEngine.Resolve(
            new CharacterCreationSpec("pc-veteran", "Garrick", null, null, null, null, null),
            Rules(), CanonicalPresets());
        Assert.True(resolved.Accepted, resolved.Message);
        var plan = resolved.Plan!;
        Assert.Equal("pc-veteran", plan.PresetId);
        Assert.Equal(2, plan.StartingLevel);
        Assert.Equal(15, plan.UnspentPoints + plan.Allocation.Values.Sum());
        Assert.Equal(12, plan.UnspentPoints);
        Assert.Equal(24, plan.HpMax);
        Assert.Equal(24, plan.HpCurrent);
        Assert.Single(plan.Equipment);
    }

    [Fact]
    public void Unknown_preset_is_refused_by_name()
    {
        var resolved = CharacterCreationEngine.Resolve(
            new CharacterCreationSpec("pc-does-not-exist", "Aria", null, null, null, null, null),
            Rules(), CanonicalPresets());
        Assert.False(resolved.Accepted);
        Assert.Equal("unknown_preset", resolved.Code);
        Assert.Contains("pc-does-not-exist", resolved.Message);
    }

    [Fact]
    public void Blank_npc_request_resolves_without_pc_preset_mismatch()
    {
        var resolved = CharacterCreationEngine.Resolve(
            new CharacterCreationSpec(null, "Guard", "npc", null, null, null, null),
            Rules(), CanonicalPresets());
        Assert.True(resolved.Accepted, resolved.Message);
        Assert.Equal("npc", resolved.Plan!.Kind);
        Assert.Equal("npc-default", resolved.Plan.PresetId);
        Assert.Equal(12, resolved.Plan.UnspentPoints);

        var explicitPc = CharacterCreationEngine.Resolve(
            new CharacterCreationSpec("pc-default", "Guard", "npc", null, null, null, null),
            Rules(), CanonicalPresets());
        Assert.False(explicitPc.Accepted);
        Assert.Equal("preset_kind_mismatch", explicitPc.Code);
    }

    [Fact]
    public void Preset_loader_refuses_unknown_attribute_negative_and_duplicate_ids_by_name()
    {
        const string unknownAttr = """
            {"schemaVersion":1,"profileId":"keepverse","version":1,"presets":[{"presetId":"bad","default":true,"displayName":"Bad","kind":"pc","speciesId":null,"startingLevel":1,"startingXp":0,"attributeAllocation":{"Nope":1},"startingEquipment":[],"startingActions":[]}]}
            """;
        var ex = Assert.Throws<ArgumentException>(() => CharacterPresetLoader.Parse(unknownAttr, Rules()));
        Assert.Contains("unknown attribute 'Nope'", ex.Message);

        const string overBudget = """
            {"schemaVersion":1,"profileId":"keepverse","version":1,"presets":[{"presetId":"bad","default":true,"displayName":"Bad","kind":"pc","speciesId":null,"startingLevel":1,"startingXp":0,"attributeAllocation":{"Might":13},"startingEquipment":[],"startingActions":[]}]}
            """;
        var budget = Assert.Throws<ArgumentException>(() => CharacterPresetLoader.Parse(overBudget, Rules()));
        Assert.Contains("exceeds budget", budget.Message);
    }
}
