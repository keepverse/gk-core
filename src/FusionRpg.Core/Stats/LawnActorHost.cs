using FusionRpg.Core.Actors;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Power;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using FusionRpg.Core.Status;
using Keepverse.Actor;

namespace FusionRpg.Core.Stats;

/// <summary>What a live PvZ board knows about its entities. Every member is asked; a board without a system
/// returns an empty answer for it.</summary>
public interface ILawnBoard
{
    int PowerIndex(StatContext entity);
    AptitudeAllocation Aptitudes(StatContext entity);
    IReadOnlyList<ProjectedLayerRow> SpeciesLayers(StatContext entity);
    IReadOnlyList<BoundDerivedAtom> Grants(StatContext entity);
    IReadOnlyList<StatusDerivedMod> Statuses(StatContext entity);
}

/// <summary>A board with no RPG systems: the simulator's.</summary>
public sealed class BareLawnBoard : ILawnBoard
{
    public static readonly BareLawnBoard Instance = new();
    public int PowerIndex(StatContext entity) => 0;
    public AptitudeAllocation Aptitudes(StatContext entity) => AptitudeAllocation.Empty;
    public IReadOnlyList<ProjectedLayerRow> SpeciesLayers(StatContext entity) => Array.Empty<ProjectedLayerRow>();
    public IReadOnlyList<BoundDerivedAtom> Grants(StatContext entity) => Array.Empty<BoundDerivedAtom>();
    public IReadOnlyList<StatusDerivedMod> Statuses(StatContext entity) => Array.Empty<StatusDerivedMod>();
}

/// <param name="RuntimePrimary">The game's own numbers under cheats and collection bonuses.</param>
/// <param name="AppliedCombat">The same with the progression bonuses: what is written back to the game.</param>
public sealed record ActorResolveResult(EntityFinal RuntimePrimary, ActorDerivedSnapshot Derived, EntityFinal AppliedCombat, ResolvedActor Actor)
{
    public ActorElementTypes ElementTypes { get; init; } = ActorElementTypes.Neutral;
}

/// <summary>An entity standing on a PvZ board, on the same actor platform as every other fighter. Its numbers
/// start from what the external game measured.</summary>
public sealed class LawnActorHost
{
    sealed record Entity(StatContext Ctx, IReadOnlyList<StatModifier> Mods);

    internal const string DefenseFlat = StatChannels.Defense + ".flat";
    static readonly string[] Contributors = { "game", "level", "aptitudes", "species", "grants", "statuses" };

    readonly ActorHub<Entity> _hub;
    readonly ActorChannels _channels = new(game: true);
    readonly ILawnBoard _board;

    public LawnActorHost(StatSystem stats, ILawnBoard board)
    {
        Stats = stats ?? throw new ArgumentNullException(nameof(stats));
        _board = board ?? throw new ArgumentNullException(nameof(board));
        var game = StatChannels.All.Select(c => new Channel(c)).Append(new Channel(DefenseFlat));
        _hub = new ActorHub<Entity>(new ActorRules(Contributors, _channels.Derived.Concat(game), Array.Empty<string>(), Array.Empty<PerPoint>()), new[]
        {
            new Contributor<Entity>("game", Game, "the game measured nothing"),
            new Contributor<Entity>("level", Level, "no level"),
            new Contributor<Entity>("aptitudes", e => Lines(Aptitudes(e.Ctx)), "no points spent"),
            new Contributor<Entity>("species", e => Lines(SpeciesLayers(e.Ctx)), "no species layer"),
            new Contributor<Entity>("grants", e => Lines(board.Grants(e.Ctx).Select(a => new DerivedModifier(a.Channel, a.Op, a.Amount, SourceId: a.SourceId))), "nothing granted"),
            new Contributor<Entity>("statuses", e => Lines(board.Statuses(e.Ctx).Select(s => new DerivedModifier(s.Channel, s.Op, s.Amount, SourceId: s.SourceId))), "no status"),
        });
    }

    public StatSystem Stats { get; }
    public IReadOnlyList<string> ContributorIds => _hub.Rules.Contributors;

    public ActorResolveResult Resolve(StatContext ctx)
    {
        var entity = new Entity(ctx ?? throw new ArgumentNullException(nameof(ctx)), Stats.ModifiersFor(ctx));
        var actor = _hub.Resolve(entity);
        var derived = ActorDerivedSnapshot.Read(actor, _channels.Registry);
        var primary = EntityFinal.Read(channel => actor.Number(channel), actor.Number(DefenseFlat), ctx, entity.Mods);
        return new ActorResolveResult(primary, derived, primary.WithBonuses(derived), actor) { ElementTypes = ctx.ElementTypes };
    }

    public ActorDerivedSnapshot ResolveDerived(StatContext ctx) => Resolve(ctx).Derived;

    public (ActorDerivedSnapshot Snapshot, DerivedContributionBag Contributions) ResolveDerivedWithContributions(StatContext ctx)
    {
        var resolved = Resolve(ctx);
        return (resolved.Derived, DerivedContributionBag.From(resolved.Actor));
    }

    /// <summary>The measured numbers and every cheat, collection and session modifier on them. An override
    /// stands in for everything else on its channel, as the cheat panel promises.</summary>
    static IEnumerable<Contribution> Game(Entity e)
    {
        foreach (var channel in StatChannels.All)
        {
            var mods = e.Mods.Where(m => m.Channel == channel).ToList();
            var isDefense = channel == StatChannels.Defense;
            if (mods.Where(m => m.Op == ModifierOp.Override).OrderByDescending(m => m.Priority).ThenBy(m => m.SourceId, StringComparer.Ordinal).FirstOrDefault() is { } top)
            {
                yield return Give(SourceOf(top), channel, top.Value);
                continue;
            }
            yield return Give("game:measured", channel, isDefense ? 1 : e.Ctx.Baseline.Of(channel));
            if (!e.Ctx.ApplyStats) continue;
            foreach (var m in mods)
                yield return m.Op == ModifierOp.Flat
                    ? Give(SourceOf(m), isDefense ? DefenseFlat : channel, m.Value)
                    : new Contribution(SourceOf(m), new Gift.Number(channel, m.Op == ModifierOp.More ? Op.More : Op.Increased, m.Value * 100, TagSet.Any), Need.None);
        }
    }

    IEnumerable<Contribution> Level(Entity e)
    {
        var index = _board.PowerIndex(e.Ctx);
        yield return Give(ContributionSourceIds.Progression, DerivedStatChannels.ProgressionPower, index);
        yield return Give(ContributionSourceIds.Progression, DerivedStatChannels.ProgressionRealm, StatusPolicy.ProgressionPowerStubDefault);
        var theta = Math.Max(1, index);
        foreach (var id in DerivedStatChannels.ResourceIds)
        {
            yield return Give(ContributionSourceIds.ResourceBaseline, DerivedStatChannels.ResourceMax(id), BattleRuleset.BaseResourceMax(theta, id, Math.Max(1, e.Ctx.Baseline.MaxHp)));
            yield return Give(ContributionSourceIds.ResourceBaseline, DerivedStatChannels.ResourceRegen(id), BattleRuleset.BaseResourceRegen(theta, id));
        }
    }

    // The lawn resolves per hit, so the two ladder walks are kept until their own data object changes.
    readonly Dictionary<(StatSide, int, int), (AptitudeAllocation From, IReadOnlyList<DerivedModifier> Lines)> _aptitudes = new();
    readonly Dictionary<(StatSide, int, int), (IReadOnlyList<ProjectedLayerRow> From, IReadOnlyList<DerivedModifier> Lines)> _species = new();

    IReadOnlyList<DerivedModifier> Aptitudes(StatContext ctx)
    {
        var allocation = _board.Aptitudes(ctx);
        if (allocation.GrandTotal() <= 0) return Array.Empty<DerivedModifier>();
        var key = (ctx.Side, ctx.TypeId, _board.PowerIndex(ctx));
        if (!_aptitudes.TryGetValue(key, out var kept) || !ReferenceEquals(kept.From, allocation))
            _aptitudes[key] = kept = (allocation, AptitudeResolver.Resolve(allocation, AptitudeTuningHub.Tuning, new PowerLadder(PowerTuningHub.Tuning), key.Item3, _channels.Registry));
        return kept.Lines;
    }

    IReadOnlyList<DerivedModifier> SpeciesLayers(StatContext ctx)
    {
        var rows = _board.SpeciesLayers(ctx);
        if (rows.Count == 0) return Array.Empty<DerivedModifier>();
        var key = (ctx.Side, ctx.TypeId, _board.PowerIndex(ctx));
        if (!_species.TryGetValue(key, out var kept) || !ReferenceEquals(kept.From, rows))
            _species[key] = kept = (rows, SpeciesLayerProjector.Resolve(rows, new PowerLadder(PowerTuningHub.Tuning).Value(key.Item3)));
        return kept.Lines;
    }

    IEnumerable<Contribution> Lines(IEnumerable<DerivedModifier> lines) =>
        lines.Select(l => new Contribution(l.SourceId, _channels.Line(l), Need.None));

    static Contribution Give(string source, string channel, double flat) => new(source, ActorChannels.Flat(channel, flat), Need.None);
    static string SourceOf(StatModifier m) => ContributionSourceIds.Primary(m.SourceKind, m.SourceId);
}
