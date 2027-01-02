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
        survey.Play(TimeSpan.FromSeconds(seconds), cores);
        Console.WriteLine($"{survey.Count} fights so far. Won by enemy strength: {string.Join("  ", survey.Ladder().Select(l => $"{l.Strength:0.00}: {100 * l.Won:0}%"))}");
        foreach (var kind in survey.Read().GroupBy(w => w.Kind))
        {
            Console.WriteLine($"\n{kind.Key}");
            foreach (var w in kind) Console.WriteLine($"  {w.Id,-28} {100 * w.Value,5:+0;-0;0}%   {100 * w.Low,5:+0;-0;0} .. {100 * w.High,4:+0;-0;0}   in {w.Seen}{(w.Low > 0.10 ? "   STRONG" : w.High < -0.10 ? "   WEAK" : "")}");
        }
        return 0;
    default:
        Console.WriteLine("balance survey [--seconds 50] [--cores N] [--pack FOLDER]    what every record is worth, against the others of its kind");
        return 1;
}
