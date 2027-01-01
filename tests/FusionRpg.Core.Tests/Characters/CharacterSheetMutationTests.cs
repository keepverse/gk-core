using System.Text.Json.Nodes;
using FusionRpg.Core.Characters;
using Xunit;

namespace FusionRpg.Core.Tests.Characters;

public class CharacterSheetMutationTests
{
    static CharacterAttributeRules Rules()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "data", "tuning", "character-attributes.v1.json");
            if (File.Exists(candidate)) return CharacterAttributeRulesLoader.Parse(File.ReadAllText(candidate));
            dir = dir.Parent;
        }
        throw new InvalidOperationException("character-attributes.v1.json not found");
    }

    static CharacterAttributeState State(CharacterAttributeRules rules) =>
        CharacterAttributeSheetEngine.Create("actor-1", 1, rules);

    [Fact]
    public void Apply_changes_cas_and_path_semantics()
    {
        var rules = Rules();
        var state = State(rules);
        var changes = new JsonArray(
            new JsonObject { ["path"] = "/hp/current", ["value"] = 5 },
            new JsonObject { ["path"] = "/conditions", ["value"] = new JsonArray() },
            new JsonObject { ["path"] = "/scores/Might", ["value"] = 3 },
            new JsonObject { ["path"] = "/unspentPoints", ["value"] = 4 });
        var applied = CharacterSheetMutationCore.ApplyChanges(state, changes, state.Revision, rules);
        Assert.True(applied.Accepted, applied.Message);
        Assert.Equal(5, applied.State!.HpCurrent);
        Assert.Equal(3, applied.State.Score("Might"));
        Assert.Equal(4, applied.State.UnspentPoints);
        Assert.Equal(state.Revision + 1, applied.State.Revision);

        var stale = CharacterSheetMutationCore.ApplyChanges(state, changes, state.Revision + 1, rules);
        Assert.False(stale.Accepted);
        Assert.Equal("stale_revision", stale.Code);

        var empty = CharacterSheetMutationCore.ApplyChanges(state,
            new JsonArray(new JsonObject { ["path"] = "/conditions", ["value"] = new JsonArray() }), null, rules);
        Assert.True(empty.Accepted);
        Assert.Equal(state.Revision, empty.State!.Revision);

        Assert.Equal("derived_field_immutable", CharacterSheetMutationCore.ApplyChanges(state,
            new JsonArray(new JsonObject { ["path"] = "/hp/max", ["value"] = 99 }), null, rules).Code);
        Assert.Equal("unsupported_sheet_change", CharacterSheetMutationCore.ApplyChanges(state,
            new JsonArray(new JsonObject { ["path"] = "/conditions", ["value"] = new JsonArray("hurt") }), null, rules).Code);
        Assert.Equal("unsupported_sheet_change", CharacterSheetMutationCore.ApplyChanges(state,
            new JsonArray(new JsonObject { ["path"] = "/unknown", ["value"] = 1 }), null, rules).Code);
        Assert.Equal("invalid_hp", CharacterSheetMutationCore.ApplyChanges(state,
            new JsonArray(new JsonObject { ["path"] = "/hp/current", ["value"] = -1 }), null, rules).Code);
        Assert.Equal("unknown_attribute", CharacterSheetMutationCore.ApplyChanges(state,
            new JsonArray(new JsonObject { ["path"] = "/scores/Strength", ["value"] = 2 }), null, rules).Code);
    }
}
