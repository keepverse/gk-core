using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What the body itself brings, the same for anyone of its species: health, speed, the blow it is born with
/// and its traits.</summary>
internal sealed class BodyContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public BodyContributor(RpgContent content) => _content = content;
    public string Id => "body";

    public Contributed From(Subject s)
    {
        var (b, t) = (s.Build, _content.Tuning);
        var species = _content.Species[b.Species];
        var growth = t.Scaling[species.Growth ?? b.Side.ToString().ToLowerInvariant()];
        var gifts = new List<Contribution>
        {
            Flat("hp", species.Hp * t.Curve(growth.Hp, b.Level)), Flat("armour", species.Armour * t.Curve(growth.Armour, b.Level)),
            Flat("move", species.Move), Flat("speed", species.Speed), Flat("bodies", b.Bodies),
        };
        // A weapon in hand takes the place of the blow it was born with.
        if (species.Blow is { } blow && (b.Elite || _content.WeaponOf(b.Gear) is null))
        {
            gifts.Add(Flat("power", blow.Power * t.Curve(growth.Power, b.Level)));
            gifts.Add(Flat("range", blow.Range, "Strike"));
            gifts.AddRange(blow.Tags.Prepend(blow.Range == 1 ? "Melee" : "Ranged").Select(tag => Flat(Words.GainsPrefix + tag, 1, "Strike")));
        }
        gifts.AddRange(species.Gifts.Select(g => g.From(species.Id, t)));
        if (b.Elite) gifts.AddRange(t.EliteGifts.Select(g => g.From(RuleSource.Elite, t)));
        return Contributed.Of(gifts, "this body gives nothing");

        Contribution Flat(string channel, decimal amount, params string[] scope) =>
            new(species.Id, new Gift.Number(channel, Op.Flat, (double)amount, TagSet.Of(scope)), Need.None);
    }
}
