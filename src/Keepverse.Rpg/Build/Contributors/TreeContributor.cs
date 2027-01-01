using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed class TreeContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public TreeContributor(RpgContent content) => _content = content;
    public string Id => "tree";

    public Contributed From(Subject s) => Contributed.Of(
        s.Build.Nodes.SelectMany(id => _content.Nodes[id].Gifts.Select(g => g.From(id, _content.Tuning, waiveNeed: s.Build.Elite))), "no node is open");
}
