using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>The rules of this game on the actor platform: one hub, fed by every system, read by battle and
/// screens alike.</summary>
public sealed class RpgRules
{
    readonly ActorHub<Subject> _hub;

    public RpgRules(RpgContent content)
    {
        Content = content;
        var t = content.Tuning;
        var channels = Words.Channels.Select(id => new Channel(id, t.Base.GetValueOrDefault(id), Least(id)))
            .Concat(content.Attributes.All.Select(a => new Channel(a.Id)));
        var perPoint = content.Attributes.All.SelectMany(a => a.PerPoint.Select(p => new PerPoint(a.Id, p.Channel, p.Op, p.Amount, p.For)));
        var rules = new ActorRules(new[] { "body", "attributes", "species", "gear", "tree", "skills", "captain", "battle" },
            channels, content.Attributes.All.Select(a => a.Id), perPoint);
        _hub = new ActorHub<Subject>(rules, new IContributor<Subject>[]
        {
            new BodyContributor(content), new AttributeContributor(), new SpeciesContributor(content), new GearContributor(content),
            new TreeContributor(content), new SkillContributor(content), new CaptainContributor(s => _hub!.Resolve(s)), new BattleContributor(content),
        });
    }

    public RpgContent Content { get; }

    /// <summary>The only way to numbers, for battle, sheet, preview and enemy minds.</summary>
    public Stats Stats(Subject subject) => new(Content, _hub.Resolve(subject, Math.Max(1, subject.Build.Bodies)));

    public Stats Stats(Build build) => Stats(Subject.AtCamp(build));

    static double Least(string channel) => channel switch
    {
        "hp" or "cost" or "stacks" => 1,
        "taken" or "pushed" or "speed" => double.NegativeInfinity,
        _ => channel.StartsWith(Words.TroopPrefix, StringComparison.Ordinal) ? double.NegativeInfinity : 0,
    };
}
