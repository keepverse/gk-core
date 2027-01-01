using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed class GearContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public GearContributor(RpgContent content) => _content = content;
    public string Id => "gear";

    public Contributed From(Subject s) => Contributed.Of(s.Build.Gear.SelectMany(Of), "nothing is worn");

    internal IEnumerable<Contribution> Of(Item item)
    {
        var t = _content.Tuning;
        var tier = Math.Min(t.Drop.Tiers, 1 + (item.Level - 1) / t.Drop.LevelsPerTier);
        var affixes = item.Affixes.SelectMany(a => _content.Affixes[a].Gifts.Select(g => g.From(a, t, item.Level, tier)));
        var own = _content.Bases[item.Base].Gifts.Select(g => g.From(item.Base, t, item.Level));
        var fabled = item.Fabled is { } f ? _content.Fabled[f].Gifts.Select(g => g.From(f, t, item.Level)) : Array.Empty<Contribution>();
        return own.Concat(fabled).Concat(affixes);
    }
}
