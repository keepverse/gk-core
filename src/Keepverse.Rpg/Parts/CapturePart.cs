using Keepverse.Roster;

namespace Keepverse.Rpg;

/// <param name="Failures">How many got away since the last was taken.</param>
/// <param name="Last">What came of those who were sealed in the last fight.</param>
public sealed record CaptureState(int Failures, IReadOnlyList<Sealed> Last);

/// <param name="Who">The id they have among the player's people; none when they got away.</param>
public sealed record Sealed(string Name, string Species, int Chance, string? Who);
/// <param name="Bound">The seal is on them: if they fall now, this is drawn.</param>
public sealed record CaptiveView(string Actor, string Name, int Chance, bool Bound);
public sealed record SealedView(string Name, string Kind, int Chance, string? Who);
/// <param name="Here">Everyone in this fight who could be taken, with the chance as things stand.</param>
/// <param name="PerStatus">Percent more for everything else that ails them: they burn, bleed, are frozen.</param>
/// <param name="Likelier">Percent more, for those who got away since the last was taken; it is in every chance already.</param>
public sealed record CapturesView(IReadOnlyList<CaptiveView> Here, IReadOnlyList<SealedView> Last, int Likelier, int PerStatus);

/// <summary>Enemies with a name can be taken alive: whoever falls under the seal may serve the one who beat them. They come as they
/// were, with their name, their level and what they had learned.</summary>
public sealed class CapturePart : IActorPart, IGamePart
{
    public const string Name = "captures";

    readonly CapturePart? _loaded;
    readonly GameTable? _table;
    CaptureRules? _rules;
    string _seal = "";

    /// <summary>To be given to the content.</summary>
    public CapturePart() { }

    /// <summary>To be given to the game, with the one the content has read.</summary>
    public CapturePart(CapturePart loaded, GameTable table) => (_loaded, _table) = (loaded, table);

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    CaptureRules R => _loaded!._rules!;
    string Seal => _loaded!._seal;
    RpgContent C => _table!.Rules.Content;

    public void Read(string file, Node n, RpgContent content)
    {
        _rules = new(n.Int("chance"), n.Int("perRung"), n.Int("perStatus"), n.Int("perFailure"), n.Int("least"), n.Int("most"));
        _seal = content.Statuses[n.Text("seal")].Id;
        n.End();
    }

    static CaptureState Of(RunState run) => run.Kept.Of<CaptureState>(Name) ?? new(0, Array.Empty<Sealed>());

    int Chance(string species, IEnumerable<string> ails, RunState run) => R.Of(C.Species[species].Rarity, ails.Count(id => id != Seal && C.Statuses.Find(id) is { Bad: true }), Of(run).Failures);

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(View(run))) };

    CapturesView View(RunState run) => new(
        run.Live is not { } live ? Array.Empty<CaptiveView>() : live.Living.Where(f => f.Side == Side.Enemy && f.Build.Unique).Select(f => f.Statuses.Where(s => !s.Immune).Select(s => s.Id).Distinct().ToArray() is var ails
            ? new CaptiveView(f.Name, f.Build.Name, Chance(f.Build.Species, ails, run), ails.Contains(Seal)) : null!).ToArray(),
        Of(run).Last.Select(s => new SealedView(s.Name, s.Species, s.Chance, s.Who)).ToArray(), R.PerFailure * Of(run).Failures, R.PerStatus);

    /// <summary>Whoever goes down under the seal lives, whether they will serve or get away.</summary>
    public IReadOnlyList<Alive> Spares(RunState before, FightStory story) => !story.Won ? Array.Empty<Alive>() : story.Fallen
        .Where(f => f.Side == Side.Enemy && f.Tags.Contains(Seal) && story.Remains.Any(r => r.Actor == f.Actor && r.Unique)).Select(f => new Alive(f.Species, 1) { Somebody = f }).ToArray();

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var (state, last) = (Of(after) with { Last = Array.Empty<Sealed>() }, new List<Sealed>());
        foreach (var fallen in story.Alive.Select(a => a.Somebody).OfType<Fallen>())
        {
            var build = before.Live!.Fighters.First(f => f.Name == fallen.Actor).Build;
            var chance = Chance(build.Species, fallen.Tags, after with { Kept = after.Kept.With(Name, state) });
            string? who = null;
            if (before.Draw("taken", fallen.Actor).Chance(chance))
            {
                who = FormattableString.Invariant($"person-{after.Named + 1}");
                var someone = new Person(who, build.Name, build.Species)
                {
                    Xp = Levels.At(C, build.Level), Scores = build.Scores, Nodes = build.Nodes, Paid = build.Nodes, Traits = build.Traits, Legion = Person.Resting,
                    Origin = new(C.Species[build.Species].Rarity, false, story.Fight.Title),
                };
                after = _table!.Joined(after with { Named = after.Named + 1, People = after.People.Append(someone).ToArray() }, who);
            }
            // Who got away may lead others another day.
            if (who is null) after = after with { Fallen = after.Fallen.Where(n => n != build.Name).ToArray() };
            state = state with { Failures = who is null ? state.Failures + 1 : 0 };
            last.Add(new(build.Name, build.Species, chance, who));
        }
        return after with { Kept = after.Kept.With(Name, state with { Last = last }) };
    }
}
