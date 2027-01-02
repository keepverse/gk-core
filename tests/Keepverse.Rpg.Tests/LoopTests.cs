using System.Text.Json;
using Xunit;
using Xunit.Abstractions;

namespace Keepverse.Rpg.Tests;

/// <summary>A player at the client's port: only pages, previews and commands, as JSON.</summary>
[Trait("Category", "ContentVerdict")]
public sealed class LoopTests
{
    readonly ITestOutputHelper _out;
    public LoopTests(ITestOutputHelper output) => _out = output;

    sealed class Player
    {
        public readonly Game Game = new(Pack.Content, () => 42);
        public RunState? Run;
        public string Log = "";

        public static JsonElement J(object? o) => JsonSerializer.SerializeToElement(o, Game.Json);

        public JsonElement Read(string page)
        {
            var a = Game.Read(Run, page);
            Assert.Null(a.Refusal);
            return J(a.Value);
        }

        public JsonElement Preview(string command, object? give)
        {
            var a = Game.Preview(Run, command, J(give));
            Assert.Null(a.Refusal);
            return J(a.Value);
        }

        public JsonElement Send(string command, object? give)
        {
            var r = Game.Send(Run, command, J(give));
            Assert.Null(r.Refusal);
            Run = r.Run;
            var result = J(r.Result);
            Log += result.GetRawText();
            return result;
        }

        public string Refused(string command, object? give)
        {
            var before = Run is null ? null : Game.Save(Run);
            var r = Game.Send(Run, command, J(give));
            Assert.NotNull(r.Refusal);
            Assert.Equal(before, r.Run is null ? null : Game.Save(r.Run));
            return r.Refusal!;
        }
    }

    static Player Play(int contracts, string preset, bool reload, Action<string>? say = null)
    {
        var p = new Player();
        var creation = p.Read("creation");
        var draft = creation.GetProperty("presets").EnumerateArray().Single(x => x.GetProperty("id").GetString() == "preset." + preset).GetProperty("draft").Deserialize<HeroDraft>(Game.Json)! with { Name = "Wren" };
        Assert.NotEqual(0, p.Preview("hero.create", draft).GetArrayLength());
        Assert.Equal("camp", p.Send("hero.create", draft).GetProperty("place").GetString());

        for (var i = 0; i < contracts; i++)
        {
            Spend(p);
            var board = p.Read("contracts").EnumerateArray().ToArray();
            Assert.Equal(3, board.Length);
            Announced(p, board);
            p.Send("contract.take", new { contract = board[i % 2].GetProperty("id").GetString() });
            while (p.Run!.Live!.Outcome == Outcome.None)
            {
                var command = Greedy.Choose(p.Run.Live);
                var preview = p.Preview("battle.act", command);
                var step = p.Send("battle.act", command);
                if (preview.GetProperty("sure").GetBoolean()) Assert.Equal(preview.GetProperty("intents").GetRawText(), step.GetProperty("view").GetProperty("intents").GetRawText());
                Explained(preview, step);
                if (reload) Reload(p);
            }
            var won = p.Run.Live.Outcome == Outcome.Won;
            Assert.Equal(won ? "drop" : "camp", p.Send("battle.leave", null).GetProperty("place").GetString());
            if (won)
            {
                var items = p.Read("drop").GetProperty("items").EnumerateArray().ToArray();
                if (p.Run.Won == 3) Assert.Contains(items, x => x.GetProperty("item").GetProperty("rarity").GetString() == "fabled");
                var id = items[i % items.Length].GetProperty("item").GetProperty("id").GetString();
                var changes = p.Preview("drop.take", new { item = id }).GetRawText();
                Assert.Equal(items[i % items.Length].GetProperty("changes").GetRawText(), changes);
                p.Send("drop.take", new { item = id });
                Assert.Equal(changes, p.Preview("gear.wear", new { item = id }).GetRawText());
                p.Send("gear.wear", new { item = id });
            }
            say?.Invoke($"{i + 1}: {board[i % 2].GetProperty("title").GetString()} C{board[i % 2].GetProperty("level")} {(won ? "won" : "lost")}, level {p.Run.Hero.Level(Pack.Content)}, {string.Join(" ", p.Run.Hero.Worn.Select(w => w.Fabled ?? w.Base))}, nodes {p.Run.Hero.Nodes.Count}");
            if (reload) Reload(p);
        }
        return p;
    }

    /// <summary>The board says what the promised item would change, names its grounds, and tells late stacks apart.</summary>
    static void Announced(Player p, JsonElement[] board)
    {
        foreach (var (offer, view) in p.Run!.Offers.Zip(board))
        {
            Assert.Equal(view.GetProperty("grounds").EnumerateArray().Select(g => g.GetString()), view.GetProperty("words").EnumerateObject().Select(w => w.Name));
            var late = view.GetProperty("foes").EnumerateArray().Where(f => f.GetProperty("late").ValueKind == JsonValueKind.Number).ToArray();
            Assert.Equal(offer.Fight.Late is null ? 0 : 1, late.Length);
            // Won now and worn, the promised item changes exactly what the board said.
            var won = p.Game.Preview(p.Run with { Offers = Array.Empty<Offer>(), Spoils = new Spoils(new[] { offer.Promised }) }, "drop.take", Player.J(new { item = offer.Promised.Id }));
            Assert.Equal(Player.J(won.Value).GetRawText(), view.GetProperty("changes").GetRawText());
        }
    }

    /// <summary>A screen finds words for every source and boost, and a preview holds what giving the command returned
    /// before an enemy acted, as far as that did not hang on chance.</summary>
    static void Explained(JsonElement preview, JsonElement step)
    {
        var (view, events) = (step.GetProperty("view"), step.GetProperty("events").EnumerateArray().ToArray());
        var words = view.GetProperty("words");
        foreach (var e in events)
        {
            Assert.True(words.TryGetProperty(e.GetProperty("source").GetString()!, out _), e.GetRawText());
            if (e.TryGetProperty("boosts", out var boosts))
                foreach (var b in boosts.EnumerateArray()) Assert.True(words.TryGetProperty(b.GetString()!, out _), e.GetRawText());
        }
        var mine = events.TakeWhile(e => e.GetProperty("type").GetString() != "Turn" || !e.GetProperty("actor").GetString()!.StartsWith("foe", StringComparison.Ordinal));
        if (preview.GetProperty("sure").GetBoolean()) Assert.Equal(mine.Select(e => e.GetRawText()), preview.GetProperty("events").EnumerateArray().Select(e => e.GetRawText()));
        Assert.Equal(JsonValueKind.String, view.GetProperty("actors")[0].GetProperty("weapon").ValueKind);
        Assert.True(view.GetProperty("contract").GetProperty("level").GetInt32() > 0);
    }

    static void Reload(Player p)
    {
        var save = p.Game.Save(p.Run!);
        var page = p.Run!.Battle is null ? "hero" : "battle";
        var before = p.Read(page).GetRawText();
        p.Run = p.Game.Load(save);
        Assert.Equal(save, p.Game.Save(p.Run));
        Assert.Equal(before, p.Read(page).GetRawText());
    }

    static void Spend(Player p)
    {
        while (p.Read("camp").GetProperty("hero").GetProperty("points").GetInt32() > 0)
        {
            var best = p.Run!.Hero.Scores.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
            Assert.NotEqual(0, p.Preview("attribute.raise", new { attribute = best }).GetArrayLength());
            p.Send("attribute.raise", new { attribute = best });
        }
        while (p.Read("tree") is var tree && tree.GetProperty("points").GetInt32() > 0)
        {
            var open = tree.GetProperty("nodes").EnumerateArray().Where(n => n.GetProperty("state").GetString() == "open").Select(n => n.GetProperty("id").GetString()!).ToArray();
            if (open.Length == 0) break;
            // A node that changes nothing for this hero previews as nothing; someone always helps.
            var useful = open.Where(id => p.Preview("tree.open", new { node = id }).GetArrayLength() > 0).ToArray();
            Assert.NotEmpty(useful);
            p.Send("tree.open", new { node = useful[0] });
        }
    }

    [Theory]
    [InlineData("ram")]
    [InlineData("kiln")]
    [InlineData("captain")]
    public void A_player_can_go_round_and_round(string preset)
    {
        var p = Play(10, preset, reload: false, _out.WriteLine);
        Assert.True(p.Run!.Won >= 5 && p.Run.Hero.Level(Pack.Content) >= 5, $"won {p.Run.Won}, level {p.Run.Hero.Level(Pack.Content)}");
    }

    [Fact]
    public void A_save_made_after_any_command_goes_on_as_if_never_closed()
    {
        var (straight, reloaded) = (Play(3, "kiln", reload: false), Play(3, "kiln", reload: true));
        Assert.Equal(straight.Log, reloaded.Log);
        Assert.Equal(straight.Game.Save(straight.Run!), reloaded.Game.Save(reloaded.Run!));
    }

    [Fact]
    public void What_is_not_allowed_is_refused_with_a_reason_and_changes_nothing()
    {
        var p = new Player();
        Assert.Equal("There is no hero yet.", p.Refused("contract.take", new { contract = "x" }));
        Assert.Contains("points", p.Refused("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Scores())));
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        Assert.Contains("no point", p.Refused("attribute.raise", new { attribute = "might" }));
        Assert.Contains("Boar Tusk", p.Refused("tree.open", new { node = "node.heavy-hands" }));
        Assert.Contains("next to it", p.Refused("tree.open", new { node = "node.ram-the-wall" }));
        Assert.Contains("cannot be read", p.Refused("gear.wear", new { }));
        p.Send("contract.take", new { contract = p.Run!.Offers[0].Id });
        Assert.Contains("battle first", p.Refused("gear.remove", new { slot = "Armour" }));
        Assert.Contains("off the field", p.Refused("battle.act", new { @do = "move", to = new { q = 9, r = 9 } }));
        Assert.Contains("Needs Precision 4", p.Refused("battle.act", new { @do = "skill", skill = "skill.rime-lance", at = new { q = 0, r = 0 } }));
        Assert.Equal("camp", p.Send("battle.leave", null).GetProperty("place").GetString());
        Assert.Equal(2, p.Run.Contract);
        var news = p.Read("camp").GetProperty("news");
        Assert.False(news.GetProperty("won").GetBoolean());
        Assert.Equal(p.Run.Hero.Xp, news.GetProperty("xp").GetInt32());
    }

    [Fact]
    public void A_fabled_item_speaks_in_one_sentence_and_skills_list_their_needs()
    {
        var p = new Player();
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        p.Run = p.Run! with { Bag = new[] { new Item("f", "base.drum", Rarity.Fabled, 1, new[] { "affix.stout" }, "unique.the-empty-banner") } };
        var hero = p.Read("hero");
        var item = hero.GetProperty("bag")[0];
        Assert.Equal("unique.the-empty-banner", item.GetProperty("fabled").GetString());
        Assert.Equal(new[] { "unique.the-empty-banner", "affix.stout" }, item.GetProperty("gifts").EnumerateArray().Select(g => g.GetProperty("from").GetString()));
        Assert.Equal(Pack.Content.Fabled["unique.the-empty-banner"].Text, item.GetProperty("gifts")[0].GetProperty("text").GetString());

        string Needs(JsonElement skills) => skills.EnumerateArray().Single(s => s.GetProperty("id").GetString() == "skill.cinder-sweep").GetProperty("missing").GetRawText();
        const string Sweep = """[{"score":"might","minimum":3,"met":true},{"score":"ferocity","minimum":3,"met":false}]""";
        Assert.Equal(Sweep, Needs(hero.GetProperty("skills")));
        var node = p.Read("tree").GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("id").GetString() == "node.tempered");
        Assert.Equal("""[{"score":"might","minimum":3,"met":true},{"score":"ferocity","minimum":3,"met":false}]""", node.GetProperty("missing").GetRawText());
        p.Send("contract.take", new { contract = p.Run.Offers[0].Id });
        while (p.Run!.Live!.Current!.Id != 0) p.Send("battle.act", new { @do = "end" });
        Assert.Equal(Sweep, Needs(p.Read("battle").GetProperty("choices").GetProperty("skills")));
    }

    [Fact]
    public void Points_come_back_at_camp_and_what_was_paid_for_is_never_paid_for_again()
    {
        var p = new Player();
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        var price = Pack.Content.Tuning.PointXp;
        p.Run = p.Run!.With(RunState.HeroId, x => x with { Xp = 10 * price, Worn = new[] { Pack.Item("base.hook-axe", 1, "affix.heavy-handed"), p.Run.Hero.Worn[1] } }) with { Goods = Pack.Plenty };
        p.Send("attribute.raise", new { attribute = "might", by = 2 });
        foreach (var node in new[] { "node.heavy-hands", "node.follow-through", "node.thick-blood" }) p.Send("tree.open", new { node });
        var left = p.Run.Goods;
        Assert.Equal(99 - 2 - 4, left["good.boar-tusk"]);
        Assert.Equal(JsonValueKind.Null, p.Preview("attribute.reset", null).ValueKind);

        var hero = p.Send("attribute.reset", null);
        Assert.All(p.Run!.Hero.Scores.Values, v => Assert.Equal(1, v));
        Assert.Equal(Pack.Content.Tuning.CreationPoints + 10, hero.GetProperty("hero").GetProperty("points").GetInt32());
        Assert.Equal(new[] { "node.heavy-hands", "node.thick-blood" }, p.Run.Hero.Nodes);
        Assert.Contains(hero.GetProperty("locked").EnumerateArray(), g => g.GetProperty("from").GetString() == "affix.heavy-handed");

        for (var i = 0; i < 11; i++) p.Send("attribute.raise", new { attribute = "might" });
        Assert.Equal(12, p.Run.Hero.Scores["might"]);
        p.Send("tree.open", new { node = "node.follow-through" });
        Assert.Equal(left, p.Run.Goods);
        Reload(p);
        p.Send("contract.take", new { contract = p.Run.Offers[0].Id });
        Assert.Contains("battle first", p.Refused("attribute.reset", null));
    }

    [Fact]
    public void A_build_is_put_on_by_name_at_the_price_of_doing_it_by_hand()
    {
        var p = new Player();
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        p.Run = p.Run! with { Goods = Pack.Plenty };
        p.Send("tree.open", new { node = "node.heavy-hands" });
        p.Send("build.keep", new { name = "ram" });
        var (kept, goods) = (p.Run!.Hero, p.Run.Goods);
        Assert.True(p.Read("builds")[0].GetProperty("worn").GetBoolean());
        Assert.Contains("No build", p.Refused("build.wear", new { name = "rum" }));

        // Somebody else for a while, without the axe.
        p.Send("attribute.reset", null);
        p.Send("attribute.raise", new { attribute = "ferocity", by = Pack.Content.Tuning.CreationPoints });
        p.Send("gear.remove", new { slot = "Weapon" });
        var price = Run.PriceOfAgain(Pack.Content, p.Run.Hero);
        Assert.Equal(price, p.Read("builds")[0].GetProperty("price").GetInt32());
        Assert.True(price > 0);
        Assert.Contains("soul", p.Refused("build.wear", new { name = "ram" }));
        p.Run = Purse.Gains(p.Run, price);
        p.Send("build.wear", new { name = "ram" });
        Assert.Equal(kept.Scores, p.Run.Hero.Scores);
        Assert.Equal(kept.Nodes, p.Run.Hero.Nodes);
        Assert.Equal(kept.Worn.Select(i => i.Id).Order(), p.Run.Hero.Worn.Select(i => i.Id).Order());
        Assert.Equal(goods, p.Run.Goods);
        Assert.Equal(0, Purse.Of(p.Run));
        Reload(p);
    }

    /// <summary>Before version 7 levels gave points, and for other attributes. What somebody had learned stays theirs.</summary>
    [Fact]
    public void A_save_from_before_the_twelve_keeps_what_was_learned_and_spends_it_anew()
    {
        var old = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Saves", "v5-battle.json")))!;
        (old["people"]![0]!["xp"], old["people"]![0]!["nodes"]) = (900, new System.Text.Json.Nodes.JsonArray("node.heavy-hands"));
        var run = Save.Read(Pack.Rules, old.ToJsonString());
        Assert.Equal((900, Pack.Content.Tuning.PointsAt(900)), (run.Hero.Xp, run.Hero.PointsLeft(Pack.Content)));
        Assert.Empty(run.Hero.Nodes);
        Assert.Equal(new[] { "node.heavy-hands" }, run.Hero.Paid);
        Assert.Equal(Save.Write(run), Save.Write(Save.Read(Pack.Rules, Save.Write(run))));
    }

    [Fact]
    public void A_node_out_of_reach_still_shows_what_it_would_do()
    {
        var p = new Player();
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        var tree = p.Read("tree");
        Assert.Equal(Pack.Content.Nodes.All.Count, tree.GetProperty("most").GetInt32());
        foreach (var node in Pack.Content.Nodes.All)
        {
            var changes = p.Preview("tree.open", new { node = node.Id });
            Assert.True(changes.ValueKind == JsonValueKind.Array, node.Id);
            Assert.All(changes.EnumerateArray(), c => Assert.NotEqual(c.GetProperty("before").GetRawText(), c.GetProperty("after").GetRawText()));
        }
        Assert.NotEqual(0, p.Preview("tree.open", new { node = "node.wide-weather" }).GetArrayLength());
        Assert.Empty(p.Run!.Hero.Nodes);
    }

    [Fact]
    public void A_battle_the_rules_no_longer_give_starts_again()
    {
        var p = new Player();
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        p.Send("contract.take", new { contract = p.Run!.Offers[0].Id });
        var start = p.Game.Save(p.Run!);
        p.Send("battle.act", new { @do = "end" });
        var log = p.Run!.Battle!;
        var old = p.Run with { Battle = log with { Commands = log.Commands.Append(BattleCommand.Move(new(9, 9))).Append(BattleCommand.End).ToArray() } };
        Assert.Equal(start, p.Game.Save(p.Game.Load(p.Game.Save(old))));
    }

    [Fact]
    public void A_battle_of_an_older_version_starts_again_though_every_order_still_stands()
    {
        var p = new Player();
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Ram));
        p.Send("contract.take", new { contract = p.Run!.Offers[0].Id });
        var start = p.Game.Save(p.Run!);
        for (var n = 0; n < 3; n++) p.Send("battle.act", new { @do = "auto" });
        var now = p.Game.Save(p.Run!);
        Assert.Equal(now, p.Game.Save(p.Game.Load(now)));
        var old = System.Text.Json.Nodes.JsonNode.Parse(now)!;
        Assert.Equal(3, old["battle"]!["commands"]!.AsArray().Count);
        old["version"] = RunState.CurrentVersion - 1;
        Assert.Equal(start, p.Game.Save(p.Game.Load(old.ToJsonString())));
    }

    [Fact]
    public void Boards_follow_the_rules_of_the_ladder_and_the_seed()
    {
        var c = Pack.Content;
        foreach (var level in new[] { 1, 5, 10 })
            for (var seed = 1UL; seed <= 150; seed++)
            {
                var run = GrownHero.Of("Ram", level).Run(seed);
                Assert.Equal(JsonSerializer.Serialize(run.Offers), JsonSerializer.Serialize(GrownHero.Of("Ram", level).Run(seed).Offers));
                foreach (var o in run.Offers)
                {
                    var units = o.Fight.Foes.Select(f => c.Species[f.Species]).ToArray();
                    Assert.Equal(o.Fight.Level < 3 ? 2 : o.Fight.Level < 8 ? 3 : 4, units.Length);
                    Assert.Contains(units, u => u.Melee);
                    Assert.True(units.Count(u => u.Foe!.Support) <= 1);
                    Assert.Equal(units.Length, units.Distinct().Count());
                    Assert.All(units, u => Assert.True(u.Foe!.From <= o.Fight.Level));
                    Assert.All(o.Fight.Foes, f => Assert.True(f.Bodies >= 1));
                    Assert.Equal(o.Fight.Foes.Count, o.Fight.Foes.Select(f => f.At).Distinct().Count());
                    Assert.Equal(o.Kind == "Safe" ? 0 : o.Kind == "Even" ? (o.Fight.Level >= 6 ? 1 : 0) : o.Fight.Level >= 9 ? 2 : o.Fight.Level >= 4 ? 1 : 0, o.Fight.Twists.Distinct().Count());
                    Assert.True(!o.Fight.Twists.Any(t => c.Twists[t].Mirror) || o.Fight.Foes[0].Elite);
                    if (o.Kind == "Bold" && o.Fight.Level >= 10) Assert.Contains(o.Fight.Twists, t => c.Twists[t].Mirror);
                    if (o.Kind == "Bold") Assert.True(o.Promised.Rarity >= Rarity.Wrought && (o.Fight.Level < 3 || o.Fight.Foes[0].Elite));
                    Assert.DoesNotContain(o.Fight.Ground, g => c.Tuning.Starts.Leaders.Contains(g.At) || c.Tuning.Starts.Stacks.Contains(g.At) || c.Openings[o.Fight.Opening].Cover != g.Ground && o.Fight.Foes.Any(f => f.At == g.At));
                }
            }
    }

    [Fact]
    public void The_same_captain_never_meets_you_the_same_way_on_two_boards_in_a_row()
    {
        var c = Pack.Content;
        var rules = new Run(Pack.Rules);
        foreach (var level in new[] { 1, 3, 7, 10 })
            for (var seed = 1UL; seed <= 20; seed++)
            {
                var run = GrownHero.Of("Ram", level).Run(seed);
                for (var board = 0; board < 8; board++)
                {
                    Assert.All(run.Offers, o => Assert.True(c.Openings[o.Fight.Opening].From <= o.Fight.Level));
                    if (run.Offers.All(o => o.Fight.Level >= 3)) Assert.Equal(3, run.Offers.Select(o => o.Fight.Opening).Distinct().Count());
                    var captains = run.Offers.Where(o => o.Fight.Captain is not null).Select(o => o.Fight.Captain!.Species).ToArray();
                    Assert.Equal(captains.Length, captains.Distinct().Count());
                    var next = rules.Leave(rules.Take(run, run.Offers[0].Id).Run).Run.With(RunState.HeroId, x => x with { Xp = run.Hero.Xp });
                    Assert.Empty(Meetings(run).Intersect(Meetings(next)));
                    run = next;
                }
            }

        static IEnumerable<(string, string)> Meetings(RunState r) => r.Offers.Where(o => o.Fight.Captain is not null).Select(o => (o.Fight.Captain!.Species, o.Fight.Opening));
    }
}
