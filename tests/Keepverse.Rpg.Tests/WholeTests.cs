using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What must hold for every battle and every save, tried on random legal play.</summary>
public sealed class WholeTests
{
    static string Text(object? o) => JsonSerializer.Serialize(o, Game.Json);
    static string Board(BattleState s) => Text(BattlePages.View(s, Scene.Any)) + Text(s.Marks) + Text(s.Arrivals) + Text(s.Fighters.Select(f => new { f.Name, f.Statuses, f.Cooldowns }));

    static Scene Random(int seed)
    {
        var random = new Random(seed);
        var nodes = Small.Rules.Content.Nodes.All.Select(n => n.Id[5..]).OrderBy(_ => random.Next()).Take(6);
        var twists = Small.Rules.Content.Twists.All.Where(t => t.Late is null).Select(t => t.Id[6..]).OrderBy(_ => random.Next()).Take(1);
        var s = new Scene(Small.Hero(string.Join(" ", nodes), random.Next(2) == 0 ? "club" : "bow", red: 3)).At(-3, 2).Troops(-3, 1);
        var quicks = Small.Rules.Content.Skills.All.Where(q => q.Slot == Slot.Quick && q.Shape != Shape.Order).Select(q => q.Id).ToArray();
        var free = new List<Hex>(Grid.Hexagon(4).Hexes.Where(h => h.Q > -2).OrderBy(_ => random.Next()));
        foreach (var u in Small.Rules.Content.Species.All.Where(u => u.Foe is not null && u.Id != "foe.post").OrderBy(_ => random.Next()).Take(4).Select((u, i) => (u, i))) s.Foe(Small.Learned(u.u.Id[4..], quicks[random.Next(quicks.Length)], 1 + random.Next(3)), free[u.i].Q, free[u.i].R);
        foreach (var (h, i) in free.Skip(4).Take(20).Select((h, i) => (h, i))) s.Ground(Small.Rules.Content.Grounds.All[1 + i % 5].Id[7..], (h.Q, h.R));
        foreach (var t in twists) s.Twist(t);
        if (seed % 3 == 0) s.Opening("wait");
        return s.Late(2, "bird", 4, 0).Twist("late").Start();
    }

    [Fact]
    public void A_preview_is_exactly_what_then_happens_and_leaves_the_battle_alone()
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var (s, random) = (Random(seed), new Random(seed));
            while (s.State.Outcome == Outcome.None)
            {
                var legal = Battle.Legal(s.State);
                var command = legal[random.Next(legal.Count)];
                var before = Board(s.State);
                var tried = Battle.Apply(s.State, command);
                Assert.Equal(before, Board(s.State));
                s.Do(command);
                Assert.Equal(Text(tried.Events), Text(s.Events));
                Assert.Equal(Board(tried.State), Board(s.State));
                Assert.All(s.State.Fighters, f => Assert.InRange(f.Hp, 0, f.MaxHp));
                Assert.Equal(s.State.Living.Count(), s.State.Living.Select(f => f.At).Distinct().Count());
            }
        }
    }

    [Fact]
    public void A_sure_intent_comes_true_to_the_hex_and_the_number()
    {
        var seen = 0;
        for (var seed = 0; seed < 15; seed++)
        {
            var (s, random) = (Random(seed), new Random(seed));
            while (s.State.Outcome == Outcome.None)
            {
                var sure = Forecast.Intents(s.State).Where(i => i.Sure).ToArray();
                s.End();
                // Everyone who acts before the next choice was announced, in order, and nobody else.
                var turns = s.Events.OfType<Turn>().Select(t => t.Actor).Where(a => a.StartsWith("foe", StringComparison.Ordinal)).ToArray();
                if (!s.Events.OfType<Arrived>().Any() && s.State.Outcome == Outcome.None) Assert.Equal(sure.Select(i => i.Actor).Where(a => a.StartsWith("foe", StringComparison.Ordinal)), turns);
                var had = new Dictionary<string, int>();
                foreach (var i in sure)
                {
                    // Who is quick has more than one before the player can answer.
                    var nth = had[i.Actor] = had.GetValueOrDefault(i.Actor) + 1;
                    var own = s.Events.SkipWhile(e => e is not Turn t || t.Actor != i.Actor || --nth > 0).Skip(1).TakeWhile(e => e is not (Turn or RoundEnd)).ToArray();
                    // Who prepares keeps the way it takes before that to itself, as it does at whom it will aim.
                    var prepares = i.Target is null && i.Skill is { } ready && Small.Rules.Content.Skills[ready].Prepared;
                    if (prepares) Assert.Equal((0, null), (i.Path.Count, i.Quick));
                    else Assert.Equal(i.Path, own.OfType<Moved>().Where(m => m.Actor == i.Actor && m.How != "pushed" && m.Source != i.Quick?.Skill).SelectMany(m => m.Path));
                    bool IsQuick(string skill) => Small.Rules.Content.Skills[skill].Slot == Slot.Quick;
                    Assert.Equal(i.Skill, own.OfType<Acted>().LastOrDefault(a => a.Actor == i.Actor && !IsQuick(a.Skill))?.Skill ?? own.OfType<Prepared>().LastOrDefault(p => p.Source != i.Quick?.Skill)?.Skill);
                    if (!prepares) Assert.Equal(i.Quick?.Skill, own.OfType<Acted>().FirstOrDefault(a => a.Actor == i.Actor && IsQuick(a.Skill))?.Skill);
                    Assert.Equal(i.Leaves, own.OfType<Left>().Any());
                    Assert.Equal(HarmTests.Done(own), i.Harms.OrderBy(h => h.Actor, StringComparer.Ordinal));
                    seen++;
                }
                if (s.State.Outcome != Outcome.None) break;
                var legal = Battle.Legal(s.State);
                s.Do(legal[random.Next(legal.Count)]);
            }
        }
        Assert.True(seen > 50, $"only {seen}");
    }

    [Fact]
    public void The_view_tells_what_happened_before_the_first_choice_and_then_is_gone()
    {
        var s = new Scene().At(-3, 0).Foe("hare", 2, 0).Start();
        var view = BattlePages.View(s.State, Scene.Any);
        Assert.NotNull(view.Before);
        Assert.Null(view.Before!.From.Before);
        Assert.Null(view.Before.From.Choices);
        Assert.Equal(new Hex(2, 0), view.Before.From.Actors.Single(a => a.Id == "foe-1").At);
        Assert.Equal(100, view.Before.From.Actors[0].Hp.Now);
        Assert.All(view.Before.From.Order, t => Assert.Equal("waiting", t.State));
        Assert.Equal(Text(s.Events), Text(view.Before.Events));
        // The faster one had its turn, but nobody is struck before their side has had an order.
        Assert.Contains(view.Before.Events, e => e is Turn { Actor: "foe-1" });
        Assert.Equal(100, view.Actors[0].Hp.Now);
        Assert.Contains(s.End().Events, e => e is Turn { Actor: "hero" });
        Assert.Null(BattlePages.View(s.State, Scene.Any).Before);
    }

    [Fact]
    public void The_events_end_where_the_battle_ends()
    {
        for (var seed = 0; seed < 25; seed++)
        {
            var (s, random) = (Random(seed), new Random(seed));
            while (s.State.Outcome == Outcome.None)
            {
                var legal = Battle.Legal(s.State);
                var was = s.State.Fighters.ToDictionary(f => f.Name, f => (f.Hp, f.Ward, f.Hex));
                s.Do(legal[random.Next(legal.Count)]);
                foreach (var e in s.Events)
                    switch (e)
                    {
                        case Arrived a: was[a.Actor] = (s.State.Fighters.Single(f => f.Name == a.Actor).MaxHp, 0, a.At); break;
                        case Moved m: was[m.Actor] = was.GetValueOrDefault(m.Actor) with { Hex = m.Path[^1] }; break;
                        case Hit h: was[h.Actor] = was[h.Actor] with { Hp = h.Hp, Ward = h.Ward }; break;
                        case Impact i: was[i.Actor] = was[i.Actor] with { Hp = i.Hp, Ward = i.Ward }; break;
                        case Tick t: was[t.Actor] = was[t.Actor] with { Hp = t.Hp }; break;
                        case Healed h: was[h.Actor] = was[h.Actor] with { Hp = h.Hp }; break;
                        case WardChanged w: was[w.Actor] = was[w.Actor] with { Ward = w.Ward }; break;
                    }
                foreach (var f in s.State.Fighters.Where(f => was.ContainsKey(f.Name)))
                    Assert.Equal((f.Hp, f.Ward, f.Hex), was[f.Name]);
                Assert.Equal(s.Events.Select(e => e.Beat).OrderBy(b => b), s.Events.Select(e => e.Beat));
            }
        }
    }

    [Fact]
    public void Battle_code_names_no_content()
    {
        var source = Path.Combine(FusionRpg.TestSupport.KeepverseLayout.Find().Root, "gk-core", "src", "Keepverse.Rpg");
        var id = new Regex("\"(skill|status|ground|species|unit|base|affix|unique|node|twist|preset)\\.(?!json)[a-z]");
        foreach (var file in Directory.EnumerateFiles(source, "*.cs", SearchOption.AllDirectories)) Assert.DoesNotMatch(id, File.ReadAllText(file));
    }
}
