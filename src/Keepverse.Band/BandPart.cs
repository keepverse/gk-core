using Keepverse.Actor;
using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>Carrying as numbers of an actor, and what a full back costs it. How much one holds comes from the hub like any other
/// number; how full that makes it is known from the run, and this part turns only that into gifts.</summary>
public sealed class BandPart : IActorPart
{
    public const string Name = "band";

    /// <summary>What one body holds, in weight and in slots.</summary>
    public const string Load = "load", Slots = "slots";
    /// <summary>What a good weighs on this back and how many of it go into a slot, scoped by the good's tags and started from its own number.</summary>
    public const string Heft = "heft", Fits = "fits";
    /// <summary>What it is that cannot leave the ground. The fight does not heed it yet.</summary>
    public const string Grounded = "Grounded";

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    public Vocabulary Words { get; } = new(new ChannelWord[] { new(Load, 0, "load", true), new(Slots, 0, "slots", true), new(Heft, 0, "goods weight", true), new(Fits, 0, "goods in a slot", true) },
        tags: new[] { "Liquid", "Dense", "Long", "Fresh", "Fine" }, actorTags: new[] { Grounded });

    BandTuning? _tuning;
    public BandTuning Tuning => _tuning ?? throw new InvalidOperationException("band.json was not read");

    public void Read(string file, Node root, RpgContent content) => _tuning = BandTuning.Read(root, content);

    public object? Knows(RpgRules rules, RunState run, string who) => BandState.Of(run)?.Backs.GetValueOrDefault(who);

    public Word? WordOf(string id) => _tuning?.Levels.Find(id) is { } level ? new Word(level.Name, level.Text) : null;

    /// <summary>Its level when that costs anything, and every good on its back.</summary>
    public IEnumerable<Fact> Tells(RpgContent content, Kept known)
    {
        if (known.Of<Burden>(Name) is not { } burden) yield break;
        if (Tuning.Levels[burden.Level] is { Gifts.Count: > 0 } level) yield return new(level.Name, level.Text, level.Id);
        foreach (var (id, n) in burden.Pack)
            if (content.Goods.Find(id) is { } good) yield return new(good.Name, FormattableString.Invariant($"{n}"), good.Id);
    }

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver(this);

    sealed class Giver : IContributor<Subject>
    {
        readonly BandPart _part;
        public Giver(BandPart part) => _part = part;
        public string Id => Name;
        public Contributed From(Subject s) => s.Build.Known.Of<Burden>(Name) is { } burden
            ? Contributed.Of(_part.Tuning.Levels[burden.Level].Gifts, "what it carries costs it nothing") : Contributed.Nothing("it carries nothing");
    }
}
