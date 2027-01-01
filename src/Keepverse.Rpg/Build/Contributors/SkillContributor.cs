using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed class SkillContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public SkillContributor(RpgContent content) => _content = content;
    public string Id => "skills";

    public Contributed From(Subject s)
    {
        // A unit is trained for its skills; only someone with attributes has to earn them.
        var earned = s.Build.Scores.Count > 0;
        return Contributed.Of(s.Build.Skills.Select(id => new Contribution(id, new Gift.Action(id), earned ? _content.Skills[id].Need : Need.None)), "it knows no skill");
    }
}
