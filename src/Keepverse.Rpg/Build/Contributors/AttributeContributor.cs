using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>The scores. What a point is worth is a rule of the hub, built from the same records.</summary>
internal sealed class AttributeContributor : IContributor<Subject>
{
    public string Id => "attributes";

    public Contributed From(Subject s) => Contributed.Of(s.Build.Scores.OrderBy(x => x.Key, StringComparer.Ordinal)
        .Select(x => new Contribution(x.Key, new Gift.Number(x.Key, Op.Flat, x.Value, TagSet.Any), Need.None)), "it has no attributes");
}
