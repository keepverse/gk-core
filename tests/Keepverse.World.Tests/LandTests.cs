using System.Text.Json;
using Xunit;

namespace Keepverse.World.Tests;

public class LandTests
{
    static int _keys;
    static Order Go(int to) => new($"k{++_keys}", "go", "us", to);
    static WorldStep Send(World w, string what, int to = -1, string with = "") => Small.Land.Send(w, new($"k{++_keys}", what, "us", to, with));

    [Fact]
    public void A_way_longer_than_a_day_goes_on_each_evening()
    {
        var w = Small.Draw("C...........");
        var step = Small.Land.Send(w, Go(9));
        Assert.Equal((6, 0), (Small.Us(step.World).At, Small.Us(step.World)[Marching.Effort]));
        // The evening has no effort left; the next one has.
        var next = Small.Land.Days(step.World, 1);
        Assert.Equal((6, 6), (Small.Us(next.World).At, Small.Us(next.World)[Marching.Effort]));
        Assert.Equal((9, 0), (Small.Us(Small.Land.Days(next.World, 1).World).At, Small.Us(Small.Land.Days(next.World, 1).World)[Marching.Goal]));
    }

    [Fact]
    public void Something_new_in_sight_stops_a_march_and_is_told()
    {
        var step = Small.Land.Send(Small.Draw("C.....W....."), Go(11));
        Assert.Equal(3, Small.Us(step.World).At);
        Assert.Equal(("sighted", "wild-6"), (step.Told[^2].What, step.Told[^2].Whom));
        // And why they stopped, and where they were going.
        Assert.Equal(("stopped", "wild-6", 11), (step.Told[^1].What, step.Told[^1].Whom, step.Told[^1].At));
        // Seen once it stops nobody again, and whoever goes to them goes up to them.
        Assert.Equal(5, Small.Us(Send(step.World, "go", 6).World).At);
    }

    [Fact]
    public void Creeping_costs_double_and_sees_further()
    {
        var w = Small.Draw("C...T.......");
        Assert.Empty(w.Memory.Pieces);
        var low = Send(w, "creep").World;
        Assert.Equal("bush-4", Assert.Single(low.Memory.Pieces).Piece.Id);
        // One of six for getting down, and two for each hex.
        Assert.Equal((2, 1), (Small.Us(Send(low, "go", 9).World).At, Small.Us(Send(low, "go", 9).World)[Marching.Effort]));
        Assert.Equal("They creep already.", Send(low, "creep").Refusal);
    }

    [Fact]
    public void A_way_that_turns_out_much_longer_is_asked_about()
    {
        var w = Small.Draw("C...#....", "....#....", "....#....", "....#....", "....#....", ".........");
        var step = Send(w, "go", 8);
        Assert.Equal(("longer", 0), (step.Told[^1].What, Small.Us(step.World)[Marching.Goal]));
        Assert.True(Small.Us(step.World)[Marching.Effort] > 0);
        // Ordered again, now that it is known, it is walked.
        Assert.True(Small.Us(Send(step.World, "go", 8).World)[Marching.Goal] > 0);
    }

    [Fact]
    public void Brush_hides_what_is_behind_it_but_not_itself()
    {
        var w = Small.Draw("C.b.");
        Assert.Equal(new[] { 1, 1, 1, 0 }, w.Memory.Days);
        Assert.Null(Small.Land.Believed(w).GroundAt(3));
    }

    [Fact]
    public void Nobody_where_somebody_was_is_told_when_one_comes_to_look()
    {
        var w = Send(Small.Draw("C..W......"), "go", 1).World;
        w = Small.Land.Days(w, 1).World;
        // They move on while the legion is away.
        w = Small.Land.Days(w with { Pieces = w.Pieces.Select(p => p.Id == "us" ? p with { At = 9 } : p).ToArray() }, 1).World;
        var door = new Door(Small.Content, w);
        door.Through(Hand.Sim, "test", new Change.Move("wild-3", 0));
        var back = Small.Land.Send(door.World, Go(5));
        Assert.Contains(back.Told, t => t.What == "gone" && t.At == 3 && t.Numbers["bodies"] == 4);
    }

    [Fact]
    public void A_thing_gives_once_and_time_fills_it_again()
    {
        var w = Small.Draw("CT..");
        var used = Send(w, "use", with: "bush-1/hand");
        Assert.Equal(3, used.Told.Single(t => t.What == "used").Numbers["berry"]);
        Assert.Equal("Nothing comes of that.", Send(used.World, "use", with: "bush-1/hand").Refusal);
        Assert.Equal(("bare", "full"), (Small.Land.Days(used.World, 1).World.Find("bush-1")!.State, Small.Land.Days(used.World, 2).World.Find("bush-1")!.State));
    }

    [Fact]
    public void From_a_tree_one_sees_over_what_hides()
    {
        var w = Small.Draw("CLb....W.b");
        Assert.Equal(0, w.Memory.Days[3]);
        var step = Send(w, "use", with: "tree-1/hand");
        Assert.Equal((1, 1, "wild-7"), (step.World.Memory.Days[3], step.World.Memory.Days[9], step.Told[^1].Whom));
        Assert.Equal("tall", step.World.Find("tree-1")!.State);
    }

    [Fact]
    public void Fire_goes_on_where_more_grows_stops_at_a_cleared_strip_and_leaves_ash()
    {
        var w = Send(Small.Draw("Cbbbb.bb"), "do", 1, "burn").World;
        string Rows(World x) => string.Concat(Enumerable.Range(0, 8).Select(h => Land.GroundAt(Small.Content, x, h).Sign));
        Assert.Equal(".^bbb.bb", Rows(w));
        Assert.Equal(".,^bb.bb", Rows(w = Small.Land.Days(w, 1).World));
        Assert.Equal(".,,^b.bb", Rows(w = Small.Land.Days(w, 1).World));
        // The open hex holds it; whatever is behind that is safe.
        Assert.Equal(".bb,,.bb", Rows(w = Small.Land.Days(w, 3).World));
        // The same with a strip cut out before it is lit.
        var strip = Send(Send(Small.Draw("C.....", "bbbbbb"), "go", 3).World, "do", 9, "cut").World;
        strip = Send(Send(Small.Land.Days(strip, 1).World, "go", 0).World, "do", 6, "burn").World;
        strip = Small.Land.Days(strip, 3).World;
        Assert.Equal(",,,.bb", string.Concat(Enumerable.Range(6, 6).Select(h => Land.GroundAt(Small.Content, strip, h).Sign)));
    }

    [Fact]
    public void A_fire_is_foretold_burns_when_ignored_stops_at_a_strip_and_does_not_come_to_a_cleared_place()
    {
        var content = Small.With("""
            [ { "id": "fire", "name": "Fire", "text": "-", "only": "-", "when": { "weather": "dry", "days": 1 }, "chance": 100, "rest": 90, "warns": 2, "harms": true, "ground": "brush", "lays": "ember" } ]
            """);
        var land = new Land(content);
        World Until(World w, Func<WorldStep, bool> happens)
        {
            for (var i = 0; i < 20; i++)
            {
                var step = land.Days(w, 1);
                w = step.World;
                if (happens(step)) return w;
            }
            throw new InvalidOperationException("it did not come");
        }
        int Burnt(World w) => w.Grounds.Values.Count(g => g.Ground is "ember" or "ash");
        var w = Until(Small.Draw("C.......bbbbbbb"), s => s.Told.Any(t => t.What == "foretold"));
        var omen = Assert.Single(w.Memory.Pieces, s => s.Piece.Kind == Kinds.Omen);
        // Two days before, and known to all at once, though nobody has been there.
        Assert.Equal((true, w.Day + 2, 0), (omen.Hearsay, omen.Piece["due"], w.Memory.Days[omen.Piece.At]));

        // Nobody cares: it burns, and goes on.
        var ignored = Until(w, s => s.Told.Any(t => t.What == "came"));
        Assert.Equal(1, Burnt(ignored));
        Assert.True(Burnt(land.Days(ignored, 2).World) >= 3);

        World Cleared(World x, params int[] hexes)
        {
            var door = new Door(content, x);
            foreach (var h in hexes) door.Through(Hand.Player, "clear", new Change.Ground(h, "open"));
            return door.World;
        }
        // A strip on both sides: only that hex burns.
        Assert.Equal(1, Burnt(land.Days(Until(Cleared(w, omen.Piece.At - 1, omen.Piece.At + 1), s => s.Told.Any(t => t.What == "came")), 2).World));
        // Whoever clears it sees at once that it is turned away.
        var near = new Door(content, w);
        near.Through(Hand.Player, "test", new Change.Move("us", omen.Piece.At - 1), new Change.Count("us", Marching.Effort, 6));
        var cut = land.Send(near.World, new("cut", "do", "us", omen.Piece.At, "cut"));
        Assert.Equal((null, true, 0), (cut.Refusal, cut.Told.Any(t => t.What == "averted" && Omens.Known(t)), cut.World.Of(Kinds.Omen).Count()));
        // The place itself cleared: it does not come at all.
        Assert.Equal(0, Burnt(land.Days(Until(Cleared(w, omen.Piece.At), s => s.Told.Any(t => t.What == "averted")), 4).World));
    }

    [Fact]
    public void Whoever_stays_near_a_fortune_may_take_it_and_what_befell_others_has_no_say_in_it()
    {
        static int Finds(World w, string who) => Enumerable.Range(1, 60).First(days => Small.Land.Days(w, days).World.Find(who)!.State == "lucky");
        var w = Small.Draw("C............", ".............", ".F.W....F..W.");
        var (near, far) = (w.Of(Kinds.Wild).First().Id, w.Of(Kinds.Wild).Last().Id);
        var day = Finds(w, near);
        var step = Small.Land.Days(w, day);
        Assert.Equal(("found", near, "cap-27"), step.Told.Where(t => t.What == "found" && t.Who == near).Select(t => (t.What, t.Who, t.Whom!)).Single());
        Assert.Equal("eaten", step.World.Find("cap-27")!.State);
        Assert.Null(Small.Land.Days(step.World, 3).World.Find("cap-27"));
        // The others were beaten, or are gone: theirs comes on the same day.
        foreach (var left in new[] { 0, 1 }) Assert.Equal(day, Finds(Small.Land.Fought(w, "fight", "us", 3, new[] { (far, left) }, won: true), near));
        // Who is there first has it, and nobody else.
        var taken = Send(Send(Small.Land.Days(Send(w, "go", 14).World, 1).World, "go", 14).World, "use", -1, "cap-27/hand");
        Assert.Null(taken.Refusal);
        Assert.Equal((null, null), (Small.Land.Days(taken.World, 60).World.Find(near)!.State, Small.Land.Days(taken.World, 60).World.Find("cap-27")));
    }

    [Fact]
    public void A_rule_puts_a_thing_on_the_land_one_at_a_time_and_everybody_sees_it_come()
    {
        var land = new Land(Small.With("""
            [ { "id": "star", "name": "Star", "text": "-", "only": "-", "when": { "weather": "dry", "days": 1 }, "chance": 100, "rest": 1, "warns": 0, "shows": true, "ground": "open", "puts": "cap" } ]
            """));
        var step = land.Days(Small.Draw("C............"), 15);
        var star = Assert.Single(step.World.Of(Kinds.Thing));
        Assert.Equal((star.At, "came"), step.Told.Where(t => t.Because == "star").Select(t => (t.At, t.What)).Single());
        Assert.True(star.At >= 6);
        Assert.True(Assert.Single(step.World.Memory.Pieces).Hearsay);
    }

    [Fact]
    public void Weather_is_the_same_for_everybody_and_its_forecast_is_true()
    {
        var page = Small.Forge.Make("heath", 3).World.Page;
        for (var day = 1; day < 60; day++)
        {
            var (today, tomorrow) = (Weather.On(Small.Content, page, day), Weather.On(Small.Content, page, day + 1));
            Assert.Equal(today.Left > 0 ? (today.Word, today.Since + 1, today.Left - 1) : (today.Word == "dry" ? "wet" : "dry", 1, tomorrow.Left), (tomorrow.Word, tomorrow.Since, tomorrow.Left));
        }
    }

    [Fact]
    public void What_is_frozen_melts_and_who_cannot_do_it_is_told_so()
    {
        var w = Small.Draw("C~.");
        Assert.Equal("Nobody in this legion can do that.", Send(w, "do", 1, "freeze").Refusal);
        Assert.Equal("Nothing would come of it there.", Send(w, "do", 1, "burn").Refusal);
        var frost = new Door(Small.Content, w);
        frost.Through(Hand.Player, "test", new Change.Count("us", "freeze", 1));
        var ice = Send(frost.World, "do", 1, "freeze").World;
        Assert.Equal(new[] { '=', '=', '~' }, Enumerable.Range(0, 3).Select(d => Land.GroundAt(Small.Content, Small.Land.Days(ice, d).World, 1).Sign));
    }

    [Fact]
    public void The_more_hands_the_less_it_takes()
    {
        var w = Small.Draw("C&.");
        Assert.Equal("No way leads there that anyone knows of.", Send(w, "go", 2).Refusal);
        // Ten for one body is two for five.
        var cut = Send(w, "do", 1, "cut");
        Assert.Equal((2, 4), (cut.Told[0].Numbers["effort"], Small.Us(cut.World)[Marching.Effort]));
        Assert.Equal(2, Small.Us(Send(cut.World, "go", 2).World).At);
        Assert.Equal(new[] { 2, 1, 6 }, new[] { 5, 40, 1 }.Select(n => Small.Content.Deeds["cut"].Price(n, 6)));
    }

    [Fact]
    public void A_broken_dam_lets_the_water_around_it_run_off()
    {
        var w = Small.Draw("CD~~~");
        var cut = Send(w, "use", with: "dam-1/cut");
        Assert.Equal("...."+"~", string.Concat(Enumerable.Range(0, 5).Select(h => Land.GroundAt(Small.Content, cut.World, h).Sign)));
        Assert.Equal((2, "gone", 4), (cut.Told.Count(t => t.What == "changed"), cut.World.Find("dam-1")!.State, Small.Us(cut.World)[Marching.Effort]));
    }

    /// <summary>Somebody who walks from hex to hex at night, as a system of its own.</summary>
    sealed class Walker : IWorldPart
    {
        /// <summary>They say of what kind they are, and are gone before it is morning.</summary>
        public bool Leaves;
        public string Id => "walker";
        public void Night(Door door, RandomStream draw)
        {
            foreach (var p in door.World.Of(Kinds.Wild).Where(p => p.At + 1 < door.World.Page.Wide).ToArray())
            {
                door.Through(Hand.Sim, Id, new Change.Move(p.Id, p.At + 1));
                door.Tell(Signs.Trod, p.At, p.Id, Leaves ? p.What : null, Hand.Sim, Id, (Marching.Way, 0), (Marching.Bodies, p[Marching.Bodies]));
                if (Leaves) door.Through(Hand.Sim, Id, new Change.Take(p.Id));
            }
        }
    }

    [Fact]
    public void Who_passes_leaves_tracks_that_point_the_way_fade_and_are_seen_only_by_who_looks()
    {
        var land = new Land(Small.Content, new Walker());
        var w = land.Days(Small.Draw("C.W.........", "............"), 1).World;
        var track = Assert.Single(w.Memory.Pieces, s => s.Piece.Kind == Kinds.Sign).Piece;
        Assert.Equal((2, "boar", 0, 4, 2), (track.At, track.What, track[Marching.Way], track[Marching.Bodies], track.Since));
        // One may walk over them, and they stop nobody.
        Assert.Equal(1, Small.Us(land.Send(w, new("t", "go", "us", 1)).World).At);
        var later = land.Days(w, 4).World;
        Assert.Equal(new[] { 5, 6 }, later.Of(Kinds.Sign).Select(s => s.At).OrderBy(a => a));
        Assert.DoesNotContain(later.Memory.Pieces, s => s.Piece.At == 6);
    }

    /// <summary>A herd that went on and left the land in the same night once left tracks of a kind nobody knew, and the page did not open.</summary>
    [Fact]
    public void Who_is_gone_by_morning_leaves_tracks_of_their_kind()
    {
        var w = new Land(Small.Content, new Walker { Leaves = true }).Days(Small.Draw("C.W.........", "............"), 1).World;
        Assert.Null(w.Find("wild-2"));
        Assert.Equal("boar", Assert.Single(w.Of(Kinds.Sign)).What);
    }

    [Fact]
    public void A_fight_costs_effort_and_who_is_beaten_falls_back()
    {
        var w = Small.Draw("C......", "..W....", ".......");
        Assert.Equal("They are too far away. Walk up to them first.", Send(w, "meet", with: "wild-9").Refusal);
        w = Send(w, "go", 9).World;
        var met = Send(w, "meet", with: "wild-9");
        Assert.Equal(("met", "wild-9", Small.Us(w)[Marching.Effort] - 2), (met.Told.Single().What, met.Told.Single().Whom, Small.Us(met.World)[Marching.Effort]));
        var lost = Small.Land.Fought(met.World, "fight", "us", 2, new[] { ("wild-9", 3) }, won: false);
        Assert.Equal((0, 0, 2, 3), (Small.Us(lost).At, Small.Us(lost)[Marching.Effort], Small.Us(lost)[Marching.Bodies], lost.Find("wild-9")![Marching.Bodies]));
        Assert.Equal(3, lost.Memory.Pieces.Single().Piece[Marching.Bodies]);
        var won = Small.Land.Fought(met.World, "fight", "us", 5, new[] { ("wild-9", 1) }, won: true);
        Assert.True(won.Page.Grid.Distance(won.Find("wild-9")!.At, Small.Us(won).At) > 1);
        Assert.Null(Small.Land.Fought(met.World, "fight", "us", 5, new[] { ("wild-9", 0) }, won: true).Find("wild-9"));
    }

    [Fact]
    public void The_same_order_twice_is_done_once_and_its_key_serves_no_other()
    {
        var order = Go(3);
        var once = Small.Land.Send(Small.Draw("C......"), order);
        var twice = Small.Land.Send(once.World, order);
        Assert.Equal((Small.Text(once.World), 0), (Small.Text(twice.World), twice.Told.Count));
        Assert.Equal("That order has been given already, and it was another one.", Small.Land.Send(once.World, order with { To = 5 }).Refusal);
    }

    [Fact]
    public void What_changes_out_of_sight_is_not_known_until_somebody_looks()
    {
        var w = Send(Small.Draw("C........"), "go", 6).World;
        var door = new Door(Small.Content, w);
        door.Through(Hand.Sim, "test", new Change.Ground(0, "water"));
        var belief = Small.Land.Believed(door.World);
        Assert.Equal(("open", false), (belief.GroundAt(0)!.Id, belief.InSight(0)));
        var back = Small.Land.Send(Small.Land.Days(door.World, 1).World, Go(1)).World;
        Assert.Equal("water", Small.Land.Believed(back).GroundAt(0)!.Id);
    }

    [Fact]
    public void Only_the_player_moves_a_legion()
    {
        var door = new Door(Small.Content, Small.Draw("C..."));
        Assert.Throws<InvalidOperationException>(() => door.Through(Hand.Sim, "test", new Change.Move("us", 1)));
        Assert.Throws<InvalidOperationException>(() => door.Through(Hand.Gm, "test", new Change.Take("us")));
    }

    /// <summary>A player who orders at random, always the same for the same seed.</summary>
    static IEnumerable<Order> Wander(World w, RandomStream draw, int n)
    {
        for (var i = 0; i < n; i++)
            yield return draw.Below(6) switch
            {
                0 => new($"o{i}", "creep", "us"), 1 => new($"o{i}", "rise", "us"), 2 => new($"o{i}", Land.EndOfDay),
                _ => new($"o{i}", "go", "us", draw.Below(w.Page.Grid.Count)),
            };
    }

    [Fact]
    public void Same_seed_same_orders_same_world_and_ten_days_at_once_are_ten_times_one()
    {
        for (var seed = 1UL; seed <= 10; seed++)
        {
            var (a, b) = (Small.Enter(Small.Forge.Make("heath", seed).World), Small.Enter(Small.Forge.Make("heath", seed).World));
            Assert.Equal(Small.Text(a), Small.Text(b));
            foreach (var order in Wander(a, RandomStream.Of(seed, "wander"), 25))
            {
                a = Small.Land.Send(a, order).World;
                // A save in between changes nothing.
                b = JsonSerializer.Deserialize<World>(Small.Text(Small.Land.Send(b, order).World))!;
            }
            Assert.Equal(Small.Text(a), Small.Text(b));
            var ten = Small.Land.Days(a, 10);
            var one = a;
            for (var i = 0; i < 10; i++) one = Small.Land.Days(one, 1).World;
            Assert.Equal(Small.Text(ten.World), Small.Text(one));
            Assert.Equal(a.Day + 10, one.Day);
        }
    }

    [Fact]
    public void A_preview_tells_nothing_that_was_not_seen()
    {
        for (var seed = 1UL; seed <= 10; seed++)
        {
            var (w, draw) = (Small.Enter(Small.Forge.Make("heath", seed).World), RandomStream.Of(seed, "wander"));
            foreach (var order in Wander(w, draw, 12)) w = Small.Land.Send(w, order).World;
            // The same land with everything nobody has seen turned into something else.
            var unseen = Enumerable.Range(0, w.Page.Grid.Count).Where(h => w.Memory.Days[h] == 0).ToHashSet();
            var other = w with
            {
                Page = w.Page with { Rows = Enumerable.Range(0, w.Page.High).Select(r => new string(Enumerable.Range(0, w.Page.Wide).Select(c => unseen.Contains(r * w.Page.Wide + c) ? '#' : w.Page.Rows[r][c]).ToArray())).ToArray() },
                Pieces = w.Pieces.Where(p => !unseen.Contains(p.At)).ToArray(),
            };
            for (var i = 0; i < 20; i++)
            {
                var order = new Order($"p{i}", "go", "us", draw.Below(w.Page.Grid.Count));
                var (one, two) = (Small.Land.ForeseeWhole(w, order), Small.Land.ForeseeWhole(other, order));
                Assert.Equal((one.Refusal, JsonSerializer.Serialize(one.Told)), (two.Refusal, JsonSerializer.Serialize(two.Told)));
            }
        }
    }

    [Fact]
    public void Forged_lands_hold_what_they_promise()
    {
        for (var seed = 1UL; seed <= 60; seed++)
        {
            var w = Small.Forge.Make("heath", seed).World;
            // What has grown over a way can be cut by anybody.
            var steps = w.Page.Grid.Steps(w.Page.Camp, h => Land.GroundAt(Small.Content, w, h) is { Cost: not null } or { Id: "thorn" });
            Assert.All(Enumerable.Range(0, w.Page.Grid.Count).Where(h => Land.GroundAt(Small.Content, w, h).Cost is not null), h => Assert.True(steps[h] >= 0));
            Assert.Equal(5, w.Pieces.Count);
            Assert.Equal(0, w.Page.ZoneAt(w.Page.Camp).Depth);
            Assert.Equal(2, w.Memory.Names.Count);
        }
    }
}
