using FusionRpg.Core.Battle.Legion;
using Xunit;

namespace FusionRpg.Core.Tests.Battle;

/// <summary>
/// Consumer contract for pack legion data (fantasy-pack slice, Wave 1): the catalog is
/// the authority a battle setup will read, so legality lives here — not in whatever
/// authored the JSON. Hermetic texts pin the rules; the pack test runs only when
/// FANTASY_PACK_DIR points at a real pack checkout (standalone clones stay green).
/// </summary>
public class LegionUnitCatalogTests
{
    const string Bands = """{"bands":{"1":{"hp":12,"attack":4,"defense":4,"damageMin":1,"damageMax":2,"speed":4,"shots":0}}}""";
    const string Vocab = """{"abilities":{"legion.flying":{},"legion.shooter":{}}}""";
    const string Actions = """{"entries":[{"id":"fantasy.basic-attack","name":"Basic Attack","command":"attack"}]}""";
    const string Spearman = """{"id":"fantasy.spearman","name":"Spearman","tier":1,"role":"melee","size":"single","flying":false,"basicAttack":"fantasy.basic-attack","actions":["fantasy.basic-attack"],"abilities":[{"id":"legion.flying","val":0}]}""";

    static string Units(params string[] rows) => $$"""{"entries":[{{string.Join(",", rows)}}]}""";

    [Fact]
    public void Load_valid_texts_yields_unit_with_band_and_abilities()
    {
        var cat = LegionUnitCatalog.LoadText(Units(Spearman), Actions, Vocab, Bands);
        var u = cat["fantasy.spearman"];
        Assert.Equal(1, u.Tier);
        Assert.Equal(12, u.Band.Hp);
        Assert.Equal(4, u.Band.Speed);
        Assert.True(u.HasAbility("legion.flying"));
        Assert.False(u.IsRanged);
        Assert.False(u.IsDoubleWide);
        Assert.Equal(1, u.RetaliationCount);
    }

    [Fact]
    public void Load_rejects_unknown_action_command_and_undeclared_unit_action()
    {
        var badCommand = """{"entries":[{"id":"fantasy.basic-attack","command":"dance"}]}""";
        var ex = Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(Spearman), badCommand, Vocab, Bands));
        Assert.Contains("dance", ex.Message);

        var undeclared = Spearman.Replace("\"fantasy.basic-attack\"]", "\"fantasy.basic-attack\",\"fantasy.ghost\"]");
        Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(undeclared), Actions, Vocab, Bands));
    }

    [Fact]
    public void Load_exposes_declared_actions_with_commands()
    {
        var cat = LegionUnitCatalog.LoadText(Units(Spearman), Actions, Vocab, Bands);
        Assert.Equal("attack", cat.Action("fantasy.basic-attack").Command);
        Assert.Equal(new[] { "fantasy.basic-attack" }, cat["fantasy.spearman"].Actions);
    }

    [Fact]
    public void Load_rejects_duplicate_ids()
    {
        var ex = Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(Spearman, Spearman), Actions, Vocab, Bands));
        Assert.Contains("duplicate", ex.Message);
    }

    [Fact]
    public void Load_rejects_unknown_ability_and_action()
    {
        var badAbility = Spearman.Replace("legion.flying", "legion.invented");
        Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(badAbility), Actions, Vocab, Bands));
        var badAction = Spearman.Replace("fantasy.basic-attack\"", "fantasy.nope\"");
        Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(badAction), Actions, Vocab, Bands));
    }

    [Fact]
    public void Load_rejects_ranged_double_wide_and_missing_band()
    {
        var rangedDouble = Spearman.Replace("\"melee\"", "\"ranged\"").Replace("\"single\"", "\"double\"");
        Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(rangedDouble), Actions, Vocab, Bands));
        var noBand = Spearman.Replace("\"tier\":1", "\"tier\":9");
        Assert.Throws<LegionCatalogException>(() =>
            LegionUnitCatalog.LoadText(Units(noBand), Actions, Vocab, Bands));
    }

    [Fact]
    public void Real_fantasy_pack_loads_when_FANTASY_PACK_DIR_is_set()
    {
        var dir = Environment.GetEnvironmentVariable("FANTASY_PACK_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return; // standalone clone: siblings absent by design
        var legion = Path.Combine(dir, "data", "seed", "legion");
        var cat = LegionUnitCatalog.LoadText(
            File.ReadAllText(Path.Combine(legion, "units.v1.json")),
            File.ReadAllText(Path.Combine(legion, "actions.v1.json")),
            File.ReadAllText(Path.Combine(legion, "_registry", "ability-vocab.v1.json")),
            File.ReadAllText(Path.Combine(legion, "_tuning", "tier-bands.v1.json")));

        Assert.Equal(7, cat.Units.Count);
        Assert.Equal(new[] { 1, 2, 3, 4, 5, 6, 7 }, cat.Units.Select(u => u.Tier).OrderBy(t => t));
        // Double-wide follows the VCMI fixture data: gryphon (3) and lancer (6).
        Assert.True(cat["fantasy.gryphon"].IsDoubleWide);
        Assert.True(cat["fantasy.lancer"].IsDoubleWide);
        Assert.False(cat["fantasy.seraph"].IsDoubleWide);
        Assert.True(cat["fantasy.seraph"].Flying);
        Assert.Equal("griffin", cat["fantasy.gryphon"].ArtCreature);
        Assert.Equal("angel", cat["fantasy.seraph"].ArtCreature);
        Assert.Equal(2, cat["fantasy.gryphon"].RetaliationCount);
    }
}
