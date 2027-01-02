using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Keepverse.Balance;

/// <summary>Many heroes at random, one fight each, and what every part of them turned out to be worth. One fight speaks of all
/// that was in it, so a whole pack is measured at once. Fights are kept, and kept apart for each pack and each build of the
/// rules: asking for more adds to what is there.</summary>
sealed class Survey
{
    sealed record Row(int Seed, int Level, Dictionary<string, double> Parts, double Strength, double Margin, bool Won);

    /// <summary>What one part is worth, as a share of enemy strength: 0.09 lets a hero beat enemies nine percent stronger than
    /// the average choice of its kind would.</summary>
    public sealed record Worth(string Id, string Kind, int Seen, double Value, double Low, double High);

    readonly Arena _arena;
    readonly string _file;
    readonly List<Row> _rows = new();

    static readonly (int From, int To) Levels = (3, 10);
    /// <summary>Strengths tried, evenly on a scale of shares: from enemies nearly anyone beats to some that few do.</summary>
    static readonly double[] Strengths = Enumerable.Range(0, 9).Select(i => Math.Round(0.35 * Math.Pow(1.6 / 0.35, i / 8.0), 3)).ToArray();

    public Survey(Arena arena, string pack, string store)
    {
        _arena = arena;
        var key = SHA256.HashData(Directory.GetFiles(pack, "*.json").Order(StringComparer.Ordinal).SelectMany(File.ReadAllBytes)
            .Concat(typeof(RpgRules).Module.ModuleVersionId.ToByteArray()).ToArray());
        _file = Path.Combine(Directory.CreateDirectory(store).FullName, $"survey-{Convert.ToHexString(key)[..12].ToLowerInvariant()}.jsonl");
        if (File.Exists(_file)) _rows.AddRange(File.ReadLines(_file).Select(l => JsonSerializer.Deserialize<Row>(l)!));
    }

    public int Count => _rows.Count;

    /// <summary>Plays on for so long.</summary>
    public void Play(TimeSpan time, int cores)
    {
        foreach (var s in Strengths) _arena.Rules(s);
        var (clock, next, done) = (Stopwatch.StartNew(), _rows.Count, new List<Row>());
        Parallel.For(0, cores, new ParallelOptions { MaxDegreeOfParallelism = cores }, _ =>
        {
            while (clock.Elapsed < time)
            {
                var seed = Interlocked.Increment(ref next);
                var dice = new Random(seed * 7919);
                var level = dice.Next(Levels.From, Levels.To + 1);
                var draft = Draft.Random(_arena.Rules(), level, dice);
                var strength = Strengths[dice.Next(Strengths.Length)];
                var fought = _arena.Play(draft, (ulong)seed * 104729, strength);
                lock (done) done.Add(new(seed, level, new(draft.Parts(_arena.Rules())), strength, fought.Margin, fought.Won));
            }
        });
        _rows.AddRange(done.OrderBy(r => r.Seed));
        File.AppendAllLines(_file, done.OrderBy(r => r.Seed).Select(r => JsonSerializer.Serialize(r)));
    }

    const string Harder = "(strength)";

    public IReadOnlyList<Worth> Read()
    {
        // What everybody has says nothing, and neither does what was hardly ever seen.
        var where = _rows.SelectMany((r, i) => r.Parts.Keys.Select(k => (k, i))).GroupBy(x => x.k, x => x.i).ToDictionary(g => g.Key, g => g.ToArray());
        var seen = where.ToDictionary(x => x.Key, x => x.Value.Length);
        // What always comes together cannot be told apart: a people and what it is born with are one thing.
        var alike = where.Where(x => !IsScore(x.Key) && x.Value.Length < _rows.Count).GroupBy(x => string.Join(',', x.Value)).ToDictionary(g => g.Select(x => x.Key).OrderBy(k => !k.StartsWith("species.", StringComparison.Ordinal)).ThenBy(k => k, StringComparer.Ordinal).First(), g => g.Count());
        var told = seen.Where(x => x.Value >= 15 && (IsScore(x.Key) || alike.ContainsKey(x.Key))).Select(x => x.Key).ToHashSet();
        var fit = new Fit(_rows.Select(r =>
        {
            var there = r.Parts.Where(p => told.Contains(p.Key)).ToDictionary(p => p.Key, p => IsScore(p.Key) ? p.Value - 1 : p.Value);
            there[$"(level {r.Level})"] = 1;
            there[Harder] = Math.Log(r.Strength);
            return ((IReadOnlyDictionary<string, double>)there, r.Margin);
        }).ToArray());
        var harder = -fit[Harder];
        double Share(double margin) => Math.Exp(margin / harder) - 1;
        // Nobody chooses a thing over nothing, but over the others of its kind: that is what it is compared with. A fabled
        // item has fewer affixes, so it is weighed against those it does without; a learned skill takes the place of none.
        var affixes = _arena.Content.Tuning.Drop.Affixes;
        (string, double)[] Others(IGrouping<string, string> kind, double times) => kind.Sum(k => (double)seen[k]) is var sum && sum > 0 ? kind.Select(k => (k, times * seen[k] / sum)).ToArray() : Array.Empty<(string, double)>();
        var kinds = told.GroupBy(KindOf).ToDictionary(g => g.Key);
        IReadOnlyList<(string Name, double Weight)> Instead(string kind) => kind == "skill" ? Array.Empty<(string, double)>()
            : kind == "unique" ? Others(kinds["affix"], affixes[Rarity.Wrought] - affixes[Rarity.Fabled]) : Others(kinds[kind], 1);
        return told.GroupBy(KindOf).SelectMany(kind =>
        {
            return kind.Select(id =>
            {
                var (value, error) = fit.Of(Instead(kind.Key).Select(x => (x.Name, -x.Weight)).Append((id, 1)).GroupBy(x => x.Item1).Select(g => (g.Key, g.Sum(x => x.Item2))).ToArray());
                return new Worth(id, kind.Key, seen[id], Share(value), Share(value - 1.96 * error), Share(value + 1.96 * error));
            });
        }).OrderBy(w => w.Kind, StringComparer.Ordinal).ThenByDescending(w => w.Value).ToArray();
    }

    /// <summary>How each way of spending points fares against the average of all: the attributes that got a third of them or
    /// more, strongest first. It comes from the fights there are.</summary>
    public IReadOnlyList<Worth> Meta()
    {
        string Way(Row r)
        {
            var spent = r.Parts.Where(p => IsScore(p.Key)).ToDictionary(p => p.Key, p => p.Value - 1);
            return string.Join(" + ", spent.Where(x => x.Value * 3 >= spent.Values.Sum()).Select(x => x.Key).OrderBy(k => k, StringComparer.Ordinal)) is { Length: > 0 } way ? way : "a little of all";
        }
        var ways = _rows.Select(Way).ToArray();
        var seen = ways.GroupBy(w => w).ToDictionary(g => g.Key, g => g.Count());
        var fit = new Fit(_rows.Select((r, i) => ((IReadOnlyDictionary<string, double>)new Dictionary<string, double> { [ways[i]] = 1, [$"(level {r.Level})"] = 1, [Harder] = Math.Log(r.Strength) }, r.Margin)).ToArray());
        double Share(double margin) => Math.Exp(margin / -fit[Harder]) - 1;
        return seen.Where(x => x.Value >= 15).Select(way =>
        {
            var (value, error) = fit.Of(seen.Select(o => (o.Key, (o.Key == way.Key ? 1 : 0) - o.Value / (double)_rows.Count)).ToArray());
            return new Worth(way.Key, "way", way.Value, Share(value), Share(value - 1.96 * error), Share(value + 1.96 * error));
        }).OrderByDescending(w => w.Value).ToArray();
    }

    /// <summary>Percent of fights won by how strong the enemy was.</summary>
    public IEnumerable<(double Strength, int Fights, double Won)> Ladder() => _rows.GroupBy(r => r.Strength).OrderBy(g => g.Key).Select(g => (g.Key, g.Count(), g.Average(r => r.Won ? 1.0 : 0)));

    bool IsScore(string id) => _arena.Content.Attributes.Has(id);

    string KindOf(string id) => IsScore(id) ? "point" : id.StartsWith("with ", StringComparison.Ordinal) ? "troops"
        : _arena.Content.Bases.Find(id) is { } b ? b.Slot.ToString().ToLowerInvariant() : id.Contains('.') ? id[..id.IndexOf('.')] : "other";
}
