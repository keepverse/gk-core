using Keepverse.Actor;
using Xunit;
using static Keepverse.Actor.Gift;

namespace Keepverse.Actor.Tests;

/// <summary>The platform on its own, in a setting no Keepverse game uses: starships.</summary>
public sealed class ActorHubTests
{
    sealed record Ship(string Hull, string? Refit = null, int Pilot = 0);

    sealed class From : IContributor<Ship>
    {
        readonly Func<Ship, IEnumerable<Contribution>> _gifts;
        public From(string id, Func<Ship, IEnumerable<Contribution>> gifts) => (Id, _gifts) = (id, gifts);
        public string Id { get; }
        public Contributed From_(Ship s) => Contributed.Of(_gifts(s), $"{Id}: empty bay");
        Contributed IContributor<Ship>.From(Ship s) => From_(s);
    }

    static readonly TagSet Beam = TagSet.Of("beam"), HeavyBeam = TagSet.Of("beam", "heavy");

    static ActorRules Rules(params string[] contributors) => new(contributors,
        new[] { new Channel("hull", 10, Min: 1), new Channel("damage"), new Channel("gunnery") },
        new[] { "gunnery" },
        new[] { new PerPoint("gunnery", "damage", Op.Increased, 10, Beam) });

    static readonly From Crew = new("crew", s => s.Pilot == 0 ? Array.Empty<Contribution>()
        : new[] { new Contribution("crew:pilot", new Number("gunnery", Op.Flat, s.Pilot, TagSet.Any), Need.None) });

    static readonly From Fittings = new("fittings", s => s.Refit is null ? Array.Empty<Contribution>() : new[]
    {
        new Contribution("refit:lens", new Number("damage", Op.More, 50, HeavyBeam), Need.Of("gunnery", 3)),
        new Contribution("refit:plates", new Number("hull", Op.Flat, 5, TagSet.Any), Need.None),
        new Contribution("refit:lance", new Gift.Action("lance"), Need.Of("gunnery", 3)),
    });

    static ActorHub<Ship> Hub() => new(Rules("crew", "fittings"), new[] { Crew, Fittings });

    [Fact]
    public void A_host_that_forgets_repeats_or_invents_a_system_cannot_start()
    {
        Assert.Contains("'fittings' is missing", Assert.Throws<ActorRuleException>(() => new ActorHub<Ship>(Rules("crew", "fittings"), new[] { Crew })).Message);
        Assert.Contains("given 2 times", Assert.Throws<ActorRuleException>(() => new ActorHub<Ship>(Rules("crew"), new[] { Crew, Crew })).Message);
        Assert.Contains("not in the rules", Assert.Throws<ActorRuleException>(() => new ActorHub<Ship>(Rules("crew"), new[] { Crew, Fittings })).Message);
    }

    [Fact]
    public void Gifts_fold_by_tag_and_scores_open_gates()
    {
        var green = Hub().Resolve(new Ship("dart", "lens", Pilot: 2));
        Assert.Equal(12, green.Number("damage", HeavyBeam, start: 10));
        Assert.Equal(15, green.Number("hull"));
        Assert.Empty(green.Actions);
        Assert.Equal(new[] { "refit:lens", "refit:lance" }, green.Locked.Select(c => c.Source));

        var ace = Hub().Resolve(new Ship("dart", "lens", Pilot: 3));
        Assert.Equal(10 * 1.3 * 1.5, ace.Number("damage", HeavyBeam, start: 10), 9);
        Assert.Equal(13, ace.Number("damage", Beam, start: 10), 9);
        Assert.Equal(10, ace.Number("damage", TagSet.Of("missile"), start: 10));
        Assert.Equal(new[] { "lance" }, ace.Actions);
        Assert.Equal(new[] { "refit:lens", "gunnery" }, ace.Explain("damage", HeavyBeam).Select(c => c.Source));
    }

    [Fact]
    public void Silence_is_always_explained_and_a_stack_is_the_same_actor()
    {
        var bare = Hub().Resolve(new Ship("dart"), count: 40);
        Assert.Equal("crew: empty bay", bare.Nothing["crew"]);
        Assert.Equal(40, bare.Count);
        Assert.Equal(Hub().Resolve(new Ship("dart")).Number("hull"), bare.Number("hull"));
    }

    [Fact]
    public void Content_mistakes_are_loud()
    {
        static ActorHub<Ship> With(Contribution c) => new(Rules("x"), new[] { new From("x", _ => new[] { c }) });
        var ship = new Ship("dart");
        Assert.Throws<ActorRuleException>(() => With(new("a", new Number("typo", Op.Flat, 1, TagSet.Any), Need.None)).Resolve(ship));
        Assert.Throws<ActorRuleException>(() => With(new("a", new Number("gunnery", Op.Flat, 1, TagSet.Any), Need.Of("gunnery", 1))).Resolve(ship));
        Assert.Throws<ActorRuleException>(() => With(new("a", new Number("hull", Op.Flat, 1, TagSet.Any), Need.Of("hull", 1))).Resolve(ship));
        Assert.Throws<ActorRuleException>(() => new Contribution(" ", new Tag("x"), Need.None));
        Assert.Throws<ActorRuleException>(() => Hub().Resolve(ship, count: 0));
    }

    [Fact]
    public void A_channel_family_covers_its_longer_names_and_a_refused_gift_stays_visible()
    {
        var rules = new ActorRules(new[] { "x" }, new Channel[] { new("ward.*", Base: 2, Max: 9), new("ward.fire") }, Array.Empty<string>(), Array.Empty<PerPoint>());
        var actor = new ActorHub<Ship>(rules, new[] { new From("x", _ => new Contribution[]
        {
            new("a", new Number("ward.acid", Op.Flat, 20, TagSet.Any), Need.None),
            new("b", new Refused("ward.sound", "ships hear nothing"), Need.None),
        }) }).Resolve(new Ship("dart"));

        Assert.Equal(new[] { 9.0, 2, 0 }, new[] { "ward.acid", "ward.sound", "ward.fire" }.Select(actor.Number));
        Assert.Equal("ships hear nothing", Assert.IsType<Refused>(actor.Applied[1].Gives).Because);
        Assert.Throws<ActorRuleException>(() => rules.Channel("wards"));
    }
}
