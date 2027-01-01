using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures;
using FusionRpg.Core.Stats.Derived;
using Keepverse.Actor;

namespace FusionRpg.Core.Actors;

/// <summary>
/// The engine's one definition of an actor: its channels and its contributors, on the actor platform. The
/// sheet, squads, waves, encounters, sieges and the simulators all ask it, by naming who and how many.
/// </summary>
public sealed class ActorHost
{
    static readonly string[] Contributors =
        { "level", "attributes", "items", "tree", "species", "traits", "bond", "auras", "actions", "battle" };

    readonly ISavedActors _saved;
    readonly ActorHub<ActorSubject> _hub;

    public ActorHost(ISavedActors saved)
    {
        _saved = saved ?? throw new ArgumentNullException(nameof(saved));
        var channels = new ActorChannels();
        Registry = channels.Registry;
        _hub = new ActorHub<ActorSubject>(
            new ActorRules(Contributors, channels.Derived, Array.Empty<string>(), Array.Empty<PerPoint>()),
            new IContributor<ActorSubject>[]
            {
                new LevelGiver(channels), new AttributesGiver(channels), new ItemsGiver(channels), new TreeGiver(channels),
                new SpeciesGiver(channels), new TraitsGiver(channels), new BondGiver(channels), new AurasGiver(channels),
                new ActionsGiver(channels), new BattleGiver(channels),
            });
    }

    /// <summary>A host for fights nobody's save takes part in.</summary>
    public static ActorHost WithoutSaves() => new(new RecordedActors(Array.Empty<SavedActor>()));

    public DerivedStatRegistry Registry { get; }

    public GameActor Resolve(ActorRef who, long count = 1) => Resolve(who, count, BattleMoment.None);

    internal GameActor Resolve(ActorRef who, long count, BattleMoment moment) => Resolve(who, count,
        new ActorSubject(who.SavedId is { } id ? _saved.Load(id) : null, who.Definition, moment.Allies.Select(_saved.Load).ToArray(), moment));

    /// <summary>One side of a fight, one body each. Everyone hears the auras the others share.</summary>
    public IReadOnlyList<GameActor> ResolveSide(IReadOnlyList<ActorRef> side)
    {
        var saved = side.Select(w => w.SavedId).OfType<string>().Distinct(StringComparer.Ordinal).ToDictionary(id => id, _saved.Load, StringComparer.Ordinal);
        return side.Select(who =>
        {
            var allies = saved.Keys.Where(id => id != who.SavedId).ToArray();
            return Resolve(who, 1, new ActorSubject(who.SavedId is { } id ? saved[id] : null, who.Definition,
                allies.Select(a => saved[a]).ToArray(), new BattleMoment { Allies = allies }));
        }).ToList();
    }

    /// <summary>A wave under an enemy commander.</summary>
    public static IReadOnlyList<BattleActorSetup> Lead(IReadOnlyList<BattleActorSetup> wave, CommanderPattern pattern)
    {
        var host = WithoutSaves();
        return wave.Select(a => a.LedBy(host, pattern)).ToList();
    }

    /// <summary>The stand-in squad of a player who owns nobody yet.</summary>
    public static IReadOnlyList<BattleActorSetup> SimSquad()
    {
        var who = ActorRef.Authored(new ActorDefinition { SpeciesId = "sim-squad", TypeId = CreatureSpeciesCatalog.CreatureTypeIdFloor }.At(5));
        return Enumerable.Range(0, 2).Select(i => new BattleActorSetup($"squad:{i}", "squad", WithoutSaves().Resolve(who))).ToList();
    }

    internal GameActor Resolve(ActorRef who, long count, ActorSubject subject) =>
        new(this, who, subject, _hub.Resolve(subject, count));
}

/// <summary>An actor the host resolved. Readers take every number from here.</summary>
public sealed class GameActor
{
    readonly ActorHost _host;
    readonly ActorSubject _subject;

    internal GameActor(ActorHost host, ActorRef who, ActorSubject subject, ResolvedActor resolved)
    {
        (_host, _subject, Who, Resolved) = (host, subject, who, resolved);
        Derived = ActorDerivedSnapshot.Read(resolved, host.Registry);
        UnitHp = ResourceChannelReader.Max(Derived, "hp");
        TraitIds = resolved.Tags.Tags.Where(t => t.StartsWith(TraitsGiver.Tag, StringComparison.Ordinal)).Select(t => t[TraitsGiver.Tag.Length..]).ToArray();
        ElementTypes = ActorElementTypes.Create(subject.ElementPrimary, subject.ElementSecondary == subject.ElementPrimary ? null : subject.ElementSecondary);
    }

    public ActorRef Who { get; }
    public ResolvedActor Resolved { get; }
    public ActorDerivedSnapshot Derived { get; }

    public string SpeciesId => _subject.SpeciesId;
    public int TypeId => _subject.TypeId;
    public int Level => _subject.Level;
    public ElementTypeId? ElementPrimary => _subject.ElementPrimary;
    public ElementTypeId? ElementSecondary => _subject.ElementSecondary;
    public ActorElementTypes ElementTypes { get; }
    public IReadOnlyList<string> TraitIds { get; }

    public long Count => Resolved.Count;
    public long UnitHp { get; }
    public long MaxHp => checked(UnitHp * Count);

    internal BattleMoment Moment => _subject.Moment;
    internal IEnumerable<SavedActor> SavedParts => _subject.Saved is { } s ? _subject.Allies.Prepend(s) : _subject.Allies;

    /// <summary>The same actor at another moment of its fight. Its saved data is not read again, so a fight
    /// keeps the actor it started with.</summary>
    internal GameActor At(BattleMoment moment)
    {
        if (!moment.Allies.SequenceEqual(Moment.Allies, StringComparer.Ordinal))
            throw new InvalidOperationException("who stands on a side is settled when the fight is set up");
        return _host.Resolve(Who, Count, _subject with { Moment = moment });
    }
}
