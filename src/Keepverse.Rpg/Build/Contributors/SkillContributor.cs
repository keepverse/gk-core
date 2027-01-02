using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What an actor can do: freely what its species is born with and what everybody can, and what it learns once its scores allow.</summary>
internal sealed class SkillContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public SkillContributor(RpgContent content) => _content = content;
    public string Id => "skills";

    public Contributed From(Subject s)
    {
        var born = _content.Species[s.Build.Species].Skills;
        return Contributed.Of(born.Select(id => (id, Need.None)).Concat(s.Build.Learns.Except(born).Select(id => (id, _content.Skills[id].Need)))
            .Concat(_content.Everybody.Except(born).Except(s.Build.Learns).Select(id => (id, Need.None)))
            .Select(x => new Contribution(x.Item1, new Gift.Action(x.Item1), x.Item2)), "it knows no skill");
    }
}
