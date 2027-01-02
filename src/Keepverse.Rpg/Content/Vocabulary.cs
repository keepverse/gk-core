namespace Keepverse.Rpg;

/// <summary>A number of an actor that gifts may name.</summary>
/// <param name="Least">It never comes to less.</param>
/// <param name="Name">What the player reads. Without one the pack's words.json must name it.</param>
/// <param name="Listed">The sheet lists it, though no rule of the game itself reads it.</param>
/// <param name="Base">What it is before anything is added, where the word itself says so and not tuning.json.</param>
public sealed record ChannelWord(string Id, double Least = 0, string? Name = null, bool Listed = false, double Base = 0);

/// <summary>Words content may use. Every part of the game brings its own, and the loader refuses any other, so a typo
/// cannot become a gift that silently does nothing.</summary>
public sealed class Vocabulary
{
    public static readonly Vocabulary None = new(Array.Empty<ChannelWord>());

    readonly HashSet<string> _channels;

    /// <param name="tags">What skills and grounds are made of, and what a gift can be limited to.</param>
    /// <param name="actorTags">What an actor can be.</param>
    /// <param name="perScore">Channels every attribute of the pack has one of: the id is what comes before the attribute's.</param>
    public Vocabulary(IReadOnlyList<ChannelWord> channels, IReadOnlyList<string>? tags = null, IReadOnlyList<string>? actorTags = null, IReadOnlyList<ChannelWord>? perScore = null)
    {
        (Channels, Tags, ActorTags, PerScore) = (channels, tags ?? Array.Empty<string>(), actorTags ?? Array.Empty<string>(), perScore ?? Array.Empty<ChannelWord>());
        _channels = All.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
    }

    public IReadOnlyList<ChannelWord> Channels { get; }
    public IReadOnlyList<string> Tags { get; }
    public IReadOnlyList<string> ActorTags { get; }
    public IReadOnlyList<ChannelWord> PerScore { get; }

    /// <summary>When a trigger can answer.</summary>
    public IReadOnlyList<string> Moments { get; init; } = Array.Empty<string>();
    /// <summary>What a trigger can do.</summary>
    public IReadOnlyList<EffectKind> Effects { get; init; } = Array.Empty<EffectKind>();
    /// <summary>What a trigger can ask first, by the word for it.</summary>
    public IReadOnlyDictionary<string, Func<Question, Condition>> Conditions { get; init; } = new Dictionary<string, Func<Question, Condition>>();
    /// <summary>Kinds of steps of a blow, by the word for each.</summary>
    public IReadOnlyDictionary<string, Func<Node, string, IBlowStep>> Steps { get; init; } = new Dictionary<string, Func<Node, string, IBlowStep>>();

    /// <summary>Its channels, the same for the troops of whoever carries the gift, and one for every tag a gift can add.</summary>
    public IEnumerable<ChannelWord> All => Channels
        .Concat(Channels.Select(c => new ChannelWord(Words.TroopPrefix + c.Id, double.NegativeInfinity)))
        .Concat(Tags.Select(t => new ChannelWord(Words.GainsPrefix + t))).Concat(Tags.Select(t => new ChannelWord(Words.ConvertsPrefix + t)));

    public bool HasChannel(string id) => _channels.Contains(id);

    /// <summary>The same with a tag for each element of the pack.</summary>
    internal Vocabulary With(IReadOnlyList<ElementEntry> elements) => new(Channels, Tags.Union(elements.Select(e => e.Id)).ToArray(), ActorTags, PerScore) { Moments = Moments, Effects = Effects, Conditions = Conditions, Steps = Steps };

    /// <summary>The same with the tags of these pools.</summary>
    internal Vocabulary With(IReadOnlyList<PoolEntry> pools)
    {
        var tags = Tags.Concat(pools.SelectMany(p => p.Tag.Tags)).ToArray();
        if (tags.Concat(ActorTags).GroupBy(t => t).FirstOrDefault(g => g.Count() > 1) is { } twice) throw new ContentException($"pools.json: the tag '{twice.Key}' is given twice");
        return new(Channels, tags, ActorTags, PerScore) { Moments = Moments, Effects = Effects, Conditions = Conditions, Steps = Steps };
    }

    /// <summary>The same with a channel for each of these attributes wherever one was asked for.</summary>
    internal Vocabulary With(IReadOnlyList<AttributeEntry> attributes) => PerScore.Count == 0 ? this
        : new(Channels.Concat(PerScore.SelectMany(p => attributes.Select(a => p with { Id = p.Id + a.Id, Name = $"{a.Name} {p.Name}" }))).ToArray(), Tags, ActorTags) { Moments = Moments, Effects = Effects, Conditions = Conditions, Steps = Steps };

    /// <summary>One vocabulary of several. A word has one owner.</summary>
    internal static Vocabulary Join(IEnumerable<IActorPart> parts)
    {
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        void Own(IActorPart part, string kind, string word)
        {
            if (!owners.TryAdd($"{kind} '{word}'", part.Id)) throw new ContentException($"{kind} '{word}' is brought by '{owners[$"{kind} '{word}'"]}' and by '{part.Id}'");
        }
        var all = parts.ToArray();
        foreach (var p in all)
        {
            foreach (var c in p.Words.Channels.Concat(p.Words.PerScore)) Own(p, "channel", c.Id);
            foreach (var t in p.Words.Tags.Concat(p.Words.ActorTags)) Own(p, "tag", t);
            foreach (var m in p.Words.Moments) Own(p, "moment", m);
            foreach (var e in p.Words.Effects) Own(p, "effect", e.Id);
            foreach (var c in p.Words.Conditions.Keys) Own(p, "question", c);
            foreach (var k in p.Words.Steps.Keys) Own(p, "step", k);
        }
        return new(all.SelectMany(p => p.Words.Channels).ToArray(), all.SelectMany(p => p.Words.Tags).ToArray(), all.SelectMany(p => p.Words.ActorTags).ToArray(), all.SelectMany(p => p.Words.PerScore).ToArray())
        {
            Moments = all.SelectMany(p => p.Words.Moments).ToArray(), Effects = all.SelectMany(p => p.Words.Effects).ToArray(),
            Conditions = all.SelectMany(p => p.Words.Conditions).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), Steps = all.SelectMany(p => p.Words.Steps).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal),
        };
    }
}
