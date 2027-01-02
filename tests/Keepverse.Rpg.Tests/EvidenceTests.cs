using System.Globalization;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>Printed proof for people: run with the console logger at detailed verbosity and read. KEEPVERSE_SEED picks
/// another contract.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class EvidenceTests
{
    readonly ITestOutputHelper _out;
    public EvidenceTests(ITestOutputHelper output) => _out = output;

    static readonly ulong Seed = ulong.TryParse(Environment.GetEnvironmentVariable("KEEPVERSE_SEED"), NumberStyles.None, CultureInfo.InvariantCulture, out var s) ? s : 7;

    [Fact]
    public void Two_opposed_builds_meet_the_same_contract()
    {
        var offer = GrownHero.Of("Ram", 6).Run(Seed).Offers.Single(o => o.Kind == "Even");
        _out.WriteLine($"Seed {Seed}: \"{offer.Fight.Title}\", contract {offer.Fight.Level}, {string.Join(", ", offer.Fight.Foes.Select(f => $"{f.Bodies} {f.Title ?? Pack.Content.NameOf(f.Species)}{(f.Elite ? $" (elite {Pack.Content.NameOf(f.Species)})" : "")}"))}"
            + $"; opening: {Pack.Content.NameOf(offer.Fight.Opening)}; twists: {string.Join(", ", offer.Fight.Twists.Select(Pack.Content.NameOf).DefaultIfEmpty("none"))}; ground: {string.Join(", ", offer.Fight.Ground.Select(g => Pack.Content.NameOf(g.Ground)).Distinct())}");
        var used = new[] { "Ram", "Kiln" }.Select(path => Tell(GrownHero.Of(path, 6), offer)).ToArray();
        Assert.NotEqual(used[0], used[1]);
    }

    /// <summary>Plays the contract and prints it. Gives back which skills the hero used how often.</summary>
    string Tell(GrownHero hero, Offer offer)
    {
        var build = hero.Run(Seed).HeroBuild(Pack.Rules);
        _out.WriteLine("");
        _out.WriteLine($"=== {hero.Name}: {Pack.Content.NameOf(hero.Species)}, {string.Join(" ", hero.Scores.Select(s => $"{s.Key} {s.Value}"))}; {string.Join(", ", hero.Gear.Select(g => string.Join(" ", g.Affixes.Append(g.Base).Select(Pack.Content.NameOf))))}; {string.Join(", ", build.Nodes.Select(Pack.Content.NameOf))}");
        var step = Battle.Start(Pack.Rules, hero.Run(Seed).Meet(Pack.Rules, offer.Fight));
        var diary = new Diary(step.State);
        diary.Read(step);
        var used = new SortedDictionary<string, int>(StringComparer.Ordinal);
        while (step.State.Outcome == Outcome.None)
        {
            var command = Greedy.Choose(step.State);
            if (command.Do == "skill" && step.State.Current!.Id == 0) used[command.Skill!] = used.GetValueOrDefault(command.Skill!) + 1;
            diary.Read(step = Battle.Apply(step.State, command));
        }
        foreach (var line in diary.Lines()) _out.WriteLine(line);
        var skills = string.Join(", ", used.OrderByDescending(u => u.Value).Select(u => $"{Pack.Content.NameOf(u.Key)} x{u.Value}"));
        _out.WriteLine($"Result: {step.State.Outcome} in round {step.State.Round}; {string.Join(", ", step.State.Living.Select(f => $"{f.Name} {f.Hp}/{f.MaxHp}"))}. The hero used {skills}.");
        return skills;
    }

    [Fact]
    public void One_item_and_one_node_change_the_sheet_and_the_hit_by_the_same_number()
    {
        var plain = GrownHero.Of("Vigor", 5) with { Nodes = Array.Empty<string>(), Gear = new[] { Pack.Item("base.hook-axe", 5), Pack.Item("base.coat", 5) } };
        var item = plain with { Gear = new[] { Pack.Item("base.hook-axe", 5, "affix.keen"), Pack.Item("base.coat", 5) } };
        var node = plain with { Nodes = new[] { "node.bone-to-blade" } };
        _out.WriteLine("Strike of a level 5 hero of Vigour on one Bowman of contract 5, less what its armour stops.");
        _out.WriteLine($"{"",-34}{"sheet before",13}{"sheet after",13}{"hit before",13}{"hit after",13}  match");
        foreach (var (name, after) in new[] { ("item: Keen on the Hook-axe", item), ("node: Bone to Blade", node) })
        {
            var (a, b, c, d) = (Sheet(plain), Sheet(after), Hit(plain), Hit(after));
            _out.WriteLine(FormattableString.Invariant($"{name,-34}{a,13:0.00}{b,13:0.00}{c,13}{d,13}  {(Through(a) == c && Through(b) == d ? "yes" : "NO")}"));
            Assert.Equal((Through(a), Through(b)), (c, d));
            Assert.True(d > c);
        }
        _out.WriteLine("The hit is the sheet's number, rounded half up once.");
    }

    static Build Bowman => Build.Stack(Pack.Content, "species.bowman", 5, 1, Side.Enemy);
    static int Through(decimal harm) => Rounding.HalfUp(harm - Pack.Rules.Stats(Bowman).Armour);

    static Build Of(GrownHero h) => h.Run(1).HeroBuild(Pack.Rules);

    static decimal Sheet(GrownHero h) => new Sheet(Pack.Rules, Of(h), h.Run(1).March(Pack.Rules, new[] { Of(h) })[0]).ValueOf("hero/skill.strike/damage")!.Value;

    static int Hit(GrownHero h)
    {
        var hero = Of(h);
        // The Bowman is quicker, so he stands cornered: two stones, and the hero in the only way out.
        var stones = new Dictionary<Hex, string> { [new(4, -1)] = "ground.stone", [new(3, 1)] = "ground.stone" };
        var setup = new BattleSetup(4, new Placed[] { new("hero", hero, new(3, 0)) },
            new Placed[] { new("foe-1", Bowman, new(4, 0)) }, stones, Array.Empty<string>(), Array.Empty<Arrival>());
        return Battle.Apply(Battle.Start(Pack.Rules, setup).State, BattleCommand.Use("skill.strike", new(4, 0))).Events.OfType<Hit>().First().Amount;
    }

    /// <summary>Turns events into one line for each actor's turn.</summary>
    sealed class Diary
    {
        readonly Dictionary<string, string> _names;
        readonly List<string> _lines = new();
        string _acting = "";
        int _shared;

        public Diary(BattleState s) => _names = s.Fighters.ToDictionary(f => f.Name, f => $"{f.Build.Name}", StringComparer.Ordinal);

        public IEnumerable<string> Lines()
        {
            Close();
            return _lines.Where(l => !l.EndsWith(": ", StringComparison.Ordinal));
        }

        string Name(string id) => _names.GetValueOrDefault(id, id);
        static string Word(string id) => Pack.Content.NameOf(id);

        public void Read(BattleStep step)
        {
            foreach (var f in step.State.Fighters) _names.TryAdd(f.Name, f.Build.Name);
            foreach (var e in step.Events)
                switch (e)
                {
                    case RoundStart r: Close(); _lines.Add($"Round {r.Round}"); break;
                    case Turn t: Close(); _acting = t.Actor; _lines.Add($"  {Name(t.Actor)}: "); break;
                    case Arrived a: Add($"{Name(a.Actor)} arrive at {a.At}"); break;
                    case Moved m: Add($"{(m.How == "pushed" ? Name(m.Actor) + " pushed" : m.How)} to {m.Path[^1]}"); break;
                    case Acted a: Add(Word(a.Skill)); break;
                    case Hit { By: null } h: _shared += h.Amount; break;
                    case Hit h: Add($"{(h.By == _acting ? "" : Name(h.By!) + " ")}hits {Name(h.Actor)} for {h.Amount}{(h.Boosts.Count > 0 ? $" ({string.Join(", ", h.Boosts.Select(Word))})" : "")}"); break;
                    case Impact i: Add($"Impact on {Name(i.Actor)} for {i.Amount}"); break;
                    case Tick t: Add($"{Word(t.Status)} takes {t.Amount} from {Name(t.Actor)}"); break;
                    case Healed h: Add($"{Name(h.Actor)} healed {h.Amount}"); break;
                    case Triggered t: Add($"[{t.Name}]"); break;
                    case ActorFell a: Add($"{Name(a.Actor)} FALL"); break;
                }
        }

        /// <summary>Damage that went to friends instead is one sum, or it drowns the rest.</summary>
        void Close()
        {
            if (_shared > 0) Add($"its friends take {_shared} for it");
            _shared = 0;
        }

        void Add(string what) => _lines[^1] += (_lines[^1].EndsWith(": ", StringComparison.Ordinal) || _lines[^1].StartsWith("Round", StringComparison.Ordinal) ? "" : "; ") + what;
    }
}
