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

    /// <summary>What one body needs in a day, in hundredths of a ration.</summary>
    public const string Eats = "eats", Drinks = "drinks";
    /// <summary>What a whole day's march takes out of one body.</summary>
    public const string Tires = "tires";

    public string Id => Name;
    public IReadOnlyList<string> Files => new[] { Name };
    public Vocabulary Words { get; } = new(new ChannelWord[] { new(Load, 0, "load", true), new(Slots, 0, "slots", true), new(Heft, 0, "goods weight", true), new(Fits, 0, "goods in a slot", true),
        new(Eats, 0, "food a day, in % of a ration", true, Larder.Ration), new(Drinks, 0, "water a day, in % of a ration", true, Larder.Ration), new(Tires, 0, "stamina for a day's march") },
        tags: new[] { "Liquid", "Dense", "Long", "Fresh", "Fine", "Grass" });

    BandTuning? _tuning;
    public BandTuning Tuning => _tuning ?? throw new InvalidOperationException("band.json was not read");

    public void Read(string file, Node root, RpgContent content) => _tuning = BandTuning.Read(root, content);

    /// <summary>What a full back costs on the road comes from how full it is, so whatever decides that decides how soon somebody tires.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> Tends => new Dictionary<string, IReadOnlyList<string>> { [Tuning.Food.Pool] = new[] { Eats }, [Tuning.Water.Pool] = new[] { Drinks, Tires, Load, Slots, Heft, Fits } };

    public object? Knows(RpgRules rules, RunState run, string who) => BandState.Of(run)?.Backs.GetValueOrDefault(who);

    public Word? WordOf(string id) => _tuning?.Levels.Find(id) is { } level ? new Word(level.Name, level.Text) : null;

    /// <summary>Its level when that costs anything, and every good on its back.</summary>
    public IEnumerable<Fact> Tells(RpgContent content, Kept known)
    {
        if (known.Of<Burden>(Name) is not { } burden) yield break;
        if (Tuning.Levels[burden.Level] is { Gifts.Count: > 0 } level) yield return new(level.Name, level.Text, level.Id);
        foreach (var fact in Lies(content, known)) yield return fact;
    }

    public IEnumerable<Fact> Lies(RpgContent content, Kept known)
    {
        if (known.Of<Burden>(Name) is not { } burden) yield break;
        foreach (var (id, n) in burden.Pack)
            if (content.Goods.Find(id) is { } good) yield return new(good.Called(n), FormattableString.Invariant($"{n}"), good.Id);
        if (burden.Pack.Keys.Count(id => !content.Goods.Has(id)) is > 0 and var gear) yield return new("Spare gear", FormattableString.Invariant($"{gear}"), "gear");
    }

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver(this);

    sealed class Giver : IContributor<Subject>
    {
        readonly BandPart _part;
        public Giver(BandPart part) => _part = part;
        public string Id => Name;
        public Contributed From(Subject s) => s.Build.Known.Of<Burden>(Name) is not { } burden ? Contributed.Nothing("it carries nothing") : s.Down ? Contributed.Nothing("its pack lies on the ground")
            : Contributed.Of((burden.Share > 0 ? new[] { new Contribution(burden.Level, new Gift.Number("pack", Op.Flat, burden.Share, TagSet.Any), Need.None) } : Array.Empty<Contribution>()).Concat(_part.Tuning.Levels[burden.Level].Gifts), "it carries nothing");
    }
}
