using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What skills cost: asked for first, paid by every body when it is done, and given back by the time of a round.</summary>
public sealed class CostTests
{
    const string Shove = "\"coef\": 1, \"cooldown\": 0, \"push\": 3";

    static RpgRules Costly(string costs, string more = "") => Small.With(Array.Empty<IActorPart>(), ("skills", Shove, Shove + $", \"costs\": {{{costs}}}{more}"));

    static BattleState Field(RpgRules rules, int bodies = 1, int? breath = null)
    {
        var hero = Small.Hero() with { Bodies = bodies };
        if (breath is { } left) hero = hero with { Known = hero.Known.With(PoolPart.Name, new Fills(rules.Content.Pools.All.ToDictionary(p => p.Id, p => p.Id == "breath" ? new Fill(left, 100) : new Fill(100, 100)))) };
        return Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, default) }, new Placed[] { new("foe-1", Small.Foe("post"), new(1, 0)), new("foe-2", Small.Foe("post"), new(0, 1)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
    }

    static readonly BattleCommand First = BattleCommand.Use("skill.shove", new(1, 0)), Second = BattleCommand.Use("skill.shove", new(0, 1));
    static int Breath(BattleState s) => s.Fighters[0].Fills.By["breath"].Left;
    static BattleState Do(BattleState s, BattleCommand c) => Battle.Apply(s, c) is { Refusal: null } step ? step.State : throw new InvalidOperationException(Battle.Refuse(s, c));

    [Fact]
    public void A_skill_is_paid_when_it_is_done_and_refused_when_it_cannot_be()
    {
        var s = Field(Costly("\"breath\": 60"));
        Assert.Equal(new[] { new CostView("breath", "Breath", 60) }, BattlePages.View(s, Scene.Any).Choices!.Skills.Single(k => k.Id == "skill.shove").Costs);
        s = Do(s, First);
        Assert.Equal(40, Breath(s));
        // A round gives back 5. It is below half now, and that slows it at once.
        s = Do(s, BattleCommand.End);
        Assert.Equal((45, 8), (Breath(s), s.Fighters[0].Stats.Speed));
        Assert.Equal("Needs 60 Breath, and there is 45.", Battle.Refuse(s, Second));
        Assert.DoesNotContain(Second, Battle.Legal(s));
    }

    [Fact]
    public void Nobody_pays_half()
    {
        var s = Field(Costly("\"breath\": 10, \"nerve\": 70"));
        Assert.Equal("Needs 70 Nerve, and there is 60.", Battle.Refuse(s, First));
        Assert.Equal(100, Breath(s));
    }

    [Fact]
    public void Health_is_given_by_every_body_and_never_the_last_of_it_unless_the_skill_says_so()
    {
        var three = Do(Field(Costly("\"hp\": 10"), bodies: 3), First);
        Assert.Equal(300 - 30, three.Fighters[0].Hp);
        Assert.Equal("Needs 100 Health, and there is 99.", Battle.Refuse(Field(Costly("\"hp\": 100")), First));
        Assert.Equal((Outcome.Lost, 0), Battle.Apply(Field(Costly("\"hp\": 100", ", \"deadly\": true")), First).State is var dead ? (dead.Outcome, dead.Fighters[0].Hp) : default);
    }

    [Fact]
    public void Less_than_nothing_is_what_it_gives_back_and_never_more_than_there_can_be()
    {
        Assert.Equal(70, Breath(Do(Field(Costly("\"breath\": -40"), breath: 30), First)));
        Assert.Equal(100, Breath(Do(Field(Costly("\"breath\": -40"), breath: 90), First)));
    }

    /// <summary>Every blow of the hero costs much, and there is a skill that everybody knows, which gives it back and leaves one open.</summary>
    static readonly RpgRules Breathing = Small.With(Array.Empty<IActorPart>(), ("skills", Shove, Shove + ", \"costs\": {\"breath\": 60}"),
        ("skills", "\"range\": 0, \"coef\": 1, \"cooldown\": 0 }", "\"range\": 0, \"coef\": 1, \"cooldown\": 0, \"costs\": {\"breath\": 60} },\n  {\"id\": \"skill.rest\", \"only\": \"-\", \"name\": \"Rest\", \"text\": \"-\", \"slot\": \"Main\", \"tags\": [], \"shape\": \"friend\", \"range\": 0, \"cooldown\": 0, \"status\": \"status.stun\", \"everybody\": true, \"costs\": {\"breath\": -70}}"));

    static readonly BattleCommand Hit = BattleCommand.Use("skill.hit", new(1, 0));

    [Fact]
    public void Everybody_knows_what_is_for_everybody_and_a_refusal_names_what_gives_it_back()
    {
        var s = Field(Breathing, breath: 45);
        Assert.All(s.Fighters, f => Assert.Contains("skill.rest", f.Stats.Actor.Actions));
        Assert.Equal("Needs 60 Breath, and there is 45. Rest gives it back.", Battle.Refuse(s, Hit));
        var rest = BattleCommand.Use("skill.rest", default);
        var left = BattlePages.Preview(s, Battle.Imagine(s, rest), rest).Outcomes.Single(o => o.Actor == "hero").Pools.Single();
        Assert.Equal((new Change(45, 100), 100), (left.Left, left.Most));
    }

    [Fact]
    public void A_mind_strikes_while_it_can_pay_and_gets_its_breath_back_when_it_cannot()
    {
        var s = Field(Breathing);
        var done = new List<string>();
        for (var turn = 0; turn < 2; turn++)
        {
            var step = Battle.Apply(s, BattleCommand.End);
            s = step.State;
            done.AddRange(step.Events.OfType<Acted>().Where(a => a.Actor == "foe-1").Select(a => a.Skill));
        }
        // The post knows its blow and what everybody knows; the blow costs more than half of what it has.
        Assert.Equal(new[] { "skill.hit", "skill.rest" }, done.Take(2));
    }

    [Fact]
    public void What_somebody_comes_with_is_what_they_have_and_thrift_makes_it_last()
    {
        Assert.NotNull(Battle.Refuse(Field(Costly("\"breath\": 60"), breath: 59), First));
        var thrifty = Small.With(Array.Empty<IActorPart>(), ("skills", Shove, Shove + ", \"costs\": {\"breath\": 60}"), ("species", "\"skills\": [\"skill.hit\"], \"gifts\": []", "\"skills\": [\"skill.hit\"], \"gifts\": [{\"number\": \"thrift\", \"op\": \"flat\", \"amount\": 100, \"for\": [\"Breath\"]}]"));
        Assert.Equal(70, Breath(Do(Field(thrifty), First)));
    }
}
