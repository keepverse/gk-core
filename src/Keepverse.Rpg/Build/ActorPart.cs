using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>One system that shapes actors: the words it brings, what a point of a score does in it, and what it gives.
/// It is handed to <see cref="RpgContent.Load"/>; no list names it, except a pack that cannot do without it.</summary>
public interface IActorPart
{
    /// <summary>Also the id of its contributor.</summary>
    string Id { get; }

    Vocabulary Words => Vocabulary.None;

    /// <summary>Files of the pack that are its own, without ".json".</summary>
    IReadOnlyList<string> Files => Array.Empty<string>();

    /// <summary>One of them, once everything else is read.</summary>
    void Read(string file, Node root, RpgContent content) { }

    /// <summary>Kinds of steps of a blow it brings, by the word the pack uses for each.</summary>
    IReadOnlyDictionary<string, Func<Node, string, IBlowStep>> Steps => new Dictionary<string, Func<Node, string, IBlowStep>>();

    IEnumerable<PerPoint> PerPoint(RpgContent content) => Array.Empty<PerPoint>();

    /// <param name="resolve">Another actor's numbers, for a system that passes some on.</param>
    IContributor<Subject>? Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => null;

    /// <summary>What this system knows of one of the player's people. It is asked once when they set out or are looked at, and its
    /// contributor reads the answer from <see cref="Build.Known"/>, so a fight goes on with what was true at its start.</summary>
    /// <param name="who"><see cref="RunState.HeroId"/> or the id of a stack.</param>
    object? Knows(RpgRules rules, RunState run, string who) => null;

    /// <summary>Skills somebody has from this system.</summary>
    IReadOnlyList<string> Teaches(Build b) => Array.Empty<string>();

    /// <summary>The name and text of something only this system has, where it names it as a source.</summary>
    Word? WordOf(string id) => null;

    /// <summary>What a page says of someone because of what this system knows of them, on either side.</summary>
    IEnumerable<Fact> Tells(RpgContent content, Kept known) => Array.Empty<Fact>();

    /// <summary>What lies there when they put down or left behind what they bore.</summary>
    IEnumerable<Fact> Lies(RpgContent content, Kept known) => Array.Empty<Fact>();
}

/// <summary>The parts every game has.</summary>
internal static class ActorParts
{
    public static readonly IReadOnlyList<IActorPart> Core = new IActorPart[]
    {
        new Part((c, _) => new BodyContributor(c), "body") { Words = Words.Core },
        new Part((c, _) => new TraitContributor(c), "traits"),
        new Part((_, _) => new AttributeContributor(), "attributes") { Points = c => c.Attributes.All.SelectMany(a => a.PerPoint.Select(p => new PerPoint(a.Id, p.Channel, p.Op, p.Amount, p.For))) },
        new Part((c, _) => new GearContributor(c), "gear"), new Part((c, _) => new TreeContributor(c), "tree"), new Part((c, _) => new SkillContributor(c), "skills"),
        new Part((_, resolve) => new ManagerContributor(resolve), "manager"), new Part((c, _) => new BattleContributor(c), "battle") { Steps = BlowSteps.Core },
    };

    sealed record Part(Func<RpgContent, Func<Subject, ResolvedActor>, IContributor<Subject>> Make, string Id) : IActorPart
    {
        public Vocabulary Words { get; init; } = Vocabulary.None;
        public IReadOnlyDictionary<string, Func<Node, string, IBlowStep>> Steps { get; init; } = new Dictionary<string, Func<Node, string, IBlowStep>>();
        public Func<RpgContent, IEnumerable<PerPoint>> Points { get; init; } = _ => Array.Empty<PerPoint>();
        public IEnumerable<PerPoint> PerPoint(RpgContent content) => Points(content);
        public IContributor<Subject>? Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => Make(content, resolve);
    }
}
