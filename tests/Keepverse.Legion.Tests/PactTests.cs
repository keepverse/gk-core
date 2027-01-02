using System.Text.Json;
using Keepverse.Roster;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Legion.Tests;

/// <summary>Pacts and deeds in the game: who serves, how they come to trust, when they refuse, and what is told of them.</summary>
public class PactTests
{
    static readonly (LegionPart Legion, AltarPart Altar, PactPart Pacts, PatronPart Patron) Parts = (new(), new(), new(), new());
    static readonly RpgContent C = RpgContent.Load(Path.Combine(AppContext.BaseDirectory, "Fixture"), Parts.Legion, Parts.Altar, Parts.Pacts, Parts.Patron);
    static readonly Game G = new(C, () => 1, t => new LegionGamePart(Parts.Legion, t), t => new AltarPart(Parts.Altar, t), t => new RenownPart(t), t => new PactPart(Parts.Pacts, t), t => new PatronPart(Parts.Patron, t));

    static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);
    static RunState Do(RunState run, string command, object give)
    {
        var reply = G.Send(run, command, Give(give));
        Assert.Null(reply.Refusal);
        return G.Load(G.Save(reply.Run!));
    }
    static string No(RunState run, string command, object give) => G.Send(run, command, Give(give)).Refusal!;
    static PactsView View(RunState run) => (PactsView)G.Read(run, "pacts").Value!;
    static IReadOnlyList<RenownView> Told(RunState run) => (IReadOnlyList<RenownView>)G.Read(run, "renown").Value!;

    static RunState Called(int count)
    {
        var run = Purse.Gains(new RunState { Seed = 5, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 } } } }.WithStack("foe.walker", 3), 2000)
            with { Spoils = new Spoils(new[] { new Item("spare", "item.club", Rarity.Plain, 1, Array.Empty<string>()) }) };
        run = Do(run, "drop.take", new { item = "spare" });
        for (var i = 0; i < count; i++) run = Do(run, "altar.call", new { rite = "open", count = 1 });
        return run;
    }

    [Fact]
    public void Two_serve_at_once_and_a_third_needs_a_place()
    {
        var run = Called(3);
        var who = run.People.Skip(1).Select(p => p.Id).ToArray();
        Assert.Equal(new[] { true, true, false }, View(run).People.Select(p => p.Bound));
        Assert.Contains("No pact binds", No(run, "legion.station", new { who = who[2], marches = true }));
        Assert.Contains("keep 2 pacts", No(run, "pact.bind", new { who = who[2] }));
        var (souls, price) = (Purse.Of(run), View(run).Price);
        run = Do(Do(run, "pact.place", new { }), "pact.bind", new { who = who[2] });
        Assert.Equal((souls - price, 2 * price, 3), (Purse.Of(run), View(run).Price, View(run).Places.Now));
        run = Do(run, "legion.station", new { who = who[2], marches = true });
        Assert.Contains("camp first", No(run, "pact.release", new { who = who[2] }));
        // Whoever is let go forgets nothing.
        Assert.Contains("only won by marching", No(run, "pact.ritual", new { who = who[0] }));
        run = Do(run, "pact.release", new { who = who[0] });
        Assert.True(View(run).People[0] is { Bound: false, Loyalty: 300 });
    }

    [Fact]
    public void Defeats_cost_trust_until_they_will_not_march_and_wins_bring_it_back()
    {
        var run = Called(1);
        var who = run.People[1].Id;
        run = Do(run, "legion.station", new { who, marches = true });
        for (var lost = 1; lost <= 10; lost++) run = Do(Do(run, "contract.take", new { contract = run.Offers[0].Id }), "battle.leave", new { });
        Assert.Equal((200, false, true), (View(run).People[0].Loyalty, View(run).People[0].Refuses, run.People[1].Legion is null));
        run = Do(Do(run, "contract.take", new { contract = run.Offers[0].Id }), "battle.leave", new { });
        Assert.Equal((190, true, Person.Resting), (View(run).People[0].Loyalty, View(run).People[0].Refuses, run.People[1].Legion));
        Assert.Contains("lost faith", No(run, "legion.station", new { who, marches = true }));
        Assert.Equal((11, 0), Told(run).Where(d => d.Who == who).Select(d => (d.Fights, d.Won)).Single());
        run = Do(Do(run, "pact.ritual", new { who }), "legion.station", new { who, marches = true });
        Assert.Null(run.People[1].Legion);
    }

    [Fact]
    public void Trust_makes_them_stronger_and_what_they_did_is_told()
    {
        var run = Called(1);
        var who = run.People[1].Id;
        int Hp(RunState r) => G.Rules.Stats(r.BuildOf(G.Rules, r.Find(who)!)).MaxHp;
        var before = Hp(run);
        var sworn = run.With(who, p => p with { Kept = p.Kept.With(PactPart.Name, new Pact(800, true)) });
        Assert.Equal(before * 120 / 100, Hp(sworn));
        Assert.Equal(2, View(sworn).People[0].Gifts.Count);

        run = Do(Do(run, "legion.station", new { who, marches = true }), "contract.take", new { contract = run.Offers[0].Id });
        while (run.Live!.Outcome == Outcome.None) run = G.Send(run, "battle.act", Give(Greedy.Choose(run.Live))).Run!;
        var fallen = FightStory.Of(G.Rules, run).Fallen.Count(f => f.Side == Side.Enemy && f.By is not null && run.Live.Fighters.Single(x => x.Name == f.By).Build.Unique);
        run = Do(run, "battle.leave", new { });
        // One of them may only have gone down.
        Assert.InRange(Told(run).Sum(d => d.Felled), fallen - 1, fallen);
        Assert.True(View(run).People[0].Loyalty > 300);
    }

    /// <summary>A hungry day takes loyalty, and never the last of it.</summary>
    [Fact]
    public void Hunger_wears_trust_down_but_makes_nobody_refuse()
    {
        var run = Called(1);
        var who = run.People[1].Id;
        var part = new PactPart(Parts.Pacts, new GameTable(G.Rules, (r, _) => new RunStep(r, Array.Empty<BattleEvent>()), () => Array.Empty<IGamePart>()));
        var hungry = part.Starved(run, who);
        Assert.InRange(View(hungry).People[0].Loyalty, 260, 299);
        for (var day = 0; day < 20; day++) hungry = part.Starved(hungry, who);
        Assert.Equal((200, false), (View(hungry).People[0].Loyalty, View(hungry).People[0].Refuses));
    }

    /// <summary>A patron stays in camp and lends the hero some of what they strike with. The first costs nothing.</summary>
    [Fact]
    public void A_patron_stands_behind_the_hero_and_does_not_march()
    {
        var run = Called(2);
        var (ann, ben) = (run.People[1].Id, run.People[2].Id);
        decimal Strike(RunState r) => G.Rules.Stats(r.HeroBuild(G.Rules)) is var s ? s.Ability(s.Strike!).Damage : 0;
        var (bare, souls) = (Strike(run), Purse.Of(run));
        run = Do(run, "patron.name", new { who = ann });
        var lends = ((PatronView)G.Read(run, "patron").Value!).Lends.Single(l => l.Who == ann);
        Assert.Equal((bare * (1 + lends.Power / 100), souls), (Strike(run), Purse.Of(run)));
        Assert.Equal(lends.Power / 2, lends.Guard);
        Assert.Contains("stays in camp", No(run, "legion.station", new { who = ann, marches = true }));
        run = Do(run, "patron.name", new { who = ben });
        Assert.Equal(souls - 100, Purse.Of(run));
        run = Do(run, "legion.station", new { who = ann, marches = true });
        Assert.Contains("marches", No(run, "patron.name", new { who = ann }));
    }
}
