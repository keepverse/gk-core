using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What the body itself brings: health, power, speed and the traits of a unit.</summary>
internal sealed class BodyContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public BodyContributor(RpgContent content) => _content = content;
    public string Id => "body";

    public Contributed From(Subject s)
    {
        var (b, t) = (s.Build, _content.Tuning);
        if (_content.Units.Find(b.Body) is not { } u)
            return Contributed.Of(t.HeroGifts.Select(g => g.From(_content.Species[b.Body].Id, t, b.Level)), "this body gives nothing");

        var curves = t.Scaling[b.Side];
        var gifts = new List<Contribution>
        {
            Flat("hp", u.Hp * t.Curve(curves.Hp, b.Level)), Flat("power", u.Power * t.Curve(curves.Power, b.Level)), Flat("armour", u.Armour * t.Curve(curves.Armour, b.Level)),
            Flat("move", u.Move), Flat("speed", u.Speed), Flat("bodies", b.Bodies), Flat("range", u.Range, "Strike"), Flat(Words.GainsPrefix + (u.Melee ? "Melee" : "Ranged"), 1, "Strike"),
        };
        gifts.AddRange(u.Strike.Select(tag => Flat(Words.GainsPrefix + tag, 1, "Strike")));
        gifts.AddRange(u.Gifts.Select(g => g.From(u.Id, t)));
        if (b.Captain is not null) gifts.AddRange(t.TroopGifts.Select(g => g.From(u.Id, t)));
        if (b.Elite) gifts.AddRange(t.EliteGifts.Select(g => g.From(RuleSource.Elite, t)));
        return Contributed.Of(gifts, "this body gives nothing");

        Contribution Flat(string channel, decimal amount, params string[] scope) =>
            new(u.Id, new Gift.Number(channel, Op.Flat, (double)amount, TagSet.Of(scope)), Need.None);
    }
}
