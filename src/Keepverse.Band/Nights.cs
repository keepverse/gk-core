using Keepverse.Actor;
using Keepverse.Rpg;

namespace Keepverse.Band;

/// <summary>What a day and a night do to the band: what marching takes, what they eat and drink, and what comes back by it. Who marches
/// lives out of the packs, all alike. Who stays in camp finds what they need there, and no more than that.</summary>
internal sealed class Nights
{
    readonly BandPart _part;
    readonly GameTable _table;
    readonly Burdens _burdens;

    public Nights(BandPart part, GameTable table, Burdens burdens) => (_part, _table, _burdens) = (part, table, burdens);

    public static readonly Want Food = new(BandPart.Eats, g => g.Feeds), Water = new(BandPart.Drinks, g => g.Waters);

    BandTuning T => _part.Tuning;
    RpgContent C => _table.Rules.Content;

    /// <summary>One of the player's people or stacks.</summary>
    /// <param name="Bodies">Those that are there and march; none for who stays in camp. Whoever an item lends for a fight brings their own bread.</param>
    /// <param name="On">What they walk over, in the words a gift may be limited to.</param>
    sealed record Mouth(string Id, int Bodies, Stats Stats, TagSet On)
    {
        public long Needs(Want want) => (long)Bodies * Stats.Amount(want.Channel, On);
    }

    /// <summary>On the road there is no camp to stay in, so everybody marches.</summary>
    static Mouth[] Everyone(RpgRules rules, RunState run, string? ground = null)
    {
        var (road, on) = (run.Out == NightSpent.Road, ground is null ? TagSet.Any : rules.Content.Grounds[ground].Tag);
        var line = run.People.Where(p => road || p.Legion is null).Select(p => (p.Id, Bodies: 1)).Concat(run.Stacks.Where(s => road || s.Legion is null).Select(s => (s.Id, s.Bodies))).ToDictionary(x => x.Id, x => x.Bodies, StringComparer.Ordinal);
        return run.Everyone(rules).Select(b => new Mouth(b.Id!, line.GetValueOrDefault(b.Id!), rules.Stats(b), on)).ToArray();
    }

    /// <summary>What all who march need of it in a day, in hundredths of a ration.</summary>
    public static long Needs(RpgRules rules, RunState run, Want want) => Everyone(rules, run).Sum(m => m.Needs(want));

    /// <summary>How many of a good are so many days of it for the band; of what water comes in, as many as that takes.</summary>
    public static int Units(RpgRules rules, RunState run, Want want, string good, int days) => want.Gives(rules.Content.Goods[rules.Content.Goods[good].Holds ?? good]) * (long)Larder.Ration is var one ? (int)((Needs(rules, run, want) * days + one - 1) / one) : 0;

    public RunState Night(RunState run, NightSpent night)
    {
        // What the night before has changed weighs on them already.
        run = _burdens.Tidied(run);
        var (state, pools, everyone) = (BandState.Of(run)!, PoolState.Of(run), Everyone(_table.Rules, run, night.Ground));
        var mouths = everyone.Where(m => m.Bodies > 0).ToArray();
        var (larder, have, water, food) = (state.Larder!, Packs.Of(run.Goods.Select(g => (g.Key, g.Value))), C.Pools[T.Water.Pool], C.Pools[T.Food.Pool]);
        void Give(Mouth m, PoolEntry pool, long by) { if (by != 0) pools = pools.With(m.Id, pools.Who[m.Id].Moved(pool.Id, (int)by)); }

        // Without water nothing comes back of what the march has taken. Only what the whole day comes to counts: whoever had nothing left
        // at noon is not the fresher for it in the morning.
        var drunk = new Share(0, 0);
        if (night.Water) (larder, have) = larder.Filled(C, have, Water);
        else (drunk, larder, have) = Served(larder, have, Water, T.Water.Found(night.Where), mouths.Sum(m => m.Needs(Water)));
        foreach (var m in everyone)
        {
            var stays = m.Bodies == 0;
            var back = (long)m.Stats.Back(water) * (stays || night.Rested ? T.Rested : 100) / 100;
            Give(m, water, stays ? back : drunk.Of(back) - drunk.Lacking(T.Water.Without) - Rounding.HalfUp(m.Stats.Amount(BandPart.Tires, m.On) * night.Marched / 100m));
        }

        // They eat what the day asks for, and then what they have gone without before, as far as it goes.
        (var fed, larder, have) = Served(larder, have, Food, night.Finds ?? T.Food.Found(night.Where), mouths.Sum(m => m.Needs(Food)));
        if (fed.Whole)
        {
            var owed = Owed(mouths, pools);
            var more = new Share(Math.Min(owed.Sum(x => x.Needs), larder.Stock(C, have, Food)), owed.Sum(x => x.Needs));
            foreach (var x in owed) Give(x.Who, food, more.Of(x.Lacks));
            (larder, have) = larder.Use(C, have, Food, more.Got);
        }
        else foreach (var m in mouths) Give(m, food, -fed.Lacking(T.Food.Without));

        // A kitchen is for whoever has nothing left to eat and nothing to give for it.
        var kitchen = night.Where == NightSpent.Camp && run.At is { } at ? _table.Web(run)?.Place(at).Kitchen ?? 0 : 0;
        var poor = kitchen > 0 && !fed.Whole && run.Bag.Count == 0 && have.Keys.All(g => C.Goods[g].Common);
        if (poor) foreach (var m in mouths) if (pools.Who[m.Id].By[food.Id] is var f && f.Most * kitchen / 100 - f.Left is > 0 and var more) Give(m, food, more);

        (larder, var spoilt) = larder.Older(night.Follows);
        run = (state with { Larder = larder, Ground = Without(state.Ground, spoilt.Minus(have)) }).In(pools.In(run with { Goods = have.Minus(spoilt) }));
        return fed.Percent >= Hungry || poor ? run : mouths.Where(m => run.Find(m.Id) is not null).Aggregate(run, (now, m) => _table.Starved(now, m.Id));
    }

    /// <summary>What those who have gone without would eat to have had their fill, in hundredths of a ration.</summary>
    (Mouth Who, int Lacks, long Needs)[] Owed(IEnumerable<Mouth> mouths, PoolState pools) => mouths
        .Select(m => (Who: m, Lacks: pools.Who.GetValueOrDefault(m.Id)?.By[T.Food.Pool] is { } f ? f.Most - f.Left : 0, Back: m.Stats.Back(C.Pools[T.Food.Pool]))).Where(x => x.Lacks > 0 && x.Back > 0)
        .Select(x => (x.Who, x.Lacks, (x.Who.Needs(Food) * x.Lacks + x.Back - 1) / x.Back)).ToArray();

    /// <summary>How many days food and water last away from camp and stream, or on the road they are on, in tenths, and what a day takes of them. What goes bad before its
    /// turn comes is not counted.</summary>
    public (decimal Food, decimal Water, long Eats, long Drinks) Lasts(RunState run, BandState state)
    {
        var (road, where) = Way.Of(run) is { } way ? (_table.Web(run)!.Road(way.Road), NightSpent.Road) : (null, NightSpent.Land);
        var (mouths, pools, all) = (Everyone(_table.Rules, run, road?.Ground).Where(m => m.Bodies > 0).ToArray(), PoolState.Of(run), Packs.Of(run.Goods.Select(g => (g.Key, g.Value))));
        decimal Days(Want want, int finds, long first)
        {
            // A fight of an older tale is fought to its end before they are given anything.
            var (larder, have, each) = (state.Larder ?? Larder.Empty, all, mouths.Sum(m => m.Needs(want)) is var needs ? needs - needs * finds / 100 : 0);
            if (each == 0) return Longest;
            for (var day = 0; day < Longest; day++, first = 0)
            {
                var stock = larder.Stock(C, have, want);
                if (stock < each) return day + Math.Floor(10m * stock / each) / 10;
                (larder, have) = larder.Use(C, have, want, Math.Min(stock, each + first));
                (larder, var spoilt) = larder.Older();
                have = have.Minus(spoilt);
            }
            return Longest;
        }
        return (Days(Food, road?.Finds ?? T.Food.Found(where), Owed(mouths, pools).Sum(x => x.Needs)), Days(Water, T.Water.Found(where), 0), mouths.Sum(m => m.Needs(Food)), mouths.Sum(m => m.Needs(Water)));
    }
    /// <summary>Nobody counts further than that.</summary>
    const int Longest = 99;

    /// <summary>Whoever had less than half of what they needed went without food that day.</summary>
    const int Hungry = 50;

    /// <summary>How much of what they needed they got.</summary>
    readonly record struct Share(long Got, long Needed)
    {
        public bool Whole => Got >= Needed;
        public long Percent => Whole ? 100 : 100 * Got / Needed;
        public long Of(long what) => Whole ? what : what * Got / Needed;
        /// <summary>The part of it that goes with what they did not get, never told too low.</summary>
        public long Lacking(long what) => what - Of(what);
    }

    /// <summary>What they find where they sleep, and the rest out of the packs.</summary>
    /// <param name="finds">In percent.</param>
    (Share, Larder, Pack) Served(Larder larder, Pack have, Want want, int finds, long needed)
    {
        var found = needed * finds / 100;
        var used = Math.Min(needed - found, larder.Stock(C, have, want));
        (larder, have) = larder.Use(C, have, want, used);
        return (new(found + used, needed), larder, have);
    }

    /// <summary>What went bad and was on no back lay on the ground.</summary>
    static IReadOnlyList<Heap> Without(IReadOnlyList<Heap> ground, Pack gone)
    {
        if (gone.Count == 0) return ground;
        var (left, kept) = (gone.ToDictionary(g => g.Key, g => g.Value), new List<Heap>());
        foreach (var h in ground)
        {
            var n = h.Item is null ? Math.Min(h.N, left.GetValueOrDefault(h.Id)) : 0;
            if (n > 0) left[h.Id] -= n;
            if (h.N > n) kept.Add(n == 0 ? h : h with { N = h.N - n });
        }
        return kept;
    }
}
