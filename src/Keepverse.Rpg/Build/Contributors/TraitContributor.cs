using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What one actor has and its kind has not.</summary>
internal sealed class TraitContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public TraitContributor(RpgContent content) => _content = content;
    public string Id => "traits";

    public Contributed From(Subject s) => Contributed.Of(
        s.Build.Traits.SelectMany(id => _content.Traits[id].Gifts.Select(g => g.From(id, _content.Tuning))), "it has no trait");
}
