namespace Keepverse.Rpg;

/// <summary>Something they did, or that was done to them, worth telling.</summary>
/// <param name="Kind"><see cref="Captain"/>, <see cref="Alive"/>, <see cref="Greatest"/>, <see cref="Last"/> or <see cref="Fell"/>.</param>
/// <param name="What">Whom it was about: a name, or a species.</param>
public sealed record Memory(string Kind, string? What, string Where, int Contract)
{
    /// <summary>The species of whom it was about.</summary>
    public string? Of { get; init; }

    /// <summary>Felled somebody of the enemy who had a name.</summary>
    public const string Captain = "captain";
    /// <summary>Brought somebody with a name down alive.</summary>
    public const string Alive = "alive";
    /// <summary>Felled a body dearer than any they had felled before.</summary>
    public const string Greatest = "greatest";
    /// <summary>Everyone else with a name had fallen, and the fight was won.</summary>
    public const string Last = "last";
    public const string Fell = "fell";
}

/// <param name="Felled">Bodies that fell to their hand.</param>
public sealed record Renown(int Fights, int Won, int Felled, int Fell, IReadOnlyList<Memory> Memories)
{
    public static readonly Renown None = new(0, 0, 0, 0, Array.Empty<Memory>());
}

/// <param name="Name">Of whom it was about, as it is told.</param>
/// <param name="Of">Their species.</param>
public sealed record MemoryView(string Kind, string? Name, string? Of, string Where, int Contract);
public sealed record RenownView(string Who, string Name, int Fights, int Won, int Felled, int Fell, IReadOnlyList<MemoryView> Memories);

/// <summary>What each of the player's people has done. Nothing depends on it: it is why one of them is not just anyone.</summary>
public sealed class RenownPart : IGamePart
{
    public const string Name = "renown";

    readonly RpgContent _content;
    public RenownPart(GameTable table) => _content = table.Rules.Content;

    public string Id => Name;

    public static Renown Of(Person p) => p.Kept.Of<Renown>(Name) ?? Renown.None;

    public IEnumerable<Page> Pages => new[] { new Page(Name, run => new(run.People.Concat(run.Dead.Where(d => d.Id != RunState.HeroId)).Select(View).ToArray())) };

    RenownView View(Person p) => Of(p) is var d ? new(p.Id, p.Name, d.Fights, d.Won, d.Felled, d.Fell,
        d.Memories.Select(m => new MemoryView(m.Kind, m.What is { } what && _content.Species.Find(what) is { } s ? s.One : m.What, m.Of, m.Where, m.Contract)).ToArray()) : null!;

    public RunState Ended(RunState before, FightStory story, RunState after)
    {
        var ours = before.Live!.Fighters.Where(f => f.Side == Side.Warband && f.Build.Id is not null && f.Build.Unique).ToArray();
        foreach (var f in ours)
        {
            if (after.Find(f.Build.Id!) is not { } p) continue;
            var (d, where) = (Of(p), story.Fight.Title);
            var felled = story.Fallen.Where(x => x.Side == Side.Enemy && x.By == f.Name).ToArray();
            var news = new List<Memory>();
            void Tell(string kind, string? what, string? of) => news.Add(new(kind, what, where, before.Contract) { Of = of });
            foreach (var x in felled.Select(x => x.Actor).Distinct().Select(a => story.Remains.First(r => r.Actor == a)).Where(r => r.Unique && r.Bodies == 0)) Tell(Memory.Captain, x.Called, x.Species);
            foreach (var x in story.Alive.Select(a => a.Somebody).Where(x => x?.By == f.Name)) Tell(Memory.Alive, story.Remains.First(r => r.Actor == x!.Actor).Called, x!.Species);
            decimal Dear(string species) => _content.Species.Find(species)?.Cost ?? 0;
            if (felled.Select(x => x.Species).MaxBy(Dear) is { } great && Dear(great) > d.Memories.Where(m => m.Kind == Memory.Greatest).Select(m => Dear(m.What!)).DefaultIfEmpty(1).Max()) Tell(Memory.Greatest, great, great);
            if (story.Won && !f.Fell && ours.Length > 1 && ours.All(o => o == f || o.Fell)) Tell(Memory.Last, null, null);
            if (f.Fell)
            {
                var by = story.Fallen.LastOrDefault(x => x.Actor == f.Name)?.By is { } killer ? story.Remains.FirstOrDefault(r => r.Actor == killer) : null;
                Tell(Memory.Fell, by?.Called, by?.Species);
            }
            after = after.With(p.Id, x => x with { Kept = x.Kept.With(Name, new Renown(d.Fights + 1, d.Won + (story.Won ? 1 : 0), d.Felled + felled.Length, d.Fell + (f.Fell ? 1 : 0), d.Memories.Concat(news).ToArray())) });
        }
        return after;
    }
}
