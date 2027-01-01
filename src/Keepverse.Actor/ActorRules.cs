namespace Keepverse.Actor;

/// <summary>A number every actor has. Gifts may only name declared channels.</summary>
/// <param name="Id">A name, or a family ending in <c>.*</c> that covers every longer name.</param>
/// <param name="Base">The value with no gifts.</param>
public sealed record Channel(string Id, double Base = 0, double Min = double.NegativeInfinity, double Max = double.PositiveInfinity);

/// <summary>What one point of a score does.</summary>
public sealed record PerPoint(string Score, string Channel, Op Op, double Amount, TagSet For);

/// <summary>A host's vocabulary: which systems must contribute, which numbers exist, which of them are scores
/// that gates read, and what a point of each score is worth.</summary>
public sealed class ActorRules
{
    readonly Dictionary<string, Channel> _channels;
    readonly HashSet<string> _scores;

    public ActorRules(IEnumerable<string> contributors, IEnumerable<Channel> channels, IEnumerable<string> scores, IEnumerable<PerPoint> perPoint)
    {
        Contributors = contributors.ToArray();
        if (Contributors.Count == 0) throw new ActorRuleException("a host must name its contributors");
        _channels = channels.ToDictionary(c => c.Id, StringComparer.Ordinal);
        _scores = new HashSet<string>(scores, StringComparer.Ordinal);
        PerPoint = perPoint.ToArray();
        foreach (var score in _scores) Channel(score);
        foreach (var p in PerPoint)
        {
            if (!_scores.Contains(p.Score)) throw new ActorRuleException($"'{p.Score}' is not a score");
            if (_scores.Contains(p.Channel)) throw new ActorRuleException($"score '{p.Score}' cannot feed score '{p.Channel}'");
            Channel(p.Channel);
        }
    }

    public IReadOnlyList<string> Contributors { get; }
    public IReadOnlyList<PerPoint> PerPoint { get; }
    public IReadOnlyCollection<string> Scores => _scores;
    public IReadOnlyCollection<Channel> Channels => _channels.Values;

    public bool IsScore(string channel) => _scores.Contains(channel);

    public Channel Channel(string id)
    {
        if (_channels.TryGetValue(id, out var channel)) return channel;
        for (var dot = id.LastIndexOf('.'); dot > 0; dot = id.LastIndexOf('.', dot - 1))
            if (_channels.TryGetValue(id[..dot] + ".*", out var family)) return family with { Id = id };
        throw new ActorRuleException($"no channel '{id}' is declared");
    }
}
