using System.Text.Json;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>A species is a kind of actor, and hero, commander and stack are places. Whoever stands in one is made the
/// same way and plays by the same rules.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class OneActorTests
{
    static readonly RpgContent C = Pack.Content;

    public static IEnumerable<object[]> Everyone => C.Species.All.Select(s => new object[] { s.Id });

    [Theory]
    [MemberData(nameof(Everyone))]
    public void Any_species_leads_a_warband_from_creation_to_the_end_of_a_fight_with_what_it_was_born_with(string species)
    {
        var run = new Run(Pack.Rules);
        var step = run.Create(5, "Wren", species, null, C.Tuning.StartStacks[0], Pack.Scores(4, 1, 1, 3, 1));
        // Nobody begins as a kind dearer than a whole warband, but one of them leads as well as anybody.
        if (!C.Begins(C.Species[species]))
        {
            Assert.Contains("Nobody begins as", step.Refusal);
            step = run.Create(5, "Wren", C.Species.All.First(C.Begins).Id, null, C.Tuning.StartStacks[0], Pack.Scores(4, 1, 1, 3, 1));
            step = step with { Run = step.Run.With(RunState.HeroId, p => p with { Species = species }) };
        }
        Assert.Null(step.Refusal);
        step = run.Take(step.Run, step.Run.Offers[0].Id);
        var (hero, blow) = (step.Run.Live!.Fighters[0], C.Species[species].Blow);
        Assert.Equal((species, 1, true), (hero.Build.Species, hero.StartBodies, hero.Alive || step.Events.Count > 0));
        Assert.Equal((blow.Power, blow.Range), (hero.Stats.Power, hero.Stats.Ability(hero.Stats.Strike!).Range));
        while (step.Run.Live!.Outcome == Outcome.None) step = run.Act(step.Run, Greedy.Choose(step.Run.Live));
        Assert.Null(run.Leave(step.Run).Refusal);
    }

    [Theory]
    [MemberData(nameof(Everyone))]
    public void Any_species_stands_in_a_stack_on_either_side(string species)
    {
        var hero = Build.Of(C, "H", "species.korrin", 3, Pack.Scores(4, 1, 1, 3, 3), Array.Empty<string>(), new[] { Pack.Item("base.hook-axe", 3) });
        var (own, foe) = (Build.Stack(C, species, 3, 3, Side.Warband, hero), Build.Stack(C, species, 3, 3, Side.Enemy));
        var state = Battle.Start(Pack.Rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(-3, 2)), new("troops", own, new(-3, 1)) }, new Placed[] { new("foe-1", foe, new(2, -1)) },
            new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
        Assert.Equal((3, 3), (state.Fighters[1].Bodies, state.Fighters[2].Bodies));
        while (state.Outcome == Outcome.None) state = Battle.Apply(state, Greedy.Choose(state)).State;
        // Nobody orders the enemy, so every species has a mind; and a follower is whoever the hero manages, not a kind.
        Assert.True(state.Fighters[1].IsManagedBy(state.Fighters[0]));
    }

    [Fact]
    public void What_a_species_brings_does_not_ask_who_it_is()
    {
        foreach (var species in C.Species.All)
        {
            var unarmed = Array.Empty<Item>();
            var someone = Pack.Rules.Stats(Build.Of(C, "S", species.Id, 1, C.Attributes.All.ToDictionary(a => a.Id, _ => 0), Array.Empty<string>(), unarmed));
            var body = Pack.Rules.Stats(Build.Stack(C, species.Id, 1, 1, Side.Warband));
            Assert.Equal((body.MaxHp, body.Power, body.Armour, body.Move, body.Speed), (someone.MaxHp, someone.Power, someone.Armour, someone.Move, someone.Speed));
            Assert.Equal(body.Actor.Tags, someone.Actor.Tags);
            Assert.Superset(body.Actor.Actions.ToHashSet(), someone.Actor.Actions.ToHashSet());
        }
    }

    [Theory]
    [MemberData(nameof(Everyone))]
    public void A_body_grows_alike_on_either_side_and_someone_of_its_kind_spends_every_point(string species)
    {
        for (var level = 1; level <= 30; level++)
        {
            Stats Of(Side side) => Pack.Rules.Stats(Build.Stack(C, species, level, 3, side));
            var (own, foe) = (Of(Side.Warband), Of(Side.Enemy));
            Assert.Equal((own.MaxHp, own.Power, own.Armour), (foe.MaxHp, foe.Power, foe.Armour));
            var scores = Build.ScoresOf(C, species, level);
            Assert.Equal(C.Tuning.PointsAt(level), scores.Values.Sum(v => v - 1));
            Assert.Equal(C.Attributes.All.Select(a => a.Id).Order(), scores.Keys.Order());
        }
    }

    /// <summary>An elite is as strong as its level, its points and its gear make anyone; nothing else is added.</summary>
    /// <summary>A captain's name is somebody: the same kind, trait and love wherever it turns up, as long as names last.</summary>
    [Fact]
    public void A_captain_is_the_same_person_on_every_board()
    {
        var run = GrownHero.Of("Ram", 7).Run(11);
        var met = new List<Foe>();
        for (var board = 0; board < 12; board++)
        {
            met.AddRange(run.Offers.SelectMany(o => o.Fight.Foes).Where(f => f.Elite));
            run = new Run(Pack.Rules).TakeDrop(run with { Spoils = new Spoils(new[] { Pack.Item("base.coat", 1) }) }, "base.coat1").Run;
        }
        Assert.All(run.Offers, o => Assert.Equal(o.Fight.Foes.Count(f => f.Elite), o.Fight.Foes.Where(f => f.Elite).Select(f => f.Title).Distinct().Count()));
        var kinds = met.GroupBy(f => f.Title!).Where(g => g.Count() > 1).Select(g => g.Select(f => f.Species).Distinct().Count()).ToArray();
        Assert.True(kinds.Length > 5 && kinds.Count(n => n == 1) >= kinds.Length * 3 / 4, string.Join(" ", kinds));
        Assert.All(met.GroupBy(f => (f.Title, f.Species)), g => Assert.Single(g.Select(f => (f.Trait, f.Leans)).Distinct()));
    }

    /// <summary>However many captains were met in however many ways, there is another board.</summary>
    [Fact]
    public void A_board_is_drawn_even_when_every_way_of_every_captain_was_seen()
    {
        var run = GrownHero.Of("Ram", 9).Run(3) with { Spoils = new Spoils(new[] { Pack.Item("base.coat", 1) }) };
        run = run with { Captains = C.Species.All.SelectMany(s => C.Openings.All.Select(o => new Captain(s.Id, o.Id))).ToArray() };
        Assert.Equal(C.Tuning.Offers.Count, new Run(Pack.Rules).TakeDrop(run, run.Spoils!.Items[0].Id).Run.Offers.Count);
    }

    /// <summary>However few are left, somebody has work for them.</summary>
    [Fact]
    public void A_hero_alone_still_finds_contracts()
    {
        foreach (var level in new[] { 1, 2, 4, 7, 10 })
        {
            var alone = GrownHero.Of("Ram", level).Run(3) with { Stacks = Array.Empty<Stack>(), Spoils = new Spoils(new[] { Pack.Item("base.coat", 1) }) };
            var offers = new Run(Pack.Rules).TakeDrop(alone, alone.Spoils!.Items[0].Id).Run.Offers;
            Assert.Equal(C.Tuning.Offers.Count, offers.Count);
            // No captain waits for somebody who has nobody, but where one is sure.
            Assert.All(offers.Where(o => !C.Tuning.Offers.Single(r => r.Name == o.Kind).EliteSure), o => Assert.Null(o.Fight.Captain));
        }
    }

    [Fact]
    public void An_elite_is_someone_the_player_could_be()
    {
        var (player, hero) = (GrownHero.Of("Ram", 10), GrownHero.Of("Ram", 10).Run(1).HeroBuild(Pack.Rules));
        foreach (var (offer, foe) in Enumerable.Range(1, 60).SelectMany(seed => player.Run((ulong)seed).Offers).Where(o => o.Fight.Captain is not null).Select(o => (o, o.Fight.Captain!)))
        {
            var elite = offer.Fight.Elite(C, foe, hero);
            var twin = Build.Of(C, "T", foe.Species, elite.Level, elite.Scores, elite.Nodes, new[] { offer.Promised }) with { Traits = elite.Traits };
            Stats One(Build b) => Pack.Rules.Stats(b);
            Assert.Equal((One(twin).MaxHp, One(twin).Power, One(twin).Armour, One(twin).Speed), (One(elite).MaxHp, One(elite).Power, One(elite).Armour, One(elite).Speed));
            Assert.Contains(elite.Traits.Single(), C.Species[foe.Species].Traits);
            var field = Battle.Start(Pack.Rules, offer.Fight.Setup(C, new[] { hero }, Array.Empty<Build>())).State.Fighters.Where(f => f.Side == Side.Enemy).ToArray();
            Assert.All(field.Where(f => !f.Build.Unique), f => Assert.True(f.IsManagedBy(field.Single(x => x.Build.Unique))));
            // What it wears works for it, and no weapon would serve it much better.
            Assert.DoesNotContain(One(elite).Actor.Locked, g => g.Source == offer.Promised.Base || offer.Promised.Affixes.Contains(g.Source));
            decimal Strike(string weapon) => One(elite with { Gear = new[] { Pack.Item(weapon, 1) } }) is var s ? s.Ability(s.Strike!).Damage : 0;
            if (C.Bases[offer.Promised.Base].Slot == GearSlot.Weapon) Assert.True(Strike(offer.Promised.Base) >= 0.85m * C.Bases.All.Where(b => b.Slot == GearSlot.Weapon).Max(b => Strike(b.Id)));
        }
    }

    [Fact]
    public void A_save_from_before_species_were_one_kind_goes_on_in_the_middle_of_its_fight()
    {
        var run = Save.Read(Pack.Rules, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saves", "v1-battle.json")));
        Assert.Equal((RunState.CurrentVersion, "species.korrin", "species.swordsman"), (run.Version, run.Hero.Species, run.Stacks.Single().Species));
        // The field has grown since, so its commands may not stand; everyone is on it, and the fight can be fought.
        Assert.All(run.Live!.Fighters, f => Assert.True(f.At >= 0));
        Assert.NotEmpty(Battle.Legal(run.Live));
        Assert.All(run.Battle!.Fight.Foes, f => Assert.StartsWith("species.", f.Species));
        Assert.Equal(Save.Write(run), Save.Write(Save.Read(Pack.Rules, Save.Write(run))));
    }

    [Fact]
    public void Stacks_of_an_old_save_get_ids_that_are_never_given_again()
    {
        var run = Save.Read(Pack.Rules, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saves", "v2-battle.json")));
        Assert.Equal((1, RunState.StackId(1)), (run.Born, run.Stacks.Single().Id));
        var two = run.WithStack("species.bowman", 2);
        var three = (two with { Stacks = two.Stacks.Take(1).ToArray() }).WithStack("species.bowman", 2);
        Assert.Equal(new[] { RunState.StackId(1), RunState.StackId(3) }, three.Stacks.Select(s => s.Id));
    }

    /// <summary>A contract was the fight itself once; now it leads to one and keeps what it pays.</summary>
    [Fact]
    public void A_save_from_before_fights_goes_on_and_its_contract_still_pays()
    {
        var run = Save.Read(Pack.Rules, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saves", "v2-battle.json")));
        var (fight, taken) = (run.Battle!.Fight, run.Taken!);
        Assert.Equal((RunState.CurrentVersion, Offer.Maker), (run.Version, fight.From));
        Assert.Equal(("Smoke under Gallow Hill", taken.Promised.Id, taken.Fight.Title), (fight.Title, fight.Captain!.Wears!.Id, fight.Title));
        Assert.NotEmpty(Battle.Legal(run.Live!));
        Assert.Equal(Save.Write(run), Save.Write(Save.Read(Pack.Rules, Save.Write(run))));
        var left = new Run(Pack.Rules).Leave(run).Run;
        Assert.Equal(("camp", null, 3), (left.Place, left.Taken, left.Offers.Count));
        Assert.True(left.News!.Xp < taken.Xp);
    }
}
