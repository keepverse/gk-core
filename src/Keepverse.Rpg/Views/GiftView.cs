using System.Globalization;
using Keepverse.Actor;

namespace Keepverse.Rpg;

public sealed record NeedView(string Score, int Minimum, bool Met);

/// <summary>One gift in words: who gives it, what it does, what it needs.</summary>
/// <param name="From">The id of the record that gives it.</param>
public sealed record GiftView(string From, string Source, string Text, string Op, IReadOnlyList<string> Tags, IReadOnlyList<NeedView> Needs);

internal static class GiftText
{
    /// <summary>A need with attribute ids, for a screen that draws it.</summary>
    public static IReadOnlyList<NeedView> Needs(RpgContent c, Need need, IReadOnlyDictionary<string, int> scores) => c.Attributes.All.Where(a => need.Scores.ContainsKey(a.Id))
        .Select(a => new NeedView(a.Id, (int)need.Scores[a.Id], scores.GetValueOrDefault(a.Id) >= need.Scores[a.Id])).ToArray();

    public static GiftView Of(RpgContent c, Contribution gift, IReadOnlyDictionary<string, int>? scores = null)
    {
        var (op, tags) = gift.Gives switch
        {
            Gift.Number n when n.Channel.StartsWith(Words.GainsPrefix, StringComparison.Ordinal) => ("tag", n.For.Tags),
            Gift.Number n => (n.Op.ToString().ToLowerInvariant(), n.For.Tags),
            Gift.Trigger t => ("trigger", t.For.Tags),
            Gift.Action => ("action", Array.Empty<string>()),
            _ => ("tag", Array.Empty<string>()),
        };
        var needs = c.Attributes.All.Where(a => gift.Needs.Scores.ContainsKey(a.Id))
            .Select(a => new NeedView(a.Name, (int)gift.Needs.Scores[a.Id], (scores?.GetValueOrDefault(a.Id) ?? 0) >= gift.Needs.Scores[a.Id])).ToArray();
        return new GiftView(gift.Source, c.NameOf(gift.Source), TextOf(c, gift), op, tags, needs);
    }

    /// <summary>A number says itself; anything else is what its record says it does.</summary>
    static string TextOf(RpgContent c, Contribution gift) => gift.Gives is Gift.Number n && !n.Channel.StartsWith(Words.GainsPrefix, StringComparison.Ordinal)
        ? NumberText(c, n.Channel, n.Op, n.Amount, n.For) : c.TextOf(gift.Source) is { Length: > 0 } text ? text : c.NameOf(gift.Source);

    public static string NumberText(RpgContent c, string channel, Op op, double amount, TagSet scope)
    {
        if (c.Attributes.Find(channel) is { } score) return c.Words.Say("gift.flat", Signed(amount), score.Name);
        var name = c.Words.Channel(channel);
        if (!scope.Equals(TagSet.Any)) name = c.Words.Say("gift.scoped", string.Join(" ", scope.Tags), name);
        var size = Plain(Math.Abs(amount));
        return op switch
        {
            Op.Flat => c.Words.Say("gift.flat", Signed(amount), name).Replace(" %", "%", StringComparison.Ordinal),
            Op.Increased => c.Words.Say(amount < 0 ? "gift.reduced" : "gift.increased", size, name),
            _ => c.Words.Say(amount < 0 ? "gift.less" : "gift.more", size, name),
        };
    }

    static string Signed(double v) => (v < 0 ? "-" : "+") + Plain(Math.Abs(v));

    public static string Plain(double v) => Math.Round((decimal)v, 1, MidpointRounding.AwayFromZero).ToString("0.#", CultureInfo.InvariantCulture);
}
