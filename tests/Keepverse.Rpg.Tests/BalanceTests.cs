using System.Text.Json;
using System.Collections.Concurrent;
using System.Globalization;
using Keepverse.World;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>Greedy battles on the real content. KEEPVERSE_BATTLES sets how many each cell plays and KEEPVERSE_SEED which.
/// From 150 on, every level and the heroes of one attribute play too; fewer leave room for the noise of a small sample.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class BalanceTests
{
    readonly ITestOutputHelper _out;
    public BalanceTests(ITestOutputHelper output) => _out = output;

    static readonly string[] Presets = { "Ram", "Kiln", "Captain" };
    static readonly string[] Singles = { "Might", "Finesse", "Wits", "Vigour", "Command" };

    /// <param name="Left">Percent of the hero's health left at the end.</param>
    sealed record Result(string Path, int Level, string Offer, bool Won, int Rounds, decimal HeroShare, decimal Left, string Opening, string Captain);

    [Fact]
    public void Even_contracts_are_mostly_won_and_bold_ones_are_a_gamble_at_every_level()
    {
        var (battles, first) = (Setting("KEEPVERSE_BATTLES", 20), Setting("KEEPVERSE_SEED", 1));
        var full = battles >= 150;
        var levels = full ? Enumerable.Range(1, 10).ToArray() : new[] { 3, 5, 7, 10 };
        var cells = (from path in Presets from level in levels from offer in new[] { "Even", "Bold" } select (path, level, offer))
            .Concat(from path in Singles from level in full ? new[] { 5, 10 } : Array.Empty<int>() from offer in new[] { "Even", "Bold" } select (path, level, offer)).ToArray();
        var results = new ConcurrentBag<Result>();
        Parallel.ForEach(from cell in cells from seed in Enumerable.Range(first, battles) select (cell, seed), x =>
            results.Add(Play(GrownHero.Of(x.cell.path, x.cell.level), x.cell.offer, (ulong)x.seed * 7919)));

        var misses = new List<string>();
        decimal Won(IReadOnlyCollection<Result> r) => Math.Round(100m * r.Count(x => x.Won) / r.Count);
        foreach (var cell in cells)
        {
            var all = results.Where(r => (r.Path, r.Level, r.Offer) == cell).ToArray();
            _out.WriteLine(FormattableString.Invariant($"{cell.path,-8} L{cell.level,-2} {cell.offer} {Won(all),4:0}%  {all.Average(r => r.Rounds):0.0} rounds  hero {100 * all.Average(r => r.HeroShare):0}%  left {Left(all),3:0}%"));
            if (all.Average(r => r.HeroShare) < 0.2m && Presets.Contains(cell.path)) misses.Add($"{cell}: the hero does too little");
            if (full && Singles.Contains(cell.path) && cell.offer == "Even" && Won(all) < 75) misses.Add($"{cell} won {Won(all):0}%");
        }
        foreach (var offer in new[] { "Even", "Bold" })
            foreach (var level in levels)
            {
                var all = results.Where(r => r.Level == level && r.Offer == offer && Presets.Contains(r.Path)).ToArray();
                _out.WriteLine(FormattableString.Invariant($"ALL {offer} L{level,-2} {Won(all),4:0}%  left {Left(all),3:0}%"));
                var (least, most) = (level, offer) switch { ( < 3, _) => (50, 100), (_, "Even") => (85, 90), _ => (50, 65) };
                var noise = full ? 5 : 100m / (decimal)Math.Sqrt(all.Length);
                if (Won(all) < least - noise || Won(all) > most + noise) misses.Add($"{offer} at level {level} won {Won(all):0}%");
            }
        foreach (var way in results.Where(r => r.Level >= 3 && Presets.Contains(r.Path)).GroupBy(r => (r.Offer, r.Opening)).OrderBy(g => g.Key))
            _out.WriteLine(FormattableString.Invariant($"WAY {way.Key.Offer} {way.Key.Opening,-20} {Won(way.ToArray()),4:0}% of {way.Count()}, {way.Average(r => r.Rounds):0.0} rounds"));
        foreach (var led in results.Where(r => r.Level >= 3 && Presets.Contains(r.Path)).GroupBy(r => (r.Offer, r.Captain)).OrderBy(g => g.Key))
            _out.WriteLine(FormattableString.Invariant($"LED {led.Key.Offer} {led.Key.Captain,-20} {Won(led.ToArray()),4:0}% of {led.Count()}"));
        Assert.True(misses.Count == 0, string.Join("\n", misses));
    }

    static decimal Left(IEnumerable<Result> all) => all.Where(r => r.Won).Select(r => r.Left).DefaultIfEmpty(0).Average();

    static int Setting(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : otherwise;

    static Result Play(GrownHero hero, string offer, ulong seed)
    {
        var run = hero.Run(seed);
        var contract = run.Offers.Single(o => o.Kind == offer);
        var start = Battle.Start(Pack.Rules, run.Meet(Pack.Rules, contract.Fight));
        var (state, mine, all) = (start.State, 0m, 0m);
        while (state.Outcome == Outcome.None)
        {
            var step = Battle.Apply(state, Greedy.Choose(state));
            foreach (var e in step.Events)
            {
                var (amount, own) = e switch
                {
                    Hit h when Foe(h.Actor) => (h.Amount, h.By != "troops" || h.Source is "skill.rally" or "node.one-will"),
                    Impact i when Foe(i.Actor) => (i.Amount, true),
                    Tick t when Foe(t.Actor) => (t.Amount, true),
                    _ => (0, false),
                };
                all += amount;
                if (own) mine += amount;
            }
            state = step.State;
        }
        return new(hero.Name, hero.Level, offer, state.Outcome == Outcome.Won, state.Round, all == 0 ? 1 : mine / all, 100m * state.Fighters[0].Hp / state.Fighters[0].MaxHp, contract.Fight.Opening, contract.Fight.Captain?.Species ?? "nobody");
    }

    static bool Foe(string actor) => actor.StartsWith("foe", StringComparison.Ordinal);

    [Fact]
    public void A_fight_with_wild_creatures_pays_about_what_a_contract_pays_and_never_takes()
    {
        var land = WorldContent.Load(Path.Combine(Path.GetDirectoryName(Pack.Folder)!, "world"));
        var (game, herds) = (new Game(Pack.Content, () => 1, LandPart.With(land)), new Herds(Pack.Rules, land));
        foreach (var (path, level) in new[] { ("Kiln", 1), ("Captain", 3), ("Ram", 6), ("Kiln", 9) })
            foreach (var (strength, n) in Pack.Content.Tuning.Offers.Select((o, i) => (o.Id, i)))
            {
                var run = game.Send(GrownHero.Of(path, level).Run(977), "land.enter", default).Run!;
                var door = new Door(land, run.Kept.Of<LandPart.Kept>("map")!.World);
                var what = Pack.Content.Species.All.Where(s => s.Wild is not null).ElementAt(n).Id;
                var grid = door.World.Page.Grid;
                var at = Enumerable.Range(0, 6).Select(d => grid.Neighbour(door.World.Find("legion-1")!.At, d)).First(h => h >= 0 && Land.GroundAt(land, door.World, h).Cost is not null);
                door.Through(Hand.Sim, "test", new World.Change.Put(new Piece("wild-99", Kinds.Wild, what, at, herds.Census(what, strength, level, new RandomStream(5)))));
                door.See(Sight.Of(land, door.World));
                var before = run.Hero.Xp;
                run = game.Send(run with { Kept = run.Kept.With("map", new LandPart.Kept(door.World)) }, "land.meet", JsonSerializer.SerializeToElement(new { whom = "wild-99" })).Run!;
                while (run.Live!.Outcome == Outcome.None) run = new Run(Pack.Rules).Act(run, Greedy.Choose(run.Live)).Run;
                run = game.Send(run, "battle.leave", default).Run!;
                var contract = Pack.Content.Tuning.Contract is var t ? t.Xp + t.XpPerLevel * level : 0;
                Assert.InRange(run.Hero.Xp - before, 1, contract * 3);
            }
    }
}
