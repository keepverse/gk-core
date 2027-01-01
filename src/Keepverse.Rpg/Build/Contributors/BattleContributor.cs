using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>What the battle does to an actor: statuses it carries and the contract's twists.</summary>
internal sealed class BattleContributor : IContributor<Subject>
{
    readonly RpgContent _content;
    public BattleContributor(RpgContent content) => _content = content;
    public string Id => "battle";

    public Contributed From(Subject s)
    {
        var statuses = s.Statuses.SelectMany(x => Enumerable.Repeat(_content.Statuses[x.Id], x.Stacks)).SelectMany(e => e.Gifts.Select(g => g.From(e.Id, _content.Tuning)));
        var twists = s.Twists.Select(id => _content.Twists[id]).Where(t => t.ToAll || s.Build.Side == Side.Enemy).SelectMany(t => t.Gifts.Select(g => g.From(t.Id, _content.Tuning)));
        return Contributed.Of(statuses.Concat(twists), "the battle changes nothing");
    }
}
