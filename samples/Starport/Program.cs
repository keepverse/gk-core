// A trading game where the actor is a cargo ship. Three systems shape it; two readers use it.
// Run: dotnet run --project samples/Starport
using Keepverse.Actor;
using static Keepverse.Actor.Gift;

var rules = new ActorRules(
    contributors: new[] { "hull", "crew", "cargo" },
    channels: new[] { new Channel("speed", Min: 1), new Channel("profit"), new Channel("navigation") },
    scores: new[] { "navigation" },
    perPoint: new[] { new PerPoint("navigation", "speed", Op.Increased, 5, TagSet.Any) });
var hub = new ActorHub<Ship>(rules, new IContributor<Ship>[] { new Hull(), new Crew(), new Cargo() });

foreach (var (ship, count) in new[] { (new Ship("barge", 1, "ice"), 1L), (new Ship("clipper", 4, "ice"), 1L), (new Ship("barge", 1, "silk"), 12L) })
{
    var it = hub.Resolve(ship, count);
    Dock(it, ship);
    Race(it);
}

static void Dock(ResolvedActor ship, Ship who)
{
    Console.WriteLine($"{ship.Count} x {who.Hull} carrying {who.Load}");
    foreach (var why in ship.Explain("speed", TagSet.Any)) Console.WriteLine($"  speed: {why.Gives} from {why.Source}");
    foreach (var shut in ship.Locked) Console.WriteLine($"  locked: {shut.Source} needs {shut.Needs}");
}

static void Race(ResolvedActor ship) =>
    Console.WriteLine($"  speed {ship.Number("speed"):0.#}, profit per cold run {ship.Count * ship.Number("profit", TagSet.Of("cold", "run"), start: 10):0.#}, can: {string.Join(", ", ship.Actions.DefaultIfEmpty("nothing special"))}");

sealed record Ship(string Hull, int Navigator, string Load);

sealed class Hull : IContributor<Ship>
{
    public string Id => "hull";
    public Contributed From(Ship s) => Contributed.Of(new[]
    {
        new Contribution($"hull:{s.Hull}", new Number("speed", Op.Flat, s.Hull == "clipper" ? 30 : 12, TagSet.Any), Need.None),
        new Contribution($"hull:{s.Hull}", new Gift.Action("outrun pirates"), Need.Of("navigation", 3)),
    }, "no hull");
}

sealed class Crew : IContributor<Ship>
{
    public string Id => "crew";
    public Contributed From(Ship s) => s.Navigator == 0 ? Contributed.Nothing("nobody aboard")
        : Contributed.Of(new[] { new Contribution("crew:navigator", new Number("navigation", Op.Flat, s.Navigator, TagSet.Any), Need.None) }, "nobody aboard");
}

sealed class Cargo : IContributor<Ship>
{
    public string Id => "cargo";
    public Contributed From(Ship s) => s.Load == "ice"
        ? Contributed.Of(new[] { new Contribution("cargo:ice", new Number("profit", Op.More, 80, TagSet.Of("cold")), Need.None) }, "empty hold")
        : Contributed.Nothing($"{s.Load} pays the same everywhere");
}
