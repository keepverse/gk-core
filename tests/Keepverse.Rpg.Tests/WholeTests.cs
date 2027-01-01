using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>What must hold for every battle and every save, tried on random legal play.</summary>
public sealed class WholeTests
{
    static string Text(object? o) => JsonSerializer.Serialize(o, Game.Json);
    static string Board(BattleState s) => Text(BattlePages.View(s, null)) + Text(s.Marks) + Text(s.Arrivals) + Text(s.Fighters.Select(f => new { f.Name, f.Statuses, f.Cooldowns }));

    static Scene Random(int seed)
    {
        var random = new Random(seed);
        var nodes = Small.Rules.Content.Nodes.All.Select(n => n.Id[5..]).OrderBy(_ => random.Next()).Take(6);
        var twists = Small.Rules.Content.Twists.All.Where(t => t.Late is null).Select(t => t.Id[6..]).OrderBy(_ => random.Next()).Take(1);
        var s = new Scene(Small.Hero(string.Join(" ", nodes), random.Next(2) == 0 ? "club" : "bow", red: 3)).At(-3, 2).Troops(-3, 1);
        var free = new List<Hex>(Field.Hexes.Where(h => h.Q > -2).OrderBy(_ => random.Next()));
        foreach (var u in Small.Rules.Content.Units.All.Where(u => u.Id != "foe.post").OrderBy(_ => random.Next()).Take(4).Select((u, i) => (u, i))) s.Foe(u.u.Id[4..], free[u.i].Q, free[u.i].R, 1 + random.Next(3));
        foreach (var (h, i) in free.Skip(4).Take(20).Select((h, i) => (h, i))) s.Ground(Small.Rules.Content.Grounds.All[1 + i % 5].Id[7..], (h.Q, h.R));
        foreach (var t in twists) s.Twist(t);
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
    public void An_intent_before_the_players_next_turn_comes_true()
    {
        for (var seed = 0; seed < 15; seed++)
        {
            var (s, random) = (Random(seed), new Random(seed));
            while (s.State.Outcome == Outcome.None)
            {
                var intents = Forecast.Intents(s.State);
                s.End();
                var moved = s.Events.OfType<Turn>().Select(t => t.Actor).Where(a => a.StartsWith("foe", StringComparison.Ordinal)).Distinct();
                foreach (var foe in moved)
                {
                    var intent = intents.FirstOrDefault(i => i.Actor == foe);
                    if (intent?.Skill is null) continue;
                    Assert.Contains(s.Events.OfType<Acted>(), a => a.Actor == foe && a.Skill == intent.Skill);
                }
                if (s.State.Outcome != Outcome.None) break;
                var legal = Battle.Legal(s.State);
                s.Do(legal[random.Next(legal.Count)]);
            }
        }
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
                        case Moved m: was[m.Actor] = was.GetValueOrDefault(m.Actor) with { Hex = m.Path[^1] }; break;
                        case Hit h: was[h.Actor] = was[h.Actor] with { Hp = h.Hp, Ward = h.Ward }; break;
                        case Impact i: was[i.Actor] = was[i.Actor] with { Hp = i.Hp, Ward = i.Ward }; break;
                        case Tick t: was[t.Actor] = was[t.Actor] with { Hp = t.Hp }; break;
                        case Healed h: was[h.Actor] = was[h.Actor] with { Hp = h.Hp }; break;
                        case WardChanged w: was[w.Actor] = was[w.Actor] with { Ward = w.Ward }; break;
                    }
                foreach (var f in s.State.Fighters.Where(f => was.ContainsKey(f.Name) && f.Id < 6))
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
