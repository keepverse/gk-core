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
    default:
        Console.WriteLine("""
            balance survey [--seconds 50] [--cores N] [--pack FOLDER]
              What every record of a pack is worth, in percent of enemy strength, against what would be chosen instead: +9% lets a
              hero beat enemies nine percent stronger. Then the same for each way of spending points. Fights are kept for the same
              pack and rules, so a second run adds to the first; --seconds 0 only reads. The two numbers after each worth are as
              low and as high as it may really be; STRONG and WEAK are said only when even that leaves no doubt of ten percent.
              The player is a simple one: it sees the next step, not the plan behind a build.
            """);
        return 1;
}
