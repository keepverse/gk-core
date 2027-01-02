using Keepverse.World;

namespace Keepverse.Rpg;

/// <param name="Facts">In the order they happened.</param>
/// <param name="Names">What the ids in them are called.</param>
public sealed record ChronicleView(IReadOnlyList<World.Fact> Facts, IReadOnlyDictionary<string, string> Names);

/// <summary>Writes down every fight, whoever made it.</summary>
internal sealed class ChroniclePart : IGamePart
{
    public static readonly FactKind FightKind = new("fight", new[] { "rounds", "spared", "fell", "lost", "escaped", "dodged", "walled" }, new[] { "result", "from", "title", "foe", "opening", "captain" })
    {
        Streak = "result",
        Records = new FactKind.Record[] { new("longest", "rounds", true), new("narrowest", "spared", false, When: "won"), new("largest", "fell", true, When: "won") },
    };

    /// <summary>The camp came to a place by a road.</summary>
    public static readonly FactKind Arrived = new("arrived", new[] { "days", "first" }, new[] { "from", "road" });

    public const string Name = "chronicle";
    public string Id => Name;

    readonly Func<string, string?> _named;

    public ChroniclePart(Func<string, string?> named) => _named = named;

    /// <summary>What the player could know, and nothing else. It tells no story: whoever shows it finds the words.</summary>
    public IEnumerable<Page> Pages => new Page[]
    {
        new(Name, run =>
        {
            var facts = Of(run).Read(knownTo: Chronicle.Everyone).ToArray();
            return new(new ChronicleView(facts, facts.SelectMany(f => f.Who.Concat(f.Words.Values)).Distinct().Select(id => (Id: id, Name: _named(id))).Where(x => x.Name is not null).ToDictionary(x => x.Id, x => x.Name!)));
        }),
    };

    public static Chronicle Of(RunState run) => run.Kept.Of<Chronicle>(Name) ?? new Chronicle();

    public RunState Opened(RunState run) => run.Kept.Of<Chronicle>(Name) is { } c ? run with { Kept = run.Kept.With(Name, c) } : run;

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var (fight, chronicle) = (story.Fight, Of(after));
        int Dead(Side side) => story.Fallen.Count(f => f.Side == side);
        var foe = fight.Foes.GroupBy(f => f.Species).OrderByDescending(g => g.Sum(f => f.Bodies)).ThenBy(g => g.Key, StringComparer.Ordinal).First().Key;
        // One fight is fought at a time, so the count of fights names its cause.
        var key = FormattableString.Invariant($"fight/{chronicle.Read(kinds: new[] { FightKind.Id }).Count() + 1}");
        return after with
        {
            Kept = after.Kept.With(Name, chronicle.Write(FightKind, key, fight.Day ?? before.Day, fight.Where ?? fight.Title, new[] { "hero", foe },
                new Dictionary<string, int>
                {
                    ["rounds"] = story.Rounds, ["spared"] = story.Spared, ["fell"] = Dead(Side.Enemy), ["lost"] = Dead(Side.Warband),
                    ["escaped"] = story.Remains.Where(r => r.Side == Side.Enemy).Sum(r => r.Bodies), ["dodged"] = story.Dodged, ["walled"] = story.Walled,
                },
                new Dictionary<string, string> { ["result"] = story.Won ? "won" : "lost", ["from"] = fight.From, ["title"] = fight.Title, ["foe"] = foe, ["opening"] = fight.Opening ?? "", ["captain"] = fight.Captain?.Title ?? "" }, new[] { Chronicle.Everyone })),
        };
    }
}
