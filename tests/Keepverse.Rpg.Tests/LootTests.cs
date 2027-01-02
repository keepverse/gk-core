using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What the real pack offers a hero who takes, wears and grows.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class LootTests
{
    static readonly Run Rules = new(Pack.Rules);

    static RunState New(string path, ulong seed, string? weapon) => GrownHero.Of(path, 1) is var h
        ? Rules.Create(seed, "Ada", h.Species, weapon, Pack.Content.Tuning.StartStacks[0], h.Scores).Run : null!;

    static readonly Game Game = new(Pack.Content, () => 1);
    static T Page<T>(RunState run, string page) => Assert.IsAssignableFrom<T>(Game.Read(run, page).Value);

    /// <summary>The spoils of a win on this contract, with the hero standing or not. A few stand where a host of ours waits,
    /// so that the fight is short whatever the contract.</summary>
    static RunState Win(RunState run, Offer offer, bool heroFell)
    {
        var foe = new Foe("species.spearman", heroFell ? 12 : 1, false, null, new(-4, 3));
        var easy = offer with { Fight = offer.Fight with { Foes = new[] { foe }, Late = null, Twists = Array.Empty<string>(), Ground = Array.Empty<GroundAt>() } };
        var now = Rules.Take(run with { Offers = new[] { easy }, Stacks = new[] { new Stack("stack-1", foe.Species, 200) } }, offer.Id).Run;
        while (now.Live!.Outcome == Outcome.None)
            now = Rules.Act(now, heroFell && now.Live.Fighters[0].Alive ? BattleCommand.End : Greedy.Choose(now.Live)).Run;
        Assert.True(now.Live.Outcome == Outcome.Won, $"round {now.Live.Round}: " + string.Join(" | ", now.Live.Fighters.Select(f => $"{f.Name} {f.Build.Species} {f.Hp}/{f.MaxHp} str {f.Stats.Ability(f.Stats.Strike!).Damage:0} arm {f.Stats.Armour:0.0} ctl {f.Stats.Control} {f.Hex} {string.Join(",", f.Statuses.Select(x => x.Id))}")));
        Assert.Equal((Outcome.Won, heroFell), (now.Live.Outcome, now.Live.Fighters[0].Fell));
        return Rules.Leave(now).Run with { Stacks = run.Stacks };
    }

    [Theory]
    [InlineData("Ram", "base.hook-axe")]
    [InlineData("Kiln", "base.ember-staff")]
    [InlineData("Captain", "base.long-bow")]
    [InlineData("Ram", null)]
    public void Everything_on_the_table_is_of_use_and_the_harder_contract_promises_more(string path, string? weapon)
    {
        var c = Pack.Content;
        for (var seed = 1UL; seed <= 6; seed++)
        {
            var run = New(path, seed, weapon);
            for (var i = 0; i < 12; i++)
            {
                var (safe, bold) = (run.Offers[0].Promised, run.Offers[2].Promised);
                (Rarity, int) Worth(Item x) => (x.Rarity, x.Level);
                Assert.Contains(run.Offers, o => Worth(o.Promised).CompareTo(Worth(safe)) > 0);
                Assert.Contains(run.Offers, o => Worth(o.Promised).CompareTo(Worth(bold)) < 0);
                Assert.All(Page<IReadOnlyList<ContractView>>(run, "contracts"), v => Assert.NotEmpty(v.Changes));
                // Whoever leads a contract can use all of what it wears.
                foreach (var o in run.Offers.Where(o => o.Fight.Captain is not null))
                    Assert.DoesNotContain(Rules.Take(run, o.Id).Run.Live!.Fighters.SelectMany(f => f.Side == Side.Enemy ? f.Stats.Actor.Locked : Array.Empty<Contribution>()),
                        g => g.Source == o.Promised.Base || g.Source == o.Promised.Fabled || o.Promised.Affixes.Contains(g.Source));

                run = Win(run, run.Offers[i % 3], heroFell: false);
                Assert.Equal(3, run.Spoils!.Items.Count);
                // The promise was made before this fight; the rest is drawn for the hero as they are now.
                Assert.All(Page<DropView>(run, "drop").Items, d => Assert.NotEmpty(d.Changes));
                if (run.Won == c.Tuning.Contract.FabledWin) Assert.Contains(run.Spoils.Items, x => x.Fabled is not null);
                var pick = run.Spoils.Items[i % 3];
                run = Rules.Wear(Rules.TakeDrop(run, pick.Id).Run, pick.Id).Run;
                while (run.Hero.PointsLeft(c) > 0) run = Rules.Raise(run, run.Hero.Scores.OrderByDescending(s => s.Value).First().Key).Run;
            }
        }
    }

    [Fact]
    public void A_fabled_item_comes_back_only_after_the_others()
    {
        var again = 0;
        for (var seed = 1UL; seed <= 6; seed++)
        {
            var run = New("Ram", seed, "base.hook-axe").With(RunState.HeroId, x => x with { Xp = 2000 });
            var since = new List<string>();
            void See(IEnumerable<Item> items)
            {
                foreach (var id in items.Select(i => i.Fabled).OfType<string>())
                {
                    // Everything this hero could be offered, on a board or a table, has passed by before one is seen again.
                    if (since.Contains(id))
                    {
                        Assert.Equal(Pack.Content.Fabled.All.Count, since.Count);
                        since.Clear();
                        again++;
                    }
                    since.Add(id);
                }
            }
            for (var i = 0; i < 24; i++)
            {
                See(run.Offers.Select(o => o.Promised));
                var taken = run.Offers[0].Promised.Id;
                run = Win(run, run.Offers[0], heroFell: false);
                See(run.Spoils!.Items.Where(x => x.Id != taken));
                run = Rules.TakeDrop(run, run.Spoils.Items[0].Id).Run.With(RunState.HeroId, x => x with { Xp = 2000 }) with { Bag = Array.Empty<Item>() };
            }
        }
        Assert.True(again >= 5, $"only {again} came back");
    }

    [Fact]
    public void A_fallen_hero_costs_a_prize_and_the_table_says_so()
    {
        var run = New("Captain", 3, "base.long-bow");
        var stood = Page<DropView>(Win(run, run.Offers[0], heroFell: false), "drop");
        Assert.Equal((3, (string?)null), (stood.Items.Count, stood.Cost));
        var fell = Page<DropView>(Win(run, run.Offers[0], heroFell: true), "drop");
        Assert.Equal((2, "Ada fell in the fight. That cost you 1 of 3 prizes."), (fell.Items.Count, fell.Cost));
    }
}
