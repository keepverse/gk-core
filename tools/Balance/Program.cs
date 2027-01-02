using System.Globalization;
using Keepverse.Balance;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
string Setting(string name, string otherwise) => Array.IndexOf(args, "--" + name) is >= 0 and var i && i + 1 < args.Length ? args[i + 1] : otherwise;

var pack = Setting("pack", "../gk-data/packs/fantasy/data/rpg");
var cores = int.Parse(Setting("cores", Math.Max(1, Environment.ProcessorCount / 2).ToString()));
var seconds = double.Parse(Setting("seconds", "50"));
var arena = new Arena(pack);

switch (args.FirstOrDefault())
{
    case "survey":
        var survey = new Survey(arena, pack, Setting("store", Path.Combine(Path.GetTempPath(), "keepverse-balance")));
        if (seconds > 0) survey.Play(TimeSpan.FromSeconds(seconds), cores);
        if (survey.Count < 200) { Console.WriteLine($"{survey.Count} fights so far: too few to say anything. Give it --seconds 50."); return 1; }
        string Line(Survey.Worth w) => $"  {w.Id,-28} {100 * w.Value,5:+0;-0;0}%   {100 * w.Low,5:+0;-0;0} .. {100 * w.High,4:+0;-0;0}   in {w.Seen}{(w.Low > 0.10 ? "   STRONG" : w.High < -0.10 ? "   WEAK" : "")}";
        Console.WriteLine($"{survey.Count} fights so far. Won by enemy strength: {string.Join("  ", survey.Ladder().Select(l => $"{l.Strength:0.00}: {100 * l.Won:0}%"))}");
        foreach (var kind in survey.Read().GroupBy(w => w.Kind))
        {
            Console.WriteLine($"\n{kind.Key}");
            foreach (var w in kind) Console.WriteLine(Line(w));
        }
        Console.WriteLine("\nmeta: where the points go");
        foreach (var w in survey.Meta()) Console.WriteLine(Line(w));
        return 0;
    case "income":
        var pay = new Income(arena).Play(TimeSpan.FromSeconds(seconds), cores, new[] { 1, 3, 5, 7, 9 });
        Console.WriteLine($"{pay.Sum(p => p.Wins)} won contracts. What one pays, by level:\n{"",-28}{string.Concat(pay.Select(p => $"{"L" + p.Level,9}"))}");
        foreach (var what in pay.SelectMany(p => p.Gained).Where(g => g.Value != 0).Select(g => g.Key).Distinct().Order(StringComparer.Ordinal))
            Console.WriteLine($"  {what,-26}{string.Concat(pay.Select(p => $"{p.Gained.GetValueOrDefault(what),9:0.##}"))}");
        Console.WriteLine($"\nWon contracts it takes to be offered one:");
        foreach (var what in pay.SelectMany(p => p.Shown.Keys).Distinct().Order(StringComparer.Ordinal))
            Console.WriteLine($"  {what,-26}{string.Concat(pay.Select(p => p.Shown.GetValueOrDefault(what) is > 0 and var often ? $"{1 / often,9:0.#}" : $"{"never",9}"))}");
        return 0;
    case "fingerprint":
        foreach (var line in Fingerprint.Of(arena.Rules(), int.Parse(Setting("fights", "150")), cores)) Console.WriteLine(line);
        return 0;
    case "campaign":
        var turns = new Campaign(arena).Play(int.Parse(Setting("games", "8")), int.Parse(Setting("fights", "50")), Setting("offer", "Even"), args.Contains("--auto"), cores, args.Contains("--alone"));
        Console.WriteLine($"{"fights",-8}{"won",5}{"took it",9}{"level",7}{"bodies",8}{"people",8}{"stars",7}{"down",6}{"dead",6}{"by people",11}{"souls held",12}{"gained",8}  spent on");
        foreach (var g in turns.GroupBy(t => (t.Fight - 1) / 5).OrderBy(g => g.Key))
            Console.WriteLine($"{$"{g.Key * 5 + 1}-{g.Key * 5 + 5}",-8}{100.0 * g.Count(t => t.Won) / g.Count(),4:0}%{100.0 * g.Count(t => t.Kind == Setting("offer", "Even")) / g.Count(),8:0}%{g.Average(t => t.Level),7:0.0}{g.Average(t => t.Bodies),8:0}{g.Average(t => t.People),8:0.0}{g.Average(t => t.Stars),7:0.0}{g.Average(t => t.Down),6:0.0}{g.Average(t => t.Dead),6:0.0}"
                + $"{100.0 * g.Sum(t => t.ByPeople) / Math.Max(1, g.Sum(t => t.Felled)),10:0}%{g.Average(t => t.Souls),12:0}{g.Average(t => t.Gained),8:0}  {string.Join(", ", g.SelectMany(t => t.Spent).GroupBy(x => x.Key).OrderByDescending(x => x.Sum(y => y.Value)).Select(x => $"{x.Key} {x.Sum(y => y.Value) / g.Count()}"))}");
        return 0;
    default:
        Console.WriteLine("""
            balance fingerprint [--fights 150]
              One line for each of so many fights with a hash of everything that happened in it. Before and after a change of the rules that
              is meant to change nothing, the lines are the same.
            balance survey [--seconds 50] [--cores N] [--pack FOLDER]
              What every record of a pack is worth, in percent of enemy strength, against what would be chosen instead: +9% lets a
              hero beat enemies nine percent stronger. Then the same for each way of spending points. Fights are kept for the same
              pack and rules, so a second run adds to the first; --seconds 0 only reads. The two numbers after each worth are as
              low and as high as it may really be; STRONG and WEAK are said only when even that leaves no doubt of ten percent.
            balance income [--seconds 50]
              What a won contract pays at each level, and how many it takes to be offered each item: what things are worth, in fights.
              The player is a simple one: it sees the next step, not the plan behind a build.
            balance campaign [--games 8] [--fights 50] [--offer Even] [--auto] [--alone]
              Whole games by a player who calls, musters, tends, fuses and fits out (--auto: and lets everybody fight by themselves; --alone: one hero whom nobody ever follows): whether souls
              pile up or run out over the fights, what they go to, and how much of the felling people with a name do.
            """);
        return 1;
}
