using Keepverse.Actor;
using Keepverse.Rpg;

namespace Keepverse.Legion;

/// <summary>Leadership as numbers of an actor, and the control it buys. Every attribute of the pack gives leadership by what
/// it is worth; what else a point does is nobody's business here.</summary>
public sealed class LegionPart : IActorPart
{
    public const string Name = "legion";
    public const string Leadership = "leadership.";

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    public Vocabulary Words => new(Array.Empty<ChannelWord>(), perScore: new[] { new ChannelWord(Leadership, 0, "leadership") });

    LegionTuning? _tuning;
    public LegionTuning Tuning => _tuning ?? throw new InvalidOperationException("legion.json was not read");

    public void Read(string file, Node root, RpgContent content)
    {
        _tuning = LegionTuning.Read(root);
        if (content.Tuning.Starts.Stacks.Count < Tuning.Stacks) throw root.Wrong($"{Tuning.Stacks} stacks can march, but tuning.json has places for {content.Tuning.Starts.Stacks.Count}");
    }

    public IEnumerable<PerPoint> PerPoint(RpgContent content) => content.Attributes.All.Select(a => new PerPoint(a.Id, Leadership + a.Id, Op.Flat, Tuning.PerPoint, TagSet.Any));

    public object? Knows(RpgRules rules, RunState run, string who) => run.Find(who) is not null ? null : Led(rules, run, null).Stacks.GetValueOrDefault(who);

    /// <summary>How each stack of a legion is led, and what its leaders have left.</summary>
    /// <param name="legion">None for the one that marches with the hero.</param>
    public Standing Led(RpgRules rules, RunState run, string? legion)
    {
        var stacks = run.Stacks.Where(s => s.Legion == legion).ToArray();
        // The hero leads whoever nobody else does, and helps out the others; a legion that was split off has only its free bodies.
        var leaders = legion is null ? run.People.Where(p => p.Legion is null)
            .Select(p => new Leader(p.Id, LeadershipOf(rules, run, p), stacks.Where(s => (s.Leader ?? RunState.HeroId) == p.Id).Select(s => s.Id).ToArray(), Helps: p.Id == RunState.HeroId))
            .OrderBy(l => l.Helps).ToArray() : Array.Empty<Leader>();
        return Leading.Of(stacks.Select(s => Tuning.Led(rules.Content, s)).ToArray(), leaders, Tuning.Free, Tuning.Unrest);
    }

    public IReadOnlyDictionary<string, decimal> LeadershipOf(RpgRules rules, RunState run, Person p)
    {
        var someone = rules.Stats(run.BuildOf(rules, p)).Actor;
        return rules.Content.Attributes.All.ToDictionary(a => a.Id, a => (decimal)someone.Number(Leadership + a.Id), StringComparer.Ordinal);
    }

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver();

    sealed class Giver : IContributor<Subject>
    {
        public string Id => Name;
        public Contributed From(Subject s)
        {
            if (s.Build.Known.Of<Share>(Name) is not { Control: < 100 } share) return Contributed.Nothing("the whole legion is led");
            Contribution Less(string why, decimal percent) => new(why, new Gift.Number("control", Op.More, -(double)percent, TagSet.Any), Need.None);
            return Contributed.Of(new[] { Less("unled", 100 - share.Led), Less("unrest", share.Unrest) }.Where(c => ((Gift.Number)c.Gives).Amount != 0), "");
        }
    }
}
