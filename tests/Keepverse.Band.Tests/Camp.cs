using System.Text.Json;
using System.Text.Json.Nodes;
using Keepverse.Legion;
using Keepverse.Rpg;
using Keepverse.Rpg.Tests;
using Xunit;

namespace Keepverse.Band.Tests;

/// <summary>A game on the tiny pack with the band in it. Every body holds 10 in 4 slots; an archer holds twice as many liquids at
/// half their weight, a bird flies, a walker hits by the distance it ran.</summary>
sealed class Camp
{
    public static readonly Camp Small = new();

    public BandPart Part { get; } = new();
    public Game Game { get; }
    public RpgRules Rules => Game.Rules;
    public RpgContent Content => Rules.Content;
    /// <summary>What the game hands to its parts.</summary>
    public GameTable Table { get; private set; } = null!;

    /// <param name="change">Changes the pack's records before they are read.</param>
    /// <param name="last">The band's part hears of everything after the legion's, or before it.</param>
    /// <param name="land">A land to walk out into.</param>
    public Camp(Action<string, JsonNode>? change = null, bool last = true, Func<GameTable, IGamePart>? land = null)
    {
        var legion = new LegionPart();
        var content = RpgContent.Parse(Files(change), legion, Part);
        Func<GameTable, IGamePart> legions = t => new LegionGamePart(legion, t), band = t => new BandGamePart(Part, Table = t), roads = t => new RoadPart(Part, t);
        Game = new(content, () => 1, (last ? new[] { legions, band, roads } : new[] { band, legions, roads }).Concat(land is null ? Array.Empty<Func<GameTable, IGamePart>>() : new[] { land }).ToArray());
    }

    static Dictionary<string, string> Files(Action<string, JsonNode>? change) => RpgContent.Files.Append("legion").Append("band").ToDictionary(f => f, f =>
    {
        var json = JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixture", f + ".json")))!;
        if (f == "tuning") (json["base"]!["load"], json["base"]!["slots"]) = (10, 4);
        if (f == "species")
        {
            Of(json, "foe.archer")["gifts"] = JsonNode.Parse("""[{"number": "heft", "op": "more", "amount": -50, "for": ["Liquid"]}, {"number": "fits", "op": "increased", "amount": 100, "for": ["Liquid"]}]""");
            Of(json, "foe.walker")["gifts"] = JsonNode.Parse("""[{"number": "momentum", "op": "flat", "amount": 15}]""");
        }
        change?.Invoke(f, json);
        return json.ToJsonString();
    });

    public static JsonNode Of(JsonNode list, string id) => list.AsArray().First(x => x!["id"]!.GetValue<string>() == id)!;

    public static string Refusal(Action<string, JsonNode> change) => Assert.Throws<ContentException>(() => new Camp(change)).Message;

    /// <summary>A run at rest with a board, put right.</summary>
    public RunState Start(ulong seed, params (string Species, int Bodies)[] stacks)
    {
        var club = new Item("club", "item.club", Rarity.Plain, 1, Array.Empty<string>());
        var run = stacks.Aggregate(new RunState
        {
            Seed = seed, People = new[] { new Person(RunState.HeroId, "H", "kin.plain") { Scores = new Dictionary<string, int> { ["red"] = 2, ["blue"] = 1 }, Worn = new[] { club } } }, Spoils = new Spoils(new[] { club with { Id = "spare", Base = "item.coin" } }),
        }, (at, s) => at.WithStack(s.Species, s.Bodies));
        return Tidied(Send(run, "drop.take", new { item = "spare" }) with { Bag = Array.Empty<Item>() });
    }

    public static JsonElement Give(object o) => JsonSerializer.SerializeToElement(o, Game.Json);

    /// <summary>The run after a command and a save, which must be the run itself.</summary>
    public RunState Send(RunState run, string command, object? give = null)
    {
        var reply = Game.Send(run, command, Give(give ?? new { }));
        Assert.Null(reply.Refusal);
        var opened = Game.Load(Game.Save(reply.Run!));
        Assert.Equal(Game.Save(reply.Run!), Game.Save(opened));
        return opened;
    }

    public string No(RunState run, string command, object? give = null) => Game.Send(run, command, Give(give ?? new { })).Refusal ?? "it was done";

    public RunState With(RunState run, params (string Good, int N)[] goods) => Tidied(run with { Goods = goods.ToDictionary(g => g.Good, g => g.N) });
    public RunState Tidied(RunState run) => Game.Load(Game.Save(run));

    public BurdenView Burden(RunState run) => (BurdenView)Game.Read(run, "burden").Value!;
    public HaulsView Hauls(RunState run) => (HaulsView)Game.Read(run, "hauls").Value!;
    public MarketView Market(RunState run) => (MarketView)Game.Read(run, "market").Value!;
    /// <summary>So many fights later, with the peddler in camp when it is time. Nobody fought them.</summary>
    public RunState Later(RunState run, int fights) => Tidied((State(run) with { Fights = State(run).Fights + fights }).In(run));

    public static BandState State(RunState run) => BandState.Of(run)!;
    public static int On(RunState run, string back, string ware) => State(run).Backs[back].Pack.GetValueOrDefault(ware);
    public static int Lying(RunState run, string ware) => State(run).Ground.Where(h => h.Id == ware).Sum(h => h.N);

    /// <summary>Takes the first contract, plays it until it is over or until <paramref name="enough"/>, and walks off the field.</summary>
    public RunState Fight(RunState run, Func<BattleState, bool>? enough = null)
    {
        run = Send(run, "contract.take", new { contract = run.Offers[0].Id });
        while (run.Live!.Outcome == Outcome.None && enough?.Invoke(run.Live) != true) run = Game.Send(run, "battle.act", Give(Greedy.Choose(run.Live))).Run!;
        return Send(run, "battle.leave");
    }

    /// <summary>Takes the reward, so that the next contracts are on the board.</summary>
    public RunState Pick(RunState run) => run.Spoils is { } spoils ? Send(run, "drop.take", new { item = spoils.Items[0].Id }) : run;
}
