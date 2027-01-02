using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What the board says, against who then stands on the field, on the real pack.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class BoardTests
{
    static readonly Run Rules = new(Pack.Rules);
    static readonly Game Game = new(Pack.Content, () => 1);

    static Item Plain(string item) => new("any", item, Rarity.Plain, 1, Array.Empty<string>());

    static IEnumerable<(string, int)> Told(RunState run, Offer offer) =>
        ((IReadOnlyList<ContractView>)Game.Read(run, "contracts").Value!).Single(c => c.Id == offer.Id).Foes.Select(f => (f.Name, f.Bodies));

    static IEnumerable<(string, int)> Come(RunState run, Offer offer)
    {
        var s = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, offer.Fight)).State;
        var late = s.Arrivals.Select(a => (a.Build.Name, Pack.Rules.Stats(new Subject(a.Build, Array.Empty<Status>(), s.Twists)).StartBodies));
        return s.Fighters.Where(f => f.Side == Side.Enemy).Select(f => (f.Build.Name, f.StartBodies)).Concat(late).Where(f => f.StartBodies > 0);
    }

    [Fact]
    public void Nobody_is_promised_who_does_not_come()
    {
        var c = Pack.Content;
        var items = c.Bases.All.Select(b => Plain(b.Id)).Concat(c.Fabled.All.Select(f => Plain(f.Base) with { Rarity = Rarity.Fabled, Fabled = f.Id }))
            .Concat(c.Affixes.All.Select(a => Plain(c.Bases.All.First(b => a.Slots.Contains(b.Slot)).Id) with { Affixes = new[] { a.Id } })).ToArray();
        Parallel.ForEach(from path in new[] { "Ram", "Kiln", "Captain" } from level in Enumerable.Range(1, 10) from seed in Enumerable.Range(1, 12) select (path, level, seed), x =>
        {
            var run = GrownHero.Of(x.path, x.level).Run((ulong)x.seed * 32452843);
            foreach (var offer in run.Offers)
            {
                Assert.Equal(Come(run, offer), Told(run, offer));
                // No captain sends those it leads home.
                Assert.Equal(offer.Fight.Foes.Count + (offer.Fight.Late is null ? 0 : 1), Told(run, offer).Count());
            }
            if (x.seed > 1 || run.Offers.FirstOrDefault(o => o.Fight.Captain is not null) is not { } led) return;
            foreach (var item in items)
            {
                var worn = led with { Fight = led.Fight with { Foes = led.Fight.Foes.Select(f => f.Elite ? f with { Wears = item with { Level = x.level } } : f).ToArray() } };
                var board = run with { Offers = new[] { worn } };
                Assert.Equal(Come(board, worn), Told(board, worn));
            }
        });
    }

    [Fact]
    public void A_captain_who_fell_does_not_come_back_while_others_are_left()
    {
        for (var seed = 1UL; seed <= 4; seed++)
        {
            var run = GrownHero.Of("Ram", 6).Run(seed * 49979687);
            var (dead, kinds) = (new HashSet<string>(), new Dictionary<string, string>());
            for (var i = 0; i < 40; i++)
            {
                var led = run.Offers.Where(o => o.Fight.Captain is not null).ToArray();
                Assert.Equal(led.Length, led.Select(o => o.Fight.Captain!.Title).Distinct().Count());
                Assert.DoesNotContain(led, o => dead.Contains(o.Fight.Captain!.Title!));
                // A name is of one kind, whoever it is and whenever they come.
                Assert.All(led, o => Assert.Equal(o.Fight.Captain!.Species, kinds.TryGetValue(o.Fight.Captain!.Title!, out var kind) ? kind : kinds[o.Fight.Captain!.Title!] = o.Fight.Captain!.Species));
                dead.Add(led[0].Fight.Captain!.Title!);
                run = Beat(run, led[0]);
            }
            Assert.Equal(dead.Order(), run.Fallen.Order());
        }
    }

    /// <summary>The captain alone against a host nobody runs away from.</summary>
    static RunState Beat(RunState run, Offer offer)
    {
        var alone = offer with { Fight = offer.Fight with { Foes = new[] { offer.Fight.Captain! }, Late = null, Twists = Array.Empty<string>() } };
        var now = Rules.Take(run with { Offers = new[] { alone }, Stacks = run.Stacks.Select(s => s with { Species = "species.bowman", Bodies = 200 }).ToArray() }, offer.Id).Run;
        while (now.Live!.Outcome == Outcome.None) now = Rules.Act(now, Greedy.Choose(now.Live)).Run;
        Assert.Equal(Outcome.Won, now.Live.Outcome);
        now = Rules.Leave(now).Run;
        return Rules.TakeDrop(now, now.Spoils!.Items[0].Id).Run with { Stacks = run.Stacks, Bag = Array.Empty<Item>(), People = run.People };
    }
}
