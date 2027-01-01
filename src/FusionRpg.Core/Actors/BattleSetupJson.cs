using System.Text.Json;
using System.Text.Json.Serialization;
using FusionRpg.Core.Battle;
using FusionRpg.Core.Creatures.Layers;
using FusionRpg.Core.Items.Consumables;

namespace FusionRpg.Core.Actors;

/// <summary>Writes a fight as who takes part plus the saved records behind them, never as resolved numbers.
/// Reading resolves everyone again from those records through the same host.</summary>
sealed class BattleSetupJson : JsonConverter<BattleSetup>
{
    sealed record Stored(
        string WaveId, string? ZombossPatternId, int? ZombossEncounterIndex, IReadOnlyList<SavedActor> Saved,
        IReadOnlyList<BattleActorSetup> Squad, IReadOnlyList<BattleActorSetup> Wave, IReadOnlyList<ReinforcementBatch> Reinforcements);

    public override void Write(Utf8JsonWriter writer, BattleSetup setup, JsonSerializerOptions _)
    {
        var fighters = setup.Squad.Concat(setup.Wave).Concat(setup.Reinforcements.SelectMany(r => r.Actors));
        var saved = fighters.SelectMany(f => f.Actor.SavedParts).GroupBy(a => a.Id, StringComparer.Ordinal).Select(g => g.First()).ToList();
        JsonSerializer.Serialize(writer, new Stored(setup.WaveId, setup.ZombossPatternId, setup.ZombossEncounterIndex, saved, setup.Squad, setup.Wave, setup.Reinforcements), Options(null));
    }

    public override BattleSetup? Read(ref Utf8JsonReader reader, Type _, JsonSerializerOptions __)
    {
        using var document = JsonDocument.ParseValue(ref reader);
        if (!document.RootElement.TryGetProperty(nameof(Stored.Saved), out var saved)) return null;
        var host = new ActorHost(new RecordedActors(saved.Deserialize<List<SavedActor>>(Options(null))!));
        var stored = document.RootElement.Deserialize<Stored>(Options(host))!;
        return new BattleSetup
        {
            WaveId = stored.WaveId, ZombossPatternId = stored.ZombossPatternId, ZombossEncounterIndex = stored.ZombossEncounterIndex,
            Squad = stored.Squad, Wave = stored.Wave, Reinforcements = stored.Reinforcements,
        };
    }

    static JsonSerializerOptions Options(ActorHost? host) => new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new ActorJson(host), new LayerRowJson() },
    };

    sealed class ActorJson : JsonConverter<GameActor>
    {
        sealed record Named(string? SavedId, ActorDefinition? Definition, long Count, IReadOnlyList<string> Allies, int Injuries, IReadOnlyList<DraughtMod> Draughts);

        readonly ActorHost? _host;
        public ActorJson(ActorHost? host) => _host = host;

        public override void Write(Utf8JsonWriter writer, GameActor actor, JsonSerializerOptions options) => JsonSerializer.Serialize(writer,
            new Named(actor.Who.SavedId, actor.Who.Definition, actor.Count, actor.Moment.Allies, actor.Moment.Injuries, actor.Moment.Draughts), options);

        public override GameActor Read(ref Utf8JsonReader reader, Type _, JsonSerializerOptions options)
        {
            var named = JsonSerializer.Deserialize<Named>(ref reader, options)!;
            return _host!.Resolve(new ActorRef(named.SavedId, named.Definition), named.Count,
                new BattleMoment { Allies = named.Allies, Injuries = named.Injuries, Draughts = named.Draughts });
        }
    }

    sealed class LayerRowJson : JsonConverter<ProjectedLayerRow>
    {
        public override void Write(Utf8JsonWriter writer, ProjectedLayerRow row, JsonSerializerOptions options) =>
            JsonSerializer.Serialize(writer, ProjectedLayerRowJson.ToWire(row), options);
        public override ProjectedLayerRow Read(ref Utf8JsonReader reader, Type _, JsonSerializerOptions options) =>
            ProjectedLayerRowJson.FromWire(JsonSerializer.Deserialize<ProjectedLayerRowDto>(ref reader, options)!);
    }
}
