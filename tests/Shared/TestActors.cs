using FusionRpg.TestSupport;
using FusionRpg.Core.Actors;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Characters;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Effects.Atoms;
using FusionRpg.Core.PassiveTree.Resolve;
using FusionRpg.Core.Stats;
using FusionRpg.Core.Stats.Aptitudes;
using FusionRpg.Core.Stats.Derived;
using FusionRpg.Core.Stats.Derived.Subsystems;
using Keepverse.Actor;

namespace FusionRpg.Tests.Shared;

/// <summary>Fighters for tests. They come out of the one actor host, like everyone else.</summary>
internal static class TestActors
{
    public static BattleActorSetup Fighter(string key, string side, ActorDefinition who, long count = 1) =>
        new(key, side, ActorHost.WithoutSaves().Resolve(ActorRef.Authored(who), count));

    /// <summary>The same seat with a changed definition in it.</summary>
    public static BattleActorSetup Authored(this BattleActorSetup setup, Func<ActorDefinition, ActorDefinition> change)
    {
        var host = ActorHost.WithoutSaves();
        return setup with { Actor = host.Resolve(ActorRef.Authored(change(setup.Actor.Who.Definition!)), setup.Actor.Count) };
    }

    /// <summary>The engine's numbers with only these lines on them, for tests of whoever reads the numbers.</summary>
    public static ActorDerivedSnapshot Snapshot(IEnumerable<DerivedModifier>? lines = null)
    {
        var channels = new ActorChannels(game: true);
        var hub = new ActorHub<int>(new ActorRules(new[] { "lines" }, channels.Derived, Array.Empty<string>(), Array.Empty<PerPoint>()), new[]
        {
            new Contributor<int>("lines", _ => (lines ?? Array.Empty<DerivedModifier>()).Select(l => new Contribution(
                string.IsNullOrWhiteSpace(l.SourceId) ? "test:line" : l.SourceId,
                channels.Define(l.ChannelId).Compose == DerivedComposeKind.FlatReplace ? ActorChannels.Flat(l.ChannelId, l.Value) : channels.Line(l), Need.None)), "no line"),
        });
        return ActorDerivedSnapshot.Read(hub.Resolve(0), channels.Registry);
    }

    /// <summary>The game's own numbers of an entity, under this stat system's modifiers.</summary>
    public static EntityFinal Resolve(this StatSystem stats, StatContext entity) =>
        new LawnActorHost(stats, BareLawnBoard.Instance).Resolve(entity).RuntimePrimary;

    public static EntityFinal Resolve(EntityBaseline measured, IEnumerable<StatModifier> mods, bool applyStats = true)
    {
        var stats = new StatSystem();
        stats.Upsert(mods);
        return stats.Resolve(new StatContext { Baseline = measured, ApplyStats = applyStats });
    }

    public static IReadOnlyList<BoundDerivedAtom> Lines(IEnumerable<BattleChannelMod>? mods) =>
        (mods ?? Array.Empty<BattleChannelMod>()).Select(m => new BoundDerivedAtom(m.ChannelId, new ActorChannels().Define(m.ChannelId).Compose switch
        {
            DerivedComposeKind.SumIncreased => DerivedModifierOp.Increased,
            DerivedComposeKind.MaxPriorityFlag => DerivedModifierOp.Flag,
            _ => DerivedModifierOp.Flat,
        }, m.Amount, "test:line")).ToList();

    /// <summary>A saved hero nothing has shaped yet, but for these attribute scores.</summary>
    public static SavedActor Hero(string id, int level = 1, params (string Attribute, int Score)[] scores) => new(
        id, "test-species", 10_001, level, null, null, 0,
        Scored(CharacterAttributeSheetEngine.Create(id, level, Rules()), scores),
        Array.Empty<EquippedAtomInput>(), Array.Empty<TreeLine>(), Array.Empty<string>(), 0, 0,
        Array.Empty<ProjectedLayerRow>(), Array.Empty<SavedAura>(), Array.Empty<string>());

    static CharacterAttributeState Scored(CharacterAttributeState state, (string Attribute, int Score)[] scores)
    {
        var all = state.Scores.ToDictionary(s => s.Key, s => s.Value, StringComparer.Ordinal);
        foreach (var (attribute, score) in scores) all[attribute] = score;
        return new CharacterAttributeState { InstanceId = state.InstanceId, Scores = all, UnspentPoints = state.UnspentPoints, HpCurrent = state.HpCurrent, HpMax = state.HpMax, Revision = state.Revision };
    }

    static CharacterAttributeRules Rules()
    {
        if (!CharacterAttributeRulesHub.IsConfigured)
            CharacterAttributeRulesHub.Configure(CharacterAttributeRulesLoader.Parse(
                File.ReadAllText(Path.Combine(CoreRoot.Path, "data", "tuning", "character-attributes.v1.json"))));
        return CharacterAttributeRulesHub.Rules;
    }

    /// <summary>One line of a worn item. Increases in content are per-mille.</summary>
    public static EquippedAtomInput Item(string channel, double amount, string op = "flat", string kind = "stat.derived", string role = "weapon", string item = "test-item") =>
        new(role, item, new AtomRow
        {
            AtomId = $"atom.{item}.t1", KindId = kind, FamilyId = $"atom.{item}", Name = item,
            ParamsJson = FormattableString.Invariant($"{{\"channel\":\"{channel}\",\"op\":\"{op}\",\"amount\":{amount}}}"),
        });

    /// <summary>A hero whose only worn lines are these.</summary>
    public static BattleActorSetup Geared(string key, string side, int level, params EquippedAtomInput[] items) =>
        Saved(key, side, Hero("hero." + key, level) with { Items = items });

    public static BattleActorSetup Saved(string key, string side, SavedActor hero, params SavedActor[] allies) => new(key, side,
        new ActorHost(new RecordedActors(allies.Prepend(hero))).ResolveSide(allies.Prepend(hero).Select(a => ActorRef.Saved(a.Id)).ToList())[0]);
}

/// <summary>A PvZ board a test describes system by system.</summary>
internal sealed class TestLawnBoard : ILawnBoard
{
    public Func<StatContext, int> Index { get; init; } = _ => 0;
    public Func<StatContext, AptitudeAllocation> Points { get; init; } = _ => AptitudeAllocation.Empty;
    public Func<StatContext, IReadOnlyList<ProjectedLayerRow>> Layers { get; init; } = _ => Array.Empty<ProjectedLayerRow>();
    public Func<StatContext, IReadOnlyList<BoundDerivedAtom>> Granted { get; init; } = _ => Array.Empty<BoundDerivedAtom>();
    public Func<StatContext, IReadOnlyList<StatusDerivedMod>> Status { get; init; } = _ => Array.Empty<StatusDerivedMod>();

    public int PowerIndex(StatContext entity) => Index(entity);
    public AptitudeAllocation Aptitudes(StatContext entity) => Points(entity);
    public IReadOnlyList<ProjectedLayerRow> SpeciesLayers(StatContext entity) => Layers(entity);
    public IReadOnlyList<BoundDerivedAtom> Grants(StatContext entity) => Granted(entity);
    public IReadOnlyList<StatusDerivedMod> Statuses(StatContext entity) => Status(entity);

    public LawnActorHost Host(StatSystem? stats = null) => new(stats ?? StatSystemBootstrap.CreateDefault(), this);
}
