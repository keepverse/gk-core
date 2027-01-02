using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>Writes down every fight, whoever made it.</summary>
internal sealed class ChroniclePart : IGamePart
{
    public static readonly FactKind FightKind = new("fight", new[] { "rounds", "spared", "fell", "lost", "escaped", "dodged", "walled" }, new[] { "result", "from", "title", "foe" })
    {
        Streak = "result",
        Records = new FactKind.Record[] { new("longest", "rounds", true), new("narrowest", "spared", false, When: "won"), new("largest", "fell", true, When: "won") },
    };

    public const string Name = "chronicle";
    public string Id => Name;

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
            Kept = after.Kept.With(Name, chronicle.Write(FightKind, key, fight.Day ?? before.Contract, fight.Where ?? fight.Title, new[] { "hero", foe },
                new Dictionary<string, int>
                {
                    ["rounds"] = story.Rounds, ["spared"] = story.Spared, ["fell"] = Dead(Side.Enemy), ["lost"] = Dead(Side.Warband),
                    ["escaped"] = story.Remains.Where(r => r.Side == Side.Enemy).Sum(r => r.Bodies), ["dodged"] = story.Dodged, ["walled"] = story.Walled,
                },
                new Dictionary<string, string> { ["result"] = story.Won ? "won" : "lost", ["from"] = fight.From, ["title"] = fight.Title, ["foe"] = foe }, new[] { Chronicle.Everyone })),
        };
    }
}
