using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A rule of fighting comes from outside, with words of its own in the pack. Nothing of the engine is edited for it.</summary>
public sealed class OpenEngineTests
{
    /// <summary>A hide that stops all of a small blow, an effect that shoves everybody, and a question about round numbers.</summary>
    sealed class Hide : IActorPart
    {
        public string Id => "hide";
        public Vocabulary Words => new(new[] { new ChannelWord("hide", 0, "hide") })
        {
            Steps = new Dictionary<string, Func<Node, string, IBlowStep>> { ["hide"] = (n, id) => new Stops(id, n.Number("below")) },
            Effects = new EffectKind[] { new("Cheer", null, h => { foreach (var f in h.Field.Living.Where(f => f.Side == h.Owner.Side).ToArray()) if (h.Once()) h.Gain(f, "status.spark", 1, 1); }) },
            Conditions = new Dictionary<string, Func<Question, Condition>> { ["everyOther"] = q => { var n = (int)q.Number; return (_, _, h) => h.Damage % n == 0; } },
        };
        public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver();

        sealed class Giver : IContributor<Subject>
        {
            public string Id => "hide";
            public Contributed From(Subject s) => Contributed.Nothing("-");
        }

        sealed record Stops(string Id, decimal Below) : IBlowStep
        {
            public void Take(Harming b)
            {
                if (b.On.Stats.Share("hide", b.Tags) <= 0 || b.Amount >= Below) return;
                b.Amount = 1;
                b.Because(Id);
            }
        }
    }

    /// <summary>The tiny game with these words in place of those.</summary>
    static RpgRules With(params (string File, string Old, string New)[] changes)
    {
        var files = RpgContent.Files.ToDictionary(f => f, f => File.ReadAllText(Path.Combine(Small.Folder, f + ".json")));
        foreach (var (file, old, now) in changes)
        {
            Assert.Contains(old, files[file]);
            files[file] = files[file].Replace(old, now);
        }
        return new(RpgContent.Parse(files, new Hide()));
    }

    static BattleStep Struck(RpgRules rules, string nodes = "")
    {
        var c = rules.Content;
        var hero = Build.Of(c, "Hero", "kin.plain", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, nodes.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => "node." + n).ToArray(), new[] { Small.Item("club") });
        var foe = Build.Stack(c, "foe.post", 1, 1, Side.Enemy);
        var start = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(0, 0)) }, new Placed[] { new("foe-1", foe, new(1, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>()));
        return Battle.Apply(start.State, BattleCommand.Use("skill.hit", new(1, 0)));
    }

    const string LastStep = "{ \"id\": \"crowd\"", MoreDamage = "{\"number\": \"damage\", \"op\": \"more\", \"amount\": 50, \"for\": [\"Melee\"]}";

    [Fact]
    public void A_step_of_a_blow_comes_with_a_system_and_stands_where_the_pack_puts_it()
    {
        Hit Lands(RpgRules rules) => Struck(rules).Events.OfType<Hit>().First(h => h.By == "hero");
        var step = ("blow", LastStep, "{ \"id\": \"hide\", \"step\": \"hide\", \"below\": 1000, \"on\": [\"Hit\"] }, " + LastStep);
        var thick = ("species", "\"skills\": [\"skill.hit\"], \"gifts\": []", "\"skills\": [\"skill.hit\"], \"gifts\": [{\"number\": \"hide\", \"op\": \"flat\", \"amount\": 1}]");
        var plain = Lands(With()).Amount;
        Assert.True(plain > 1);
        Assert.Equal(plain, Lands(With(step)).Amount);
        Assert.Equal(plain, Lands(With(thick)).Amount);
        Assert.Equal((1, "hide"), (Lands(With(step, thick)).Amount, Lands(With(step, thick)).Boosts.Single()));
        Assert.Contains("is not a kind of step", Assert.Throws<ContentException>(() => With(("blow", "\"step\": \"armour\"", "\"step\": \"armor\""))).Message);
    }

    [Fact]
    public void An_effect_and_a_question_come_with_a_system()
    {
        var cheer = "{\"trigger\": \"Hit\", \"effect\": \"Cheer\", \"at\": \"self\"}";
        Assert.Contains(Struck(With(("tree", MoreDamage, cheer)), "more").Events.OfType<StatusChanged>(), e => e.Actor == "hero" && e.Status.Id == "status.spark");
        var asked = cheer.Replace("\"at\": \"self\"", "\"at\": \"self\", \"if\": {\"not\": {\"everyOther\": 1}}");
        Assert.DoesNotContain(Struck(With(("tree", MoreDamage, asked)), "more").Events.OfType<StatusChanged>(), e => e.Actor == "hero");
        var either = cheer.Replace("\"at\": \"self\"", "\"at\": \"self\", \"if\": {\"any\": [{\"ownBelow\": 1}, {\"otherBelow\": 100}]}");
        Assert.Contains(Struck(With(("tree", MoreDamage, either)), "more").Events.OfType<StatusChanged>(), e => e.Actor == "hero");
        Assert.Contains("unknown question 'evry'", Assert.Throws<ContentException>(() => With(("tree", MoreDamage, cheer.Replace("\"at\": \"self\"", "\"at\": \"self\", \"if\": {\"evry\": 1}")))).Message);
    }

    [Fact]
    public void A_chain_of_answers_has_an_end()
    {
        // Who fells nobody and only struck strikes again, for it was a hit: without an end this would never stop.
        var again = "{\"trigger\": \"Hit\", \"effect\": \"Strike\", \"amount\": 1, \"at\": \"other\", \"limit\": \"none\"}";
        var rules = With(("tree", MoreDamage, again));
        Assert.Equal(1 + rules.Content.Tuning.ChainDepth, Struck(rules, "more").Events.OfType<Hit>().Count(h => h.By == "hero"));
    }
}
