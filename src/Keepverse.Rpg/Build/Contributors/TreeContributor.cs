using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed class TreeContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public TreeContributor(RpgContent content) => _content = content;
    public string Id => "tree";

    /// <summary>An elite that mirrors a hero has the nodes, but not what a node holds back for a master of its arm.</summary>
    public Contributed From(Subject s) => Contributed.Of(
        s.Build.Nodes.SelectMany(id => _content.Nodes[id].Gifts.Where(g => !(s.Build.Elite && g.Gated)).Select(g => g.From(id, _content.Tuning))), "no node is open");
}
