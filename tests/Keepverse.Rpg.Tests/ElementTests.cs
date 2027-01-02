using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>An element nobody thought of comes by records alone: its name, what it is mixed of, what it does, and what stands against it.</summary>
public sealed class ElementTests
{
    const string LastStep = "{ \"id\": \"crowd\"", Storm = "  { \"id\": \"Storm\"", Still = "\"skills\": [\"skill.hit\"], \"gifts\": []", Post = "{\"id\": \"foe.post\", \"only\": \"-\"";
    const string Steps = "{ \"id\": \"good\", \"step\": \"matchup\", \"by\": 20, \"name\": \"good\", \"text\": \"-\", \"on\": [\"Hit\"] }, { \"id\": \"bad\", \"step\": \"matchup\", \"weak\": true, \"by\": 20, \"name\": \"bad\", \"text\": \"-\", \"on\": [\"Hit\"] }, { \"id\": \"resisted\", \"step\": \"resist\", \"number\": \"resistance\", \"against\": \"breach\", \"most\": 100, \"half\": 50, \"on\": [\"Hit\"] }, ";

    /// <summary>What a shot of 100 in that element does to a body made of these, with this resistance.</summary>
    static Hit Shot(string element, string body = "", string resists = "")
    {
        var rules = Small.With(Array.Empty<IActorPart>(),
            ("elements", Storm, "  { \"id\": \"Earth\", \"name\": \"Earth\", \"text\": \"-\", \"strong\": [\"Storm\"] },\n  { \"id\": \"Lava\", \"name\": \"Lava\", \"text\": \"-\", \"status\": \"status.burn\", \"parts\": {\"Fire\": 60, \"Earth\": 40}, \"changes\": { \"ground.lake\": \"ground.rock\" } },\n" + Storm),
            ("elements", "\"name\": \"Fire\", \"text\": \"-\"", "\"name\": \"Fire\", \"text\": \"-\", \"strong\": [\"Frost\"]"),
            ("blow", LastStep, Steps + LastStep), ("skills", "\"tags\": [\"Fire\", \"Ranged\"]", $"\"tags\": [\"{element}\", \"Ranged\"]"),
            ("species", Post, Post + $", \"elements\": [{body}]"), ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{{\"number\": \"power\", \"op\": \"flat\", \"amount\": 90}}{resists}]"));
        var hero = Build.Of(rules.Content, "Hero", "kin.plain", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
        var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, 9, Side.Enemy), new(2, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        return Battle.Apply(s, BattleCommand.Use("skill.fire", new(2, 0))).Events.OfType<Hit>().First();
    }
    static string Resists(string element, int n) => $", {{\"number\": \"resistance\", \"op\": \"flat\", \"amount\": {n}, \"for\": [\"{element}\"]}}";

    [Fact]
    public void Roots_have_the_better_of_one_another()
    {
        Assert.Equal((100, 120, 80), (Shot("Fire").Amount, Shot("Fire", "\"Frost\"").Amount, Shot("Frost", "\"Fire\"").Amount));
        Assert.Equal("good", Shot("Fire", "\"Frost\"").Boosts.Single());
        // Two elements of one body are asked one after the other.
        Assert.Equal(120, Shot("Fire", "\"Frost\", \"Storm\"").Amount);
    }

    [Fact]
    public void A_mixed_element_is_met_root_by_root_and_by_its_own_name()
    {
        // 60 of it is fire and has the better of frost; 40 is earth and has not.
        Assert.Equal(60 * 1.2m + 40, Shot("Lava", "\"Frost\"").Amount);
        // A body of it is as much fire as it is.
        Assert.Equal(100 * (1 - 0.2m * 0.6m), Shot("Frost", "\"Lava\"").Amount);
        // 50 over 50 is half: of the fire in it, or of all that is lava.
        Assert.Equal((70, 50, 100), (Shot("Lava", resists: Resists("Fire", 50)).Amount, Shot("Lava", resists: Resists("Lava", 50)).Amount, Shot("Lava", resists: Resists("Storm", 50)).Amount));
        Assert.Equal(50, Shot("Lava", resists: Resists("Element", 50)).Amount);
    }

    [Fact]
    public void A_body_is_made_of_two_at_most() => Assert.Contains("two different elements", Assert.Throws<ContentException>(() => Shot("Fire", "\"Fire\", \"Fire\"")).Message);

    const string More = "{\"number\": \"damage\", \"op\": \"more\", \"amount\": 50, \"for\": [\"Melee\"]}";

    [Fact]
    public void One_element_turns_into_another_and_is_met_as_that()
    {
        int Against(string body, int part)
        {
            var rules = Small.With(Array.Empty<IActorPart>(), ("elements", "\"name\": \"Fire\", \"text\": \"-\"", "\"name\": \"Fire\", \"text\": \"-\", \"strong\": [\"Storm\"]"), ("elements", "\"name\": \"Frost\", \"text\": \"-\"", "\"name\": \"Frost\", \"text\": \"-\", \"strong\": [\"Fire\"]"),
                ("blow", LastStep, Steps + LastStep), ("species", Post, Post + $", \"elements\": [\"{body}\"]"), ("species", Still, "\"skills\": [\"skill.hit\"], \"gifts\": [{\"number\": \"power\", \"op\": \"flat\", \"amount\": 90}]"), ("tree", More, $"{{\"converts\": \"Frost\", \"amount\": {part}, \"for\": [\"Fire\"]}}"));
            var hero = Build.Of(rules.Content, "Hero", "kin.plain", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, new[] { "node.more" }, new[] { Small.Item("club") });
            var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, 9, Side.Enemy), new(2, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
            return Battle.Apply(s, BattleCommand.Use("skill.fire", new(2, 0))).Events.OfType<Hit>().First().Amount;
        }
        // Against a body of storm the fire that is left has the better of it; the frost has not.
        Assert.Equal((120, 112, 100), (Against("Storm", 1) > 119 ? 120 : 0, Against("Storm", 40), Against("Storm", 100)));
    }

    [Fact]
    public void What_ails_somebody_takes_hold_the_weaker_until_their_spirit_is_gone()
    {
        decimal[] Burns(int toll, int steadfast)
        {
            var rules = Small.With(Array.Empty<IActorPart>(), ("tuning", "\"clock\": {", $"\"affliction\": {{ \"pool\": \"nerve\", \"toll\": {toll} }}, \"clock\": {{"), ("species", Still, $"\"skills\": [\"skill.hit\"], \"gifts\": [{{\"number\": \"steadfast\", \"op\": \"flat\", \"amount\": {steadfast}, \"for\": [\"Fire\"]}}]"));
            var hero = Build.Of(rules.Content, "Hero", "kin.plain", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, new[] { "node.mains" }, new[] { Small.Item("club") });
            var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Build.Stack(rules.Content, "foe.post", 1, 1, Side.Enemy), new(2, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
            for (var n = 0; n < 2; n++) s = Battle.Apply(s, BattleCommand.Use("skill.fire", new(2, 0))).State;
            return s.Fighters[1].Statuses.Select(x => x.Amount).ToArray();
        }
        Assert.Equal(new[] { 5m, 5m }, Burns(10, 0));
        Assert.Equal(new[] { 2.5m, 2.5m }, Burns(10, 50));
        // The first takes all the nerve there is, and the second finds none.
        Assert.Equal(new[] { 2.5m, 5m }, Burns(100, 50));
    }
}
