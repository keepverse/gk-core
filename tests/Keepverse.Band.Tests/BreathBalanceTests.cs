using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json.Nodes;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Band.Tests;

/// <summary>What stamina does in a fight, on the real content. Nothing here passes or fails by taste: it says what was counted.
/// KEEPVERSE_BATTLES sets how many fights each cell has and KEEPVERSE_SEED which.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class BreathBalanceTests
{
    readonly ITestOutputHelper _out;
    public BreathBalanceTests(ITestOutputHelper output) => _out = output;

    static readonly string[] Presets = { "Ram", "Kiln", "Captain" };
    static readonly int[] Levels358 = { 3, 5, 8 };
    static int Setting(string name, int otherwise) => int.TryParse(Environment.GetEnvironmentVariable(name), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : otherwise;
    static int Fights(int otherwise) => Setting("KEEPVERSE_BATTLES", otherwise);
    static int First => Setting("KEEPVERSE_SEED", 1);
    void Say(FormattableString line) => _out.WriteLine(FormattableString.Invariant(line));
    static void Each<T>(IEnumerable<T> all, Action<T> play) => Parallel.ForEach(all, new ParallelOptions { MaxDegreeOfParallelism = 4 }, play);

    /// <summary>The minds of the game, and the player of the balance tool. KEEPVERSE_PLAYER picks one of them.</summary>
    static readonly (string Name, Func<BattleState, BattleCommand> Play)[] Players = new (string Name, Func<BattleState, BattleCommand> Play)[] { ("mind", _ => BattleCommand.Auto), ("greedy", s => Greedy.Choose(s)) }
        .Where(p => Environment.GetEnvironmentVariable("KEEPVERSE_PLAYER") is not { Length: > 0 } only || p.Name == only).ToArray();

    /// <summary>What one fight was.</summary>
    /// <param name="Turns">Of everybody, on both sides.</param>
    /// <param name="Short">Turns of somebody who could not pay for a Strike as it began.</param>
    /// <param name="Rests">Turns spent on the skill that gives stamina back.</param>
    /// <param name="Tired">Turns of somebody with less than half of their stamina.</param>
    /// <param name="Clock">The last round ended it.</param>
    sealed record Tally(bool Won, int Rounds, int Turns, int Short, int Rests, int Tired, bool Clock);

    static Tally Play(RpgRules rules, BattleSetup setup, Func<BattleState, BattleCommand> player)
    {
        var start = Battle.Start(rules, setup);
        var (state, turns, shorts, rests, tired, clock) = (start.State, 0, 0, 0, 0, false);
        var stamina = new Dictionary<string, (int Left, int Most)>();
        void Read(IEnumerable<BattleEvent> events, BattleState now)
        {
            foreach (var e in events)
                switch (e)
                {
                    case PoolChanged p when p.Pool == "stamina": stamina[p.Actor] = (p.Left, p.Most); break;
                    case Turn t:
                        var f = now.Fighters.First(f => f.Name == t.Actor);
                        var (left, most) = stamina.TryGetValue(t.Actor, out var s) ? s : f.Fills.By["stamina"] is var full ? (full.Most, full.Most) : default;
                        turns++;
                        if (left * 2 < most) tired++;
                        if (f.Stats.Strike is { } id && f.Stats.Ability(id).Costs.Any(c => c.Pool.Id == "stamina" && c.Amount > left)) shorts++;
                        break;
                    case Acted a when a.Skill == "skill.catch-breath": rests++; break;
                    case Ended x when x.Source == "rounds": clock = true; break;
                }
        }
        Read(start.Events, state);
        while (state.Outcome == Outcome.None)
        {
            var step = Battle.Apply(state, player(state));
            Assert.Null(step.Refusal);
            state = step.State;
            Read(step.Events, state);
        }
        return new(state.Outcome == Outcome.Won, state.Round, turns, shorts, rests, tired, clock);
    }

    void Tell(string what, IReadOnlyCollection<Tally> all)
    {
        var turns = (decimal)Math.Max(1, all.Sum(t => t.Turns));
        Say($"{what,-34} won {100m * all.Count(t => t.Won) / all.Count,5:0.0}% of {all.Count}, {all.Average(t => t.Rounds):0.0} rounds, {all.Max(t => t.Rounds)} at most, ended by the last round {100m * all.Count(t => t.Clock) / all.Count:0.0}%; of turns: resting {100 * all.Sum(t => t.Rests) / turns:0.0}%, cannot pay a Strike {100 * all.Sum(t => t.Short) / turns:0.0}%, below half {100 * all.Sum(t => t.Tired) / turns:0.0}%");
    }

    static BattleSetup Setup(RpgRules rules, RunState run, string offer) => run.Meet(rules, run.Offers.Single(o => o.Kind == offer).Fight);

    static IEnumerable<(string Path, int At, int Seed)> Heroes(int fights) => from seed in Enumerable.Range(First, fights) from path in Presets from at in Levels358 select (path, at, seed);

    [Fact]
    public void Contracts_of_each_kind()
    {
        foreach (var (name, player) in Players)
            foreach (var offer in new[] { "Safe", "Even", "Bold" })
            {
                var all = new ConcurrentBag<Tally>();
                Each(Heroes(Fights(12)), x => all.Add(Play(Pack.Rules, Setup(Pack.Rules, GrownHero.Of(x.Path, x.At).Run((ulong)x.Seed * 7919), offer), player)));
                Tell($"{name}, {offer}", all);
            }
    }

    /// <summary>The same Even fights under each level of burden.</summary>
    [Fact]
    public void Under_packs()
    {
        foreach (var (name, player) in Players)
            foreach (var level in Pack.Band.Tuning.Levels.All)
            {
                var all = new ConcurrentBag<Tally>();
                Each(from x in Heroes(Fights(6)) from each in new[] { 0, 4 } select (x.Path, x.At, x.Seed, each), x =>
                {
                    var own = CarryBalanceTests.Warband(x.Path, x.At, x.Seed, x.each);
                    own = (BandState.New with { Backs = own.Stacks.Select(s => s.Id).Append(RunState.HeroId).ToDictionary(id => id, _ => new Burden(level.Id, 0, Packs.Empty)) }).In(own);
                    all.Add(Play(Pack.Rules, Setup(Pack.Rules, own, "Even"), player));
                });
                Tell($"{name}, {level.Name}", all);
            }
    }

    /// <summary>A hero whose board was written for them alone: nobody marches along from the start.</summary>
    [Fact]
    public void Alone_on_safe()
    {
        foreach (var (name, player) in Players)
            foreach (var at in Levels358)
            {
                var all = new ConcurrentBag<Tally>();
                Each(from seed in Enumerable.Range(First, Fights(8)) from path in Presets select (path, seed), x =>
                {
                    var hero = GrownHero.Of(x.path, at);
                    var run = hero.Run((ulong)x.seed * 7919);
                    run = new Run(Pack.Rules).TakeDrop(run with { Stacks = Array.Empty<Stack>(), Spoils = new Spoils(new[] { hero.Gear[0] with { Id = "spare" } }) }, "spare").Run;
                    all.Add(Play(Pack.Rules, Setup(Pack.Rules, run, "Safe"), player));
                });
                Tell($"{name}, alone, level {at}", all);
            }
    }

    /// <summary>Four new heroes who send their stack home once the first board is written, and take six Safe contracts each. So the first fight
    /// of each is still written for both, and the other five for the hero alone.</summary>
    [Fact]
    public void Lone_heroes_from_the_beginning()
    {
        foreach (var (name, player) in Players)
        {
            var all = new ConcurrentBag<(int Nth, bool Won)>();
            Each(Enumerable.Range(First, 4), tale =>
            {
                var (legion, band) = (new Legion.LegionPart(), new BandPart());
                var game = new Game(RpgContent.Load(Pack.Folder, legion, band), () => 1, t => new Legion.LegionGamePart(legion, t), t => new BandGamePart(band, t));
                var run = new RunState();
                bool Do(string command, object give)
                {
                    var reply = game.Send(run, command, System.Text.Json.JsonSerializer.SerializeToElement(give, Game.Json));
                    if (reply.Refusal is null) run = reply.Run!;
                    return reply.Refusal is null;
                }
                var preset = game.Rules.Content.Presets.All[(tale - 1) % game.Rules.Content.Presets.All.Count];
                run = new Run(game.Rules).Create((ulong)tale * 7919, preset.Name, preset.Species, preset.Weapon, preset.Stack, preset.Scores).Run;
                if (run.Spoils is { } first) Do("drop.take", new { item = first.Items[0].Id });
                run = run with { Stacks = Array.Empty<Stack>() };
                for (var n = 0; n < 6 && run.Over is null; n++)
                {
                    Assert.True(Do("contract.take", new { contract = (run.Offers.FirstOrDefault(o => o.Kind == "Safe") ?? run.Offers[0]).Id }));
                    while (run.Live!.Outcome == Outcome.None) run = new Run(game.Rules).Act(run, player(run.Live)).Run;
                    all.Add((n, run.Live.Outcome == Outcome.Won));
                    Assert.True(Do("battle.leave", new { }));
                    if (run.Spoils is { } s) Do("drop.take", new { item = s.Items.OrderByDescending(i => i.Rarity).First().Id });
                    Do("attribute.spend", new { way = "kind" });
                    Do("camp.rest", new { });
                }
            });
            Say($"{name}, lone heroes: won {all.Count(x => x.Won)} of {all.Count}; without each hero's first fight {all.Count(x => x.Won && x.Nth > 0)} of {all.Count(x => x.Nth > 0)}");
        }
    }

    const string Breath = "skill.catch-breath";

    /// <summary>One fight with the minds on both sides, and what each order was.</summary>
    /// <param name="Rests">The orders in which one of the warband got its breath back.</param>
    /// <param name="Loss">Percent of the warband's health gone at the end.</param>
    sealed record Played(bool Won, int Rounds, decimal Loss, IReadOnlyList<int> Rests, IReadOnlyList<string> Story);

    /// <summary>Takes the knowledge of resting from one of the warband, or gives it back. It is a mind of before: it neither does it nor counts
    /// on doing it later.</summary>
    static void Knows(Fighter f, bool resting) => typeof(Fighter).GetProperty(nameof(Fighter.Cooldowns))!.SetValue(f,
        f.Cooldowns.Where(c => c.Skill != Breath).Concat(resting ? Array.Empty<Cooldown>() : new[] { new Cooldown(Breath, int.MaxValue / 2, 0) }).ToArray());

    /// <param name="without">Whether the order of this number is given by somebody who does not know of resting.</param>
    static Played Fought(BattleSetup setup, Func<int, bool> without, bool tell = false)
    {
        var start = Battle.Start(Pack.Rules, setup);
        var (state, rests, story, order) = (start.State, new List<int>(), new List<string>(), 0);
        var ours = state.Fighters.Where(f => f.Side == Side.Warband).Select(f => f.Name).ToHashSet();
        var stamina = state.Fighters.ToDictionary(f => f.Name, f => f.Fills.By["stamina"].Left);
        string Of(string? id) => id is null ? "" : state.Fighters.FirstOrDefault(f => f.Name == id) is { } f ? $"{(ours.Contains(id) ? "" : "foe ")}{f.Build.Name}" : id;
        var line = "";
        void Read(IEnumerable<BattleEvent> events)
        {
            if (!tell) return;
            foreach (var e in events)
                switch (e)
                {
                    case RoundStart r: Flush(); story.Add($"  round {r.Round}"); break;
                    case Moved m when line.Length > 0 && m.How != "pushed": line += $" {Of(m.Actor)} {m.How}s {m.Path.Count};"; break;
                    case RoundEnd: Flush(); break;
                    case Turn t: Flush(); line = $"    {Of(t.Actor)} ({stamina.GetValueOrDefault(t.Actor)} stamina):"; break;
                    case Acted a: line += $" {Pack.Content.Skills[a.Skill].Name}{(a.Target is { } on && on != a.Actor ? " at " + Of(on) : "")};"; break;
                    case Hit h when h.By is not null && h.Amount > 0: line += $" {Of(h.Actor)} -{h.Amount} (has {h.Hp});"; break;
                    case PoolChanged p when p.Pool == "stamina": stamina[p.Actor] = p.Left; break;
                    case BodyFell d: line += $" {Of(d.Actor)}: {d.Bodies} bodies left;"; break;
                    case ActorFell d: line += $" {Of(d.Actor)} FALLS;"; break;
                }
        }
        void Flush() { if (line.Length > 0 && !line.EndsWith(':')) story.Add(line); line = ""; }
        Read(start.Events);
        while (state.Outcome == Outcome.None)
        {
            var actor = state.Current!;
            var name = actor.Name;
            foreach (var f in state.Fighters.Where(f => f.Side == Side.Warband)) Knows(f, true);
            if (without(order)) Knows(actor, false);
            var step = Battle.Apply(state, BattleCommand.Auto);
            state = step.State;
            if (step.Events.Any(e => e is Acted { Skill: Breath } a && a.Actor == name)) rests.Add(order);
            Read(step.Events);
            order++;
        }
        Flush();
        var mine = state.Fighters.Where(f => f.Side == Side.Warband).ToArray();
        story.Add($"  {(state.Outcome == Outcome.Won ? "won" : "lost")} in round {state.Round}; left: {string.Join(", ", mine.Select(f => $"{f.Build.Name} {Math.Max(0, f.Hp)}/{f.MaxHp}"))}");
        return new(state.Outcome == Outcome.Won, state.Round, 100m * mine.Sum(f => f.MaxHp - Math.Max(0, f.Hp)) / mine.Sum(f => f.MaxHp), rests, story);
    }

    /// <summary>The band as it comes after a day's march with no night between.</summary>
    /// <param name="heavy">Under a heavy pack, as far as the march goes: it takes more, and the fight finds them without it.</param>
    static BattleSetup Marched(BattleSetup setup, bool heavy)
    {
        var state = Battle.Start(Pack.Rules, setup).State;
        return setup with { Warband = setup.Warband.Select(p =>
        {
            var f = state.Fighters.First(f => f.Name == p.Name);
            var fills = new Fills(f.Fills.By.ToDictionary(x => x.Key, x => x.Key == "stamina" ? x.Value with { Left = Math.Max(0, x.Value.Most - (int)(f.Stats.Share("tires") * (heavy ? 1.8m : 1))) } : x.Value));
            return p with { Build = p.Build with { Known = p.Build.Known.With(PoolPart.Name, fills) } };
        }).ToArray() };
    }

    /// <summary>The goal's fifth proof. Over many contracts: how often resting by the rule turns a loss into a win and the other way round,
    /// against the same minds that never heard of it. Then one fight in which a single order makes the difference, told round by round.</summary>
    [Fact]
    public void Resting_at_the_right_moment_wins()
    {
        var all = new ConcurrentBag<(string How, string Where, BattleSetup Setup, Played With, Played Never, Played? ButOne)>();
        var comes = new[] { "fresh", "after a day's march", "after a march under heavy packs" };
        Each(from x in Heroes(Fights(6)) from offer in new[] { "Even", "Bold" } from marched in new[] { 0, 1, 2 }.Where(m => m == Setting("KEEPVERSE_COMES", m)) select (x.Path, x.At, x.Seed, offer, marched), x =>
        {
            var setup = Setup(Pack.Rules, GrownHero.Of(x.Path, x.At).Run((ulong)x.Seed * 7919), x.offer);
            if (x.marched > 0) setup = Marched(setup, x.marched > 1);
            var with = Fought(setup, _ => false);
            var butOne = with.Rests.Count == 0 ? null : Fought(setup, n => n == with.Rests[0]);
            all.Add((comes[x.marched], $"{x.Path} level {x.At}, {x.offer}, seed {x.Seed}", setup, with, Fought(setup, _ => true), butOne));
        });
        foreach (var how in all.GroupBy(a => a.How).OrderBy(g => Array.IndexOf(comes, g.Key)))
        {
            var (n, rested) = (how.Count(), how.Where(a => a.With.Rests.Count > 0).ToArray());
            Say($"{how.Key}: {n} fights, somebody of the warband rested in {rested.Length}. Against never resting: won {how.Count(a => a.With.Won)} to {how.Count(a => a.Never.Won)}; a loss turned into a win {how.Count(a => a.With.Won && !a.Never.Won)}, a win into a loss {how.Count(a => !a.With.Won && a.Never.Won)}; health lost {how.Average(a => a.With.Loss):0.0}% to {how.Average(a => a.Never.Loss):0.0}%");
            Say($"    only the first rest left out: a loss turned into a win {rested.Count(a => a.With.Won && !a.ButOne!.Won)}, a win into a loss {rested.Count(a => !a.With.Won && a.ButOne!.Won)}; health lost where it was won both times {rested.Where(a => a.With.Won && a.ButOne!.Won).Select(a => a.With.Loss).DefaultIfEmpty(0).Average():0.0}% to {rested.Where(a => a.With.Won && a.ButOne!.Won).Select(a => a.ButOne!.Loss).DefaultIfEmpty(0).Average():0.0}%");
        }
        if (!all.Any(a => a.ButOne is not null)) return;
        var (_, where, best, first, _, _) = all.Where(a => a.ButOne is not null).OrderByDescending(a => (a.With.Won && !a.ButOne!.Won ? 1000 : 0) + (a.ButOne!.Loss - a.With.Loss) - a.With.Rounds * 3).ThenBy(a => a.Where, StringComparer.Ordinal).First();
        Say($"The fight: {where}. Order {first.Rests[0] + 1} is the only difference.");
        foreach (var (how, without) in new (string, Func<int, bool>)[] { ("with the rest", _ => false), ("without it", n => n == first.Rests[0]) })
        {
            Say($"--- {how}");
            foreach (var line in Fought(best, without, tell: true).Story) _out.WriteLine(line);
        }
    }

    /// <summary>The same contracts with everybody far harder to fell, so that fights go on for as long as the clock lets them.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(6)]
    public void Long_fights(int times)
    {
        var files = RpgContent.Files.Append("band").ToDictionary(f => f, f => File.ReadAllText(Path.Combine(Pack.Folder, f + ".json")));
        var species = JsonNode.Parse(files["species"])!;
        foreach (var s in species.AsArray()) s!["hp"] = s["hp"]!.GetValue<int>() * times;
        files["species"] = species.ToJsonString();
        var rules = new RpgRules(RpgContent.Parse(files, new BandPart()));
        foreach (var (name, player) in Players)
        {
            var all = new ConcurrentBag<Tally>();
            Each(Heroes(Fights(8)), x => all.Add(Play(rules, Setup(rules, GrownHero.Of(x.Path, x.At).Run((ulong)x.Seed * 7919), "Even"), player)));
            Tell($"{name}, health times {times}", all);
        }
    }

    /// <summary>When a fighter who takes the dearest it can pay, every turn, goes below half: the heroes of the presets against somebody who
    /// cannot be felled and does not hit back, fresh, and after a day's march under a heavy pack.</summary>
    [Fact]
    public void Who_takes_their_best_every_turn()
    {
        var c = Pack.Content;
        foreach (var path in Presets)
            foreach (var at in Levels358)
                foreach (var (how, best) in new[] { ("only Strikes", false), ("best", true) })
                    foreach (var burden in new[] { "burden.light", "burden.heavy" })
                    {
                        var hero = GrownHero.Of(path, at).Run(7919);
                        var run = (BandState.New with { Backs = new Dictionary<string, Burden> { [RunState.HeroId] = new Burden(burden, 0, Packs.Empty) } }).In(hero);
                        var build = Setup(Pack.Rules, run, "Even").Warband[0].Build;
                        var bag = Build.Stack(c, "species.korrin", 1, 400, Side.Enemy);
                        var setup = new BattleSetup(5, new[] { new Placed("hero", build, new Hex(0, 0)) }, new[] { new Placed("foe-1", bag, new Hex(1, 0)) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>());
                        var state = Battle.Start(Pack.Rules, setup).State;
                        // A day's march takes what the pool's own rule says, more of it under a load.
                        var marched = burden == "burden.heavy";
                        var me = state.Fighters[0];
                        if (marched)
                        {
                            var left = Math.Max(0, me.Fills.By["stamina"].Most - (int)me.Stats.Share("tires"));
                            var fills = new Fills(me.Fills.By.ToDictionary(p => p.Key, p => p.Key == "stamina" ? p.Value with { Left = left } : p.Value));
                            setup = setup with { Warband = new[] { new Placed("hero", build with { Known = build.Known.With(PoolPart.Name, fills) }, new Hex(0, 0)) } };
                            state = Battle.Start(Pack.Rules, setup).State;
                        }
                        var (tired, dry) = (0, 0);
                        var start = state.Fighters[0].Fills.By["stamina"];
                        while (state.Outcome == Outcome.None && (tired == 0 || dry == 0))
                        {
                            var now = state.Fighters[0];
                            if (tired == 0 && now.Fills.By["stamina"].Left * 2 < now.Fills.By["stamina"].Most) tired = state.Round;
                            if (dry == 0 && now.Stats.Ability(now.Stats.Strike!).Costs.Any(x => x.Amount > now.Fills.By["stamina"].Left)) dry = state.Round;
                            var legal = Battle.Legal(state).Where(x => x.Do == "skill").Select(x => (Command: x, Cost: now.Stats.Ability(x.Skill!).Costs.Sum(k => k.Amount), Skill: c.Skills[x.Skill!]))
                                .Where(x => x.Cost > 0 && (best || x.Skill.Id == now.Stats.Strike) && x.Skill.Shape is not (Shape.Ground or Shape.Leap or Shape.Walk)).OrderByDescending(x => x.Cost).ToArray();
                            state = Battle.Apply(state, legal.Length > 0 ? legal[0].Command : BattleCommand.End).State;
                        }
                        Say($"{path,-8} L{at} {how,-13} {(marched ? "marched, Heavy" : "fresh, Light"),-14} {start.Left,3}/{start.Most,-3} below half in round {(tired == 0 ? "-" : tired.ToString())}, cannot pay a Strike in round {(dry == 0 ? "-" : dry.ToString())}");
                    }
    }

    /// <summary>Two alike but for where their points went: all into quickness, or all into something else.</summary>
    [Theory]
    [InlineData("might")]
    [InlineData("vigor")]
    public void Quick_against_slow(string other)
    {
        var c = Pack.Content;
        foreach (var at in Levels358)
        {
            var all = new ConcurrentBag<(bool Quick, Tally Fight)>();
            Each(from seed in Enumerable.Range(First, Fights(12)) from path in Presets from quickIsOurs in new[] { true, false } select (path, seed, quickIsOurs), x =>
            {
                var hero = GrownHero.Of(x.path, at);
                var points = c.Tuning.PointsAt(Levels.At(c, at)) - c.Tuning.CreationPoints;
                Build Made(string name, string into)
                {
                    var scores = c.Presets["preset." + x.path.ToLowerInvariant()].Scores.ToDictionary(s => s.Key, s => s.Value);
                    scores[into] += points;
                    return Build.Of(c, name, hero.Species, at, scores, Array.Empty<string>(), hero.Gear);
                }
                var (quick, slow) = (Made("Quick", "agility"), Made("Slow", other));
                var (ours, theirs) = x.quickIsOurs ? (quick, slow) : (slow, quick);
                var draw = new Random(x.seed);
                var place = new Hex(-2 - draw.Next(2), draw.Next(3));
                var setup = new BattleSetup(5, new[] { new Placed("hero", ours, place) }, new[] { new Placed("foe-1", theirs with { Side = Side.Enemy }, new Hex(-place.Q, -place.R)) },
                    new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>(), Seed: (ulong)x.seed * 7919);
                var tally = Play(Pack.Rules, setup, _ => BattleCommand.Auto);
                all.Add((tally.Won == x.quickIsOurs, tally));
            });
            var decided = all.Where(a => !a.Fight.Clock).ToArray();
            Tell($"against {other}, level {at}", all.Select(a => a.Fight).ToArray());
            Say($"    the quick one wins {100m * decided.Count(a => a.Quick) / Math.Max(1, decided.Length):0.0}% of the {decided.Length} that were decided");
        }
    }
}
