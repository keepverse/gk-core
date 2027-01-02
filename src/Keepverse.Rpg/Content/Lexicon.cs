using System.Globalization;

namespace Keepverse.Rpg;

public sealed record Word(string Name, string Text);

/// <summary>The sentences screens show around records: channel names, phrases, contract titles.</summary>
public sealed class Lexicon
{
    readonly IReadOnlyDictionary<string, string> _channels, _phrases;

    internal Lexicon(Node n, Vocabulary words)
    {
        var channels = n.Map("channels", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        if (channels.Keys.FirstOrDefault(c => !words.Channels.Any(w => w.Id == c)) is { } extra) throw n.Wrong($"unknown channel '{extra}'");
        foreach (var c in words.Channels)
            if (!channels.ContainsKey(c.Id)) channels[c.Id] = c.Name ?? throw n.Wrong($"channel '{c.Id}' has no name");
        _channels = channels;
        _phrases = n.Map("phrases", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        foreach (var p in Needed)
            if (!_phrases.ContainsKey(p)) throw n.Wrong($"phrase '{p}' is missing");
        if (_phrases.Keys.FirstOrDefault(p => !Needed.Contains(p)) is { } unused) throw n.Wrong($"unknown phrase '{unused}'");
        Rules = n.Map("rules", (c, k) =>
        {
            var w = c.Child(k);
            var word = new Word(w.Text("name"), w.Text("text"));
            w.End();
            return word;
        }).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        if (RuleSource.All.FirstOrDefault(r => !Rules.ContainsKey(r)) is { } unnamed) throw n.Wrong($"rule '{unnamed}' has no words");
        if (Rules.Keys.FirstOrDefault(r => !RuleSource.All.Contains(r)) is { } invented) throw n.Wrong($"unknown rule '{invented}'");
        var titles = n.Child("titles");
        (TitleFirst, TitleSecond) = (titles.Texts("first"), titles.Texts("second"));
        titles.End();
        n.End();
    }

    /// <summary>Words for what the rules themselves do, by <see cref="RuleSource"/>.</summary>
    public IReadOnlyDictionary<string, Word> Rules { get; }
    public IReadOnlyList<string> TitleFirst { get; }
    public IReadOnlyList<string> TitleSecond { get; }

    public string Channel(string id) => id.StartsWith(Words.TroopPrefix, StringComparison.Ordinal) ? Say("gift.troop", _channels[id[Words.TroopPrefix.Length..]]) : _channels[id];

    public string Say(string phrase, params object[] with) => string.Format(CultureInfo.InvariantCulture, _phrases[phrase], with);

    static readonly HashSet<string> Needed = new(StringComparer.Ordinal)
    {
        "gift.flat", "gift.increased", "gift.reduced", "gift.more", "gift.less", "gift.scoped", "gift.troop",
        "number.health", "number.armour", "number.move", "number.speed", "number.mains", "number.pincer", "number.troop", "number.bodies", "number.damage", "number.range", "number.radius",
        "number.push", "number.chains", "number.cooldown", "number.status", "number.impact", "number.tags", "number.headcount", "number.ward", "number.heal",
        "change.none", "change.locked", "change.open", "change.times",
        "fact.strike", "fact.strike.value", "fact.special", "fact.carries", "fact.nodes", "fact.skills", "fact.level", "fact.trait", "fact.scores", "fact.about", "fact.speed", "fact.armour", "fact.move",
        "note.impact", "note.frozen", "note.later", "note.ward",
        "camp.points", "camp.nodes", "camp.won", "camp.lost", "camp.level", "camp.fabled", "camp.board", "drop.fell", "tree.centre", "attribute.each",
    };
}
