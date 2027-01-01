using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Derived;
using Keepverse.Actor;

namespace FusionRpg.Core.Actors;

/// <summary>
/// The engine's stat catalog as platform channels, and the one translation of the two content kinds
/// (<c>stat.derived</c>, <c>stat.modify</c>) into gifts. A line no number can carry is refused with its
/// reason, never dropped.
/// </summary>
public sealed class ActorChannels
{
    public static readonly string MaxHp = DerivedStatChannels.ResourceMax("hp");

    /// <summary>Open vocabularies: one number per status id.</summary>
    static readonly string[] StatusFamilies =
    {
        "power", "resist", "duration", "durationReduction", "intensity", "intensityReduction", "immune", "immuneReduction", "expose",
    };

    readonly DerivedStatRegistry _registry = DerivedStatRegistry.CreateDefault();
    readonly bool _game;

    /// <param name="game">True on a PvZ board, whose own fields take the progression bonuses.</param>
    public ActorChannels(bool game = false) => _game = game;

    public IEnumerable<Channel> Derived => _registry.AllRegistered.Select(Of)
        .Concat(StatusFamilies.Select(f => Of(Define($"status.{f}.any")) with { Id = $"status.{f}.*" }));

    public DerivedStatDef Define(string channel) =>
        _registry.TryResolveChannel(channel, out var def) ? def : throw new UnknownDerivedChannelException(channel);

    public DerivedStatRegistry Registry => _registry;

    /// <summary>The number of an actor nothing has given anything.</summary>
    internal static double Bare(DerivedStatDef def) => def.Compose == DerivedComposeKind.FlatReplace ? 0 : def.DefaultValue;

    static Channel Of(DerivedStatDef def) => new(def.ChannelId, Bare(def),
        def.Compose == DerivedComposeKind.MaxPriorityFlag ? 0 : double.NegativeInfinity,
        def.Cap ?? double.PositiveInfinity);

    /// <summary>A <c>stat.derived</c> line: points added to one number. Content validation accepts the same
    /// operations, so a refusal here is a line that came from somewhere else.</summary>
    public Gift Line(string channel, DerivedModifierOp op, double amount)
    {
        var compose = Define(channel).Compose;
        if (compose == DerivedComposeKind.FlatReplace)
            return new Gift.Refused($"{op} {channel}", "only the actor's level sets this number");
        if (!AtomRowValidator.DerivedComposeAcceptedOps[compose].Contains(op.ToString().ToLowerInvariant()))
            return new Gift.Refused($"{op} {channel}", $"this number takes only {string.Join(" or ", AtomRowValidator.DerivedComposeAcceptedOps[compose])}");
        if (!_game && channel.StartsWith("progression.bonus.", StringComparison.Ordinal))
            return new Gift.Refused($"{op} {channel}", "only the external PvZ board has this field; content names a fight's health and defense itself");
        return Flat(channel, amount);
    }

    public Gift Line(DerivedModifier line) => Line(line.ChannelId, line.Op, line.Value);

    /// <summary>A <c>stat.modify</c> line, whose channels are the external game's: each goes to the number a
    /// fight reads for it. Increases are percent.</summary>
    public static Gift Primary(string channel, Op op, double amount) => channel switch
    {
        StatChannels.Atk => new Gift.Number(DerivedStatChannels.CombatPowerOmni, op, amount, TagSet.Any),
        StatChannels.MaxHp => new Gift.Number(MaxHp, op, amount, TagSet.Any),
        StatChannels.Defense => new Gift.Number(DerivedStatChannels.CombatDefenseOmni, op, amount, TagSet.Any),
        StatChannels.Hp => new Gift.Refused($"{op} {channel}", "current health belongs to a fight; only maximum health is a trait of the actor"),
        _ => new Gift.Refused($"{op} {channel}", "only the external PvZ board has this number"),
    };

    public static Gift Flat(string channel, double amount) => new Gift.Number(channel, Op.Flat, amount, TagSet.Any);
}

/// <summary>A contributor whose whole work is one function of the subject.</summary>
sealed class Contributor<TSubject> : IContributor<TSubject>
{
    readonly Func<TSubject, IEnumerable<Contribution>> _gifts;
    readonly string _otherwise;

    public Contributor(string id, Func<TSubject, IEnumerable<Contribution>> gifts, string otherwise) =>
        (Id, _gifts, _otherwise) = (id, gifts, otherwise);

    public string Id { get; }
    public Contributed From(TSubject subject) => Contributed.Of(_gifts(subject), _otherwise);
}
