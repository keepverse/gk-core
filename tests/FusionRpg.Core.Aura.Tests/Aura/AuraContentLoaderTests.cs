using FusionRpg.Core.Aura;
using FusionRpg.Core.Workspace;
using Xunit;

namespace FusionRpg.Core.Tests.Aura;

/// <summary>AE-2B.1: aura definitions are authored data loaded by AuraContentLoader; unknown
/// channel/scope/aptitude/attribute/resource/id are rejected by name, no silent defaults.</summary>
public class AuraContentLoaderTests
{
    static string CanonicalJson() =>
        File.ReadAllText(Path.Combine(KeepverseRoots.Core(), "data", "tuning", "aura-content.v1.json"))
            .Replace("\r\n", "\n", StringComparison.Ordinal);

    [Fact]
    public void Canonical_file_loads_twelve_authored_definitions_with_scaling_and_upkeep()
    {
        var data = AuraContentLoader.Parse(CanonicalJson());
        Assert.Equal(12, data.Auras.Count);
        Assert.Equal(AptitudeCatalog.Count, data.Auras.Count);
        Assert.All(data.Auras, a =>
        {
            Assert.False(string.IsNullOrWhiteSpace(a.DisplayName));
            Assert.False(string.IsNullOrWhiteSpace(a.Icon));
            Assert.False(string.IsNullOrWhiteSpace(a.Reading));
            Assert.Equal(a.AuraId, a.AptitudeId);
            Assert.Equal(a.AuraId, a.AttributeId);
            Assert.Equal("world-buff.aura-" + a.AuraId.ToLowerInvariant(), a.ContainerId);
            Assert.True(a.Scaling.PerScoreMilli > 0);
            Assert.NotEmpty(a.Upkeep);
            Assert.Equal("PerTick", a.Upkeep[0].When);
        });
        Assert.Contains(data.Auras, a => a.AuraId == "Focus" && a.IsReversed && a.Scope.IsSelf);
        Assert.Contains(data.Auras, a => a.AuraId == "Retribution" && a.GrantChannels.Count == 1);
    }

    [Fact]
    public void Unknown_grant_channel_is_rejected_by_name()
    {
        var json = CanonicalJson().Replace("\"combat.power.omni\"", "\"combat.bogus.omni\"", StringComparison.Ordinal);
        var ex = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(json));
        Assert.Contains("unknown channel 'combat.bogus.omni'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_scope_where_is_rejected_by_name()
    {
        var json = CanonicalJson().Replace("\"where\": \"battlefield\"", "\"where\": \"moon\"", StringComparison.Ordinal);
        var ex = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(json));
        Assert.Contains("unknown where 'moon'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_aptitude_and_attribute_ids_are_rejected_by_name()
    {
        var badApt = CanonicalJson().Replace("\"aptitudeId\": \"Might\"", "\"aptitudeId\": \"Bogus\"", StringComparison.Ordinal);
        var ex1 = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(badApt));
        Assert.Contains("unknown aptitudeId 'Bogus'", ex1.Message, StringComparison.Ordinal);

        var badAttr = CanonicalJson().Replace("\"attributeId\": \"Might\"", "\"attributeId\": \"Bogus\"", StringComparison.Ordinal);
        var ex2 = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(badAttr));
        Assert.Contains("unknown attributeId 'Bogus'", ex2.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_resource_and_upkeep_when_are_rejected_by_name()
    {
        var badRes = CanonicalJson().Replace("\"resourceId\": \"qi\"", "\"resourceId\": \"bogus\"", StringComparison.Ordinal);
        var ex1 = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(badRes));
        Assert.Contains("unknown resourceId 'bogus'", ex1.Message, StringComparison.Ordinal);

        var badWhen = CanonicalJson().Replace("\"when\": \"PerTick\"", "\"when\": \"Later\"", StringComparison.Ordinal);
        var ex2 = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(badWhen));
        Assert.Contains("unknown upkeep timing 'Later'", ex2.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_aura_id_and_mismatched_container_are_rejected_by_name()
    {
        // Rename Focus's id to Might -> duplicate id; container mismatch also caught first.
        var json = CanonicalJson();
        var focusStart = json.IndexOf("\"id\": \"Focus\"", StringComparison.Ordinal);
        Assert.True(focusStart >= 0);
        var bad = json[..focusStart] + "\"id\": \"Might\"" + json[(focusStart + "\"id\": \"Focus\"".Length)..];
        var ex = Assert.Throws<AuraContentRejection>(() => AuraContentLoader.Parse(bad));
        Assert.Contains("duplicate aura id 'Might'", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Focus_and_Retribution_are_data_rows_not_code_branches()
    {
        // Mutating the authored JSON's Focus grant channels changes the parsed row with no code
        // branch; the loader treats every aura through the same generic path.
        var json = CanonicalJson().Replace(
            "\"grantChannels\": [],\n      \"contestChannels\": [],\n      \"isReversed\": true",
            "\"grantChannels\": [\"skill.cooldown.attack\"],\n      \"contestChannels\": [],\n      \"isReversed\": true",
            StringComparison.Ordinal);
        var data = AuraContentLoader.Parse(json);
        var focus = data.Auras.Single(a => a.AuraId == "Focus");
        Assert.Equal("skill.cooldown.attack", Assert.Single(focus.GrantChannels));

        var ret = data.Auras.Single(a => a.AuraId == "Retribution");
        Assert.Equal("combat.reflect.damage.omni", Assert.Single(ret.GrantChannels));
        Assert.Equal("combat.reflect.resist.damage.omni", Assert.Single(ret.ContestChannels));
    }

    static class AptitudeCatalog
    {
        public static int Count => FusionRpg.Core.Stats.Aptitudes.AptitudeCatalog.Count;
    }
}
