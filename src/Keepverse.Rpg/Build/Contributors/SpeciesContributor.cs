using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed class SpeciesContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public SpeciesContributor(RpgContent content) => _content = content;
    public string Id => "species";

    public Contributed From(Subject s) => _content.Species.Find(s.Build.Body) is { } species
        ? Contributed.Of(species.Gifts.Select(g => g.From(species.Id, _content.Tuning)), "the species gives nothing")
        : Contributed.Nothing("a unit has no species");
}
