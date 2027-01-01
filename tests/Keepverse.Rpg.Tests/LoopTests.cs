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

        static JsonElement J(object? o) => JsonSerializer.SerializeToElement(o, Game.Json);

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
            p.Send("contract.take", new { contract = board[i % 2].GetProperty("id").GetString() });
            while (p.Run!.Live!.Outcome == Outcome.None)
            {
                var command = Greedy.Choose(p.Run.Live);
                var preview = p.Preview("battle.act", command);
                var step = p.Send("battle.act", command);
                Assert.Equal(preview.GetProperty("intents").GetRawText(), step.GetProperty("view").GetProperty("intents").GetRawText());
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
            say?.Invoke($"{i + 1}: {board[i % 2].GetProperty("title").GetString()} C{board[i % 2].GetProperty("level")} {(won ? "won" : "lost")}, level {p.Run.Level(Pack.Content)}, {string.Join(" ", p.Run.Worn.Select(w => w.Fabled ?? w.Base))}, nodes {p.Run.Nodes.Count}");
            if (reload) Reload(p);
        }
        return p;
    }

    /// <summary>A screen finds words for every source and boost, and a preview holds what giving the command returned
    /// before an enemy acted.</summary>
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
        Assert.Equal(mine.Select(e => e.GetRawText()), preview.GetProperty("events").EnumerateArray().Select(e => e.GetRawText()));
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
            var best = p.Run!.Scores.OrderByDescending(s => s.Value).ThenBy(s => s.Key, StringComparer.Ordinal).First().Key;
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
        Assert.True(p.Run!.Won >= 5 && p.Run.Level(Pack.Content) >= 5, $"won {p.Run.Won}, level {p.Run.Level(Pack.Content)}");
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
        Assert.Contains("points", p.Refused("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Scores(1, 1, 1, 1, 1))));
        p.Send("hero.create", new HeroDraft("W", "species.korrin", "base.hook-axe", Pack.Scores(4, 1, 1, 3, 1)));
        Assert.Contains("no point", p.Refused("attribute.raise", new { attribute = "might" }));
        Assert.Contains("no node", p.Refused("tree.open", new { node = "node.heavy-hands" }));
        Assert.Contains("next to it", p.Refused("tree.open", new { node = "node.ram-the-wall" }));
        Assert.Contains("weapon", p.Refused("gear.remove", new { slot = "Weapon" }));
        Assert.Contains("cannot be read", p.Refused("gear.wear", new { }));
        p.Send("contract.take", new { contract = p.Run!.Offers[0].Id });
        Assert.Contains("battle first", p.Refused("gear.remove", new { slot = "Armour" }));
        Assert.Contains("cannot reach", p.Refused("battle.act", new { @do = "move", to = new { q = 9, r = 9 } }));
        Assert.Contains("Needs Wits 4", p.Refused("battle.act", new { @do = "skill", skill = "skill.rime-lance", at = new { q = 0, r = 0 } }));
        Assert.Equal("camp", p.Send("battle.leave", null).GetProperty("place").GetString());
        Assert.Equal(2, p.Run.Contract);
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
                    var units = o.Foes.Select(f => c.Units[f.Unit]).ToArray();
                    Assert.Equal(o.Level < 3 ? 2 : o.Level < 7 ? 3 : 4, units.Length);
                    Assert.Contains(units, u => u.Melee);
                    Assert.True(units.Count(u => u.Support) <= 1);
                    Assert.Equal(units.Length, units.Distinct().Count());
                    Assert.All(units, u => Assert.True(u.From <= o.Level));
                    Assert.All(o.Foes, f => Assert.InRange(f.Bodies, 1, 5));
                    Assert.Equal(o.Foes.Count, o.Foes.Select(f => f.At).Distinct().Count());
                    Assert.Equal(o.Kind == "Safe" ? 0 : o.Kind == "Even" ? (o.Level >= 6 ? 1 : 0) : o.Level >= 9 ? 2 : o.Level >= 3 ? 1 : 0, o.Twists.Distinct().Count());
                    Assert.True(!o.Twists.Any(t => c.Twists[t].Mirror) || o.Foes[0].Elite);
                    if (o.Kind == "Bold" && o.Level >= 10) Assert.Contains(o.Twists, t => c.Twists[t].Mirror);
                    if (o.Kind == "Bold") Assert.True(o.Promised.Rarity >= Rarity.Wrought && (o.Level < 3 || o.Foes[0].Elite));
                    Assert.DoesNotContain(o.Ground, g => g.At == c.Tuning.Starts.Hero || g.At == c.Tuning.Starts.Troop || o.Foes.Any(f => f.At == g.At));
                }
            }
    }
}
