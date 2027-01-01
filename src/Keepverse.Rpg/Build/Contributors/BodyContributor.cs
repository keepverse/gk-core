using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What the body itself brings, the same for anyone of its species on any side: health, speed, the blow it is
/// born with and its gifts. It grows by level on the one curve there is, as gear does.</summary>
internal sealed class BodyContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public BodyContributor(RpgContent content) => _content = content;
    public string Id => "body";

    public Contributed From(Subject s)
    {
        var (b, t) = (s.Build, _content.Tuning);
        var species = _content.Species[b.Species];
        var grown = t.Curve(Tuning.LevelCurve, b.Level);
        var gifts = new List<Contribution>
        {
            Flat("hp", species.Hp * grown), Flat("armour", species.Armour * grown),
            Flat("move", species.Move), Flat("speed", species.Speed), Flat("bodies", b.Bodies),
        };
        // A weapon in hand takes the place of the blow it was born with.
        if (_content.WeaponOf(b.Gear) is null)
        {
            var blow = species.Blow;
            gifts.Add(Flat("power", blow.Power * grown));
            gifts.Add(Flat("range", blow.Range, "Strike"));
            gifts.AddRange(blow.Tags.Prepend(blow.Range == 1 ? "Melee" : "Ranged").Select(tag => Flat(Words.GainsPrefix + tag, 1, "Strike")));
        }
        gifts.AddRange(species.Gifts.Select(g => g.From(species.Id, t)));
        return Contributed.Of(gifts, "this body gives nothing");

        Contribution Flat(string channel, decimal amount, params string[] scope) =>
            new(species.Id, new Gift.Number(channel, Op.Flat, (double)amount, TagSet.Of(scope)), Need.None);
    }
}
