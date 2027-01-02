using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>The rules of this game on the actor platform: one hub, fed by every part, read by battle and screens alike.</summary>
public sealed class RpgRules
{
    readonly ActorHub<Subject> _hub;

    public RpgRules(RpgContent content)
    {
        Content = content;
        var (t, parts) = (content.Tuning, content.Parts);
        var channels = content.Vocabulary.All.Select(c => new Channel(c.Id, t.Base.GetValueOrDefault(c.Id, c.Base), c.Least)).Concat(content.Attributes.All.Select(a => new Channel(a.Id)));
        var contributors = parts.Select(p => p.Contributor(content, s => _hub!.Resolve(s))).OfType<IContributor<Subject>>().ToArray();
        // What the pack cannot do without must be among them, or the hub refuses to start.
        var rules = new ActorRules(t.Needs.Union(contributors.Select(c => c.Id)), channels, content.Attributes.All.Select(a => a.Id), parts.SelectMany(p => p.PerPoint(content)));
        _hub = new ActorHub<Subject>(rules, contributors);
    }

    public RpgContent Content { get; }

    /// <summary>The only way to numbers, for battle, sheet, preview and enemy minds.</summary>
    public Stats Stats(Subject subject) => new(Content, _hub.Resolve(subject, Math.Max(1, subject.Build.Bodies)));

    public Stats Stats(Build build) => Stats(Subject.AtCamp(build));

    /// <summary>The numbers as they would be if these systems gave nothing.</summary>
    public Stats StatsWithout(Build build, params string[] systems) => new(Content, _hub.Resolve(Subject.AtCamp(build), Math.Max(1, build.Bodies), systems));
}
