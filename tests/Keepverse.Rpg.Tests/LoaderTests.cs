using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class LoaderTests
{
    static string Refusal(string file, string what, string with)
    {
        var files = RpgContent.Files.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(Small.Folder, f + ".json")));
        Assert.Contains(what, files[file]);
        var at = files[file].IndexOf(what, StringComparison.Ordinal);
        files[file] = files[file][..at] + with + files[file][(at + what.Length)..];
        return Assert.Throws<ContentException>(() => RpgContent.Parse(files)).Message;
    }

    [Theory]
    [InlineData("species", "\"armour\": 0", "\"armor\": 0", "species.json, kin.plain", "armour")]
    [InlineData("species", "\"gifts\": []", "\"gifts\": [], \"gold\": 1", "species.json, kin.plain", "unknown field 'gold'")]
    [InlineData("tree", "\"number\": \"damage\"", "\"number\": \"damge\"", "tree.json, node.more, gifts 1", "unknown channel 'damge'")]
    [InlineData("tree", "\"for\": [\"Melee\"]", "\"for\": [\"Meele\"]", "tree.json, node.more, gifts 1", "unknown tag 'Meele'")]
    [InlineData("tree", "\"trigger\": \"Impact\"", "\"trigger\": \"Impakt\"", "tree.json, node.ram, gifts 1", "'Impakt' is not one of Hit")]
    [InlineData("tree", "\"what\": \"status.shell\"", "\"what\": \"status.shel\"", "tree.json, node.bulwark", "'status.shel' is not in statuses.json")]
    [InlineData("tree", "{\"tag\": \"Evasive\"}", "{\"tag\": \"Evasiv\"}", "tree.json, node.soft", "unknown tag 'Evasiv'")]
    [InlineData("tree", "\"need\": {\"red\": 3}", "\"need\": {\"rde\": 3}", "tree.json, node.gated", "'rde' is not an attribute")]
    [InlineData("tuning", "\"stacks\": [\"foe.post\"]", "\"stacks\": [\"foe.pots\"]", "tuning.json, start", "'foe.pots' is not in species.json")]
    [InlineData("species", "\"tag\": \"Rooted\"", "\"tag\": \"Hero\"", "species.json, kin.root", "unknown tag 'Hero'")]
    [InlineData("tuning", "\"rounds\": 10", "\"round\": 10", "tuning.json", "'rounds' is missing")]
    [InlineData("skills", "\"shape\": \"single\"", "\"shape\": \"circle\"", "skills.json, skill.hit", "'circle' is not one of")]
    public void A_mistake_in_content_names_its_place(string file, string what, string with, string where, string why)
    {
        var said = Refusal(file, what, with);
        Assert.StartsWith(where, said);
        Assert.Contains(why, said);
    }
}
