using System.Globalization;

namespace Keepverse.Rpg;

/// <summary>The sentences screens show around records: channel names, phrases, contract titles.</summary>
public sealed class Lexicon
{
    readonly IReadOnlyDictionary<string, string> _channels, _phrases;

    internal Lexicon(Node n)
    {
        _channels = n.Map("channels", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        foreach (var c in Words.OwnChannels)
            if (!_channels.ContainsKey(c)) throw n.Wrong($"channel '{c}' has no name");
        if (_channels.Keys.FirstOrDefault(c => !Words.OwnChannels.Contains(c)) is { } extra) throw n.Wrong($"unknown channel '{extra}'");
        _phrases = n.Map("phrases", (c, k) => c.Text(k)).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        foreach (var p in Needed)
            if (!_phrases.ContainsKey(p)) throw n.Wrong($"phrase '{p}' is missing");
        if (_phrases.Keys.FirstOrDefault(p => !Needed.Contains(p)) is { } unused) throw n.Wrong($"unknown phrase '{unused}'");
        var titles = n.Child("titles");
        (TitleFirst, TitleSecond) = (titles.Texts("first"), titles.Texts("second"));
        titles.End();
        n.End();
    }

    public IReadOnlyList<string> TitleFirst { get; }
    public IReadOnlyList<string> TitleSecond { get; }

    public string Channel(string id) => id.StartsWith(Words.TroopPrefix, StringComparison.Ordinal) ? Say("gift.troop", _channels[id[Words.TroopPrefix.Length..]]) : _channels[id];

    public string Say(string phrase, params object[] with) => string.Format(CultureInfo.InvariantCulture, _phrases[phrase], with);

    public bool Has(string phrase) => _phrases.ContainsKey(phrase);

    static readonly HashSet<string> Needed = new(StringComparer.Ordinal)
    {
        "gift.flat", "gift.increased", "gift.reduced", "gift.more", "gift.less", "gift.scoped", "gift.troop", "source.elite",
        "number.health", "number.armour", "number.move", "number.speed", "number.mains", "number.pincer", "number.troop", "number.bodies", "number.damage", "number.range", "number.radius",
        "number.push", "number.chains", "number.cooldown", "number.status", "number.impact", "number.tags", "number.ward", "number.heal",
        "change.none", "change.locked", "change.open",
        "fact.strike", "fact.strike.value", "fact.special", "fact.carries", "fact.nodes", "fact.about", "fact.speed", "fact.armour", "fact.move",
        "note.pincer", "note.momentum", "note.parting-blow", "note.impact", "note.frozen",
        "camp.points", "camp.nodes", "camp.won", "camp.lost", "camp.level", "camp.fabled", "camp.board", "late.name", "tree.centre", "attribute.each",
    };
}
