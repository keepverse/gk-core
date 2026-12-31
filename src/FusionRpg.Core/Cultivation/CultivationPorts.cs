using FusionRpg.Contracts;

namespace FusionRpg.Core.Cultivation;

/// <summary>Randomness source; returns a value in [0, 1).</summary>
public interface DicePort
{
    double Roll01();
}

/// <summary>World environment facts read by gates (spirit-vein density, tags, ...).</summary>
public interface EnvironmentPort
{
    IReadOnlyDictionary<string, double> Tags(string actorId);
}

/// <summary>Consumable resources for activities/breakthrough aids (shared inventory).</summary>
public interface ResourcePort
{
    bool CanAfford(string actorId, IReadOnlyList<string> itemIds);
    void Spend(string actorId, IReadOnlyList<string> itemIds);
}

public sealed class NoEnvironment : EnvironmentPort
{
    public static readonly NoEnvironment Instance = new();
    public IReadOnlyDictionary<string, double> Tags(string actorId) => new Dictionary<string, double>();
}

public sealed class SeededDice : DicePort
{
    public static readonly SeededDice Instance = new();
    public double Roll01() => Random.Shared.NextDouble();
}

/// <summary>Persistence seam for CultivationProgress aggregates (hosts persist DTOs).</summary>
public interface CultivationProgressStore
{
    CultivationProgress? Get(string actorId, string trackId);
    void Set(string actorId, string trackId, CultivationProgress progress);
    void Delete(string actorId, string trackId);
    IReadOnlyDictionary<string, CultivationProgress> TracksOf(string actorId);
}

public sealed class InMemoryCultivationStore : CultivationProgressStore
{
    readonly Dictionary<string, Dictionary<string, CultivationProgress>> _byActor = new(StringComparer.Ordinal);

    public CultivationProgress? Get(string actorId, string trackId) =>
        _byActor.TryGetValue(actorId, out var inner) && inner.TryGetValue(trackId, out var progress)
            ? progress
            : null;

    public void Set(string actorId, string trackId, CultivationProgress progress)
    {
        if (!_byActor.TryGetValue(actorId, out var inner))
        {
            inner = new Dictionary<string, CultivationProgress>(StringComparer.Ordinal);
            _byActor[actorId] = inner;
        }
        inner[trackId] = progress;
    }

    public void Delete(string actorId, string trackId)
    {
        if (_byActor.TryGetValue(actorId, out var inner)) inner.Remove(trackId);
    }

    public IReadOnlyDictionary<string, CultivationProgress> TracksOf(string actorId) =>
        _byActor.TryGetValue(actorId, out var inner)
            ? new Dictionary<string, CultivationProgress>(inner, StringComparer.Ordinal)
            : new Dictionary<string, CultivationProgress>(StringComparer.Ordinal);

    public ProfileState Snapshot(string actorId)
    {
        var tracks = new Dictionary<string, CultivationProgressState>(StringComparer.Ordinal);
        if (_byActor.TryGetValue(actorId, out var inner))
        {
            foreach (var (trackId, progress) in inner) tracks[trackId] = progress.ToState();
        }
        return new ProfileState(1, tracks);
    }

    public void Clear(string actorId) => _byActor.Remove(actorId);
}

internal static class CultivationResults
{
    public static ReadResult<T> Ok<T>(T value) => ReadResult<T>.Success(value);

    public static ReadResult<T> Refuse<T>(string code, string? detail = null) =>
        ReadResult<T>.Refused(new Refusal(code, detail ?? code));
}
