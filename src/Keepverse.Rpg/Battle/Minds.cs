namespace Keepverse.Rpg;

/// <summary>What an actor does when nobody orders it: it tries everything it could, on copies, with the rules the player
/// has, and takes what its species values most.</summary>
internal static class Minds
{
    readonly record struct Option(decimal Score, int Action, int Target, int Hex, string? Skill, int At);

    public static void Act(Resolver real, Fighter who)
    {
        real.Rouse(who);
        if (Stances.Act(real, who)) return;
        // It thinks with what its side knows, and may run into somebody it does not know of.
        var s = real.S.SeenBy(who.Side);
        var f = s.All[who.Id];
        if (Runs(s, f) || Leaves(s, f))
        {
            real.Leave(who);
            return;
        }
        var alone = Alone(s, f);
        var options = Options(s, f, Paths.Of(s, f), alone, Means.Of(s, f)).ToArray();
        var best = Best(options);
        if (best.Skill is null && best.Hex == f.At && Stir(s, f, options) is { } stir) best = stir;
        var plan = new List<Step>();
        if (best.Hex != f.At) plan.Add(new(null, best.Hex));
        if (best.Skill is { } skill) plan.Add(new(skill, best.At));
        foreach (var step in WithQuick(s, f, plan, alone))
            // What it thought would come of the step before may have come otherwise. What can no longer be done is left out.
            if (who.Alive && !real.Settled() && Can(real.S.SeenBy(who.Side), who, step)) Take(real, who, step);
    }

    static Option Best(IEnumerable<Option> options) => options.OrderByDescending(o => o.Score).ThenBy(o => o.Action).ThenBy(o => o.Target).ThenBy(o => o.Hex).First();

    /// <summary>What it does where its place seems better to it than anything it could do: a poor blow, or the way to one it can
    /// land in its next turn. Only who waits for its opening, has struck already or can reach nobody stands still.</summary>
    static Option? Stir(BattleState s, Fighter f, IReadOnlyList<Option> options)
    {
        if (s.Waits(f) || s.Mains <= 0) return null;
        var blows = options.Where(o => o.Skill is not null && s.All[o.Target].Side != f.Side).ToArray();
        if (blows.Length > 0) return Best(blows);
        // One that is at a pack has found what it wants.
        if (s.Piles.Any(p => p.At == f.At && s.Wants(f, p))) return null;
        var ways = options.Where(o => o.Hex != f.At).Select(o => (Option: o, Near: NearOnceThere(s, f, o.Hex))).Where(x => x.Near is not null).ToArray();
        var nearer = ways.Where(x => x.Near < Nearest(s, f)).ToArray();
        return ways.Length == 0 ? null : Best((nearer.Length > 0 ? nearer : ways).Select(x => x.Option));
    }

    /// <summary>How near the others are once it has gone there, if it could then Strike one of them in its next turn.</summary>
    static int? NearOnceThere(BattleState s, Fighter f, int hex)
    {
        var there = After(s, f.Id, new[] { new Step(null, hex) }).S;
        var me = there.All[f.Id];
        if (!me.Alive || me.Stats.Strike is not { } id) return null;
        var strike = me.Stats.Ability(id);
        return Paths.Of(there, me).Reachable.Prepend(me.At).Any(h => there.Living.Any(o => o.Side != me.Side && Aim.Reaches(there, h, o.At, strike))) ? Nearest(there, me) : null;
    }

    /// <summary>A move, or a skill aimed at a hex.</summary>
    readonly record struct Step(string? Skill, int At);

    static void Take(Resolver r, Fighter f, Step step)
    {
        if (!f.Alive || r.Settled()) return;
        if (step.Skill is { } skill) r.Use(f, f.Stats.Ability(skill), step.At);
        else r.Move(f, Paths.Of(r.S, f).To(step.At));
    }

    static bool Can(BattleState s, Fighter f, Step step) => step.Skill is not { } skill ? !s.Moved && Paths.Of(s, f).Reaches(step.At)
        : Battle.Unready(s, f, skill) is null && Aim.Targets(s, f, f.Stats.Ability(skill)).Contains(step.At);

    /// <summary>The plan with the Quick that helps it most, before, within or after it. A Quick does its good later, so it is
    /// weighed by what the other side could then do; the rest of the turn was chosen without it and only changes where the
    /// Quick makes it impossible or opens something better. It never takes the place of walking or striking.</summary>
    static IReadOnlyList<Step> WithQuick(BattleState s, Fighter f, IReadOnlyList<Step> plan, bool alone)
    {
        var quicks = f.Stats.Actor.Actions.Where(a => f.Stats.Ability(a) is { Slot: Slot.Quick } q && s.CooldownOf(f, a) == 0
            && !(s.Waits(f) && (q.Skill.Swaps || q.Skill.Shape is Shape.Walk or Shape.Leap or Shape.Dash))).ToArray();
        if (quicks.Length == 0 || Unmet(s, f)) return plan;
        var best = plan;
        var most = Prospect(s, f.Id, plan, alone);
        for (var n = 0; n <= plan.Count; n++)
        {
            var until = After(s, f.Id, plan.Take(n));
            var me = until.S.All[f.Id];
            if (!me.Alive || until.Settled()) break;
            foreach (var id in quicks)
            {
                // Ground can wait for the end of the turn; that saves trying every hex three times.
                if (n < plan.Count && me.Stats.Ability(id).Skill.Shape == Shape.Ground || Battle.Unready(until.S, me, id) is not null) continue;
                foreach (var at in Aim.Targets(until.S, me, me.Stats.Ability(id)).ToArray())
                {
                    var head = plan.Take(n).Append(new Step(id, at)).ToArray();
                    var now = After(s, f.Id, head);
                    if (!now.S.All[f.Id].Alive) continue;
                    var whole = head.Concat(Rest(now.S, f.Id, plan.Skip(n).ToArray(), alone)).ToArray();
                    if (plan.Count > 0 && After(s, f.Id, whole).S is var then && then.All[f.Id].At == f.At && then.Mains == s.Mains) continue;
                    if (Prospect(s, f.Id, whole, alone) is var worth && worth > most) (best, most) = (whole, worth);
                }
            }
        }
        return best;
    }

    /// <summary>What is left of a plan if it can still be done, and otherwise the best Main from here.</summary>
    static IEnumerable<Step> Rest(BattleState s, int id, IReadOnlyList<Step> plan, bool alone)
    {
        var can = plan.Select((step, n) => (step, n)).All(x => After(s, id, plan.Take(x.n)).S is var now && Can(now, now.All[id], x.step));
        if (can && plan.Any(x => x.Skill is not null) || s.Mains <= 0) return can ? plan : Array.Empty<Step>();
        var still = s.Copy();
        still.Moved = true;
        if (Best(Options(still, still.All[id], Paths.Of(still, still.All[id]), alone, Means.Of(still, still.All[id]))) is { Skill: { } skill } o) return new[] { new Step(skill, o.At) };
        return can ? plan : Array.Empty<Step>();
    }

    static Resolver After(BattleState s, int id, IEnumerable<Step> steps)
    {
        var r = new Resolver(s.Copy());
        foreach (var step in steps) Take(r, r.S.All[id], step);
        return r;
    }

    /// <summary>What a whole turn is worth: what it does, and what it leaves the others able to do.</summary>
    static decimal Prospect(BattleState before, int id, IReadOnlyList<Step> steps, bool alone)
    {
        var r = After(before, id, steps);
        var now = Score(before, r.S, id, alone, Means.Of(before, before.All[id]));
        if (!r.Settled()) r.Finish(r.S.All[id]);
        return now + Outlook(r, r.S.All[id]) * before.Content.Tuning.MindOutlook;
    }

    /// <summary>A look at the next round without playing it, in percent of health: what every enemy of this one could do with
    /// one Strike, what would meet it on the way, and what burns or is marked already.</summary>
    static decimal Outlook(Resolver r, Fighter me)
    {
        var s = r.S;
        decimal sum = 0;
        decimal Smoulders(Fighter f) => 100m * Math.Min(f.Hp, f.Statuses.Where(x => s.Content.Statuses[x.Id].StartTick > 0).Sum(x => x.Amount * s.Ticks(x))) / f.MaxHp;
        foreach (var o in s.Living)
        {
            if (o.Side == me.Side) { sum -= Smoulders(o); continue; }
            sum += Smoulders(o);
            foreach (var m in s.Marks.Where(m => s.All[m.Owner].Side == me.Side && m.Hexes.Contains(o.At)))
                sum += Share(s, s.All[m.Owner], s.All[m.Owner].Stats.Ability(m.Skill), o) * s.Content.Tuning.MindPrepared;
            if (r.Frozen(o) || o.Stats.Strike is not { } id) continue;
            var strike = o.Stats.Ability(id);
            var from = Paths.Of(s, o).Reachable.Prepend(o.At).ToArray();
            decimal worst = 0, met = 0;
            foreach (var f in s.Living.Where(f => f.Side == me.Side && from.Any(h => Aim.Reaches(s, h, f.At, strike))))
            {
                var hit = Share(s, o, strike, s.InPlaceOf(f).Who);
                if (hit <= worst) continue;
                worst = hit;
                met = strike.Ranged || s.Adjacent(f, o) || f.Stats.Is("Reeling") || f.Stats.Strike is not { } own ? 0
                    : f.Stats.Triggers(Moment.EnemyAdjacent).Where(t => t.Rule.Effect.Id == Effects.Strike).Sum(t => t.Amount / 100 * Share(s, f, f.Stats.Ability(own), o));
            }
            sum += met - worst;
        }
        return sum;
    }

    /// <summary>What one blow of everybody of the other side who is near enough to come would take of this one, in percent of its health.</summary>
    internal static decimal Exposed(BattleState s, Fighter me) => s.Living.Where(o => o.Side != me.Side && o.Stats.Strike is { } id && o.Hex.DistanceTo(me.Hex) <= o.Stats.Move + o.Stats.Ability(id).Range)
        .Sum(o => Share(s, o, o.Stats.Ability(o.Stats.Strike!), me));

    /// <summary>What a blow would take of somebody, in percent of its health.</summary>
    internal static decimal Share(BattleState s, Fighter by, Ability a, Fighter on) => 100m * Math.Min(on.Hp, Resolver.Weigh(s, by, a, on)) / on.MaxHp;

    /// <summary>What a friend's charge, or a blow that cannot tell them apart, would do to this one where it stands. It can be pushed or called into that line, but never
    /// walks there by itself.</summary>
    static decimal InTheWay(BattleState s, Fighter me) => s.Marks.Where(m => m.Owner != me.Id && m.From >= 0 && !Aim.Lost(s, m) && s.All[m.Owner] is { Alive: true } o && o.Side == me.Side
        && o.Stats.Ability(m.Skill).Skill is { Shape: Shape.Charge } or { Blind: true } && Aim.Covered(s, m).Contains(me.At)).Sum(m => Share(s, s.All[m.Owner], s.All[m.Owner].Stats.Ability(m.Skill), me));

    /// <summary>It has had enough.</summary>
    static bool Runs(BattleState s, Fighter f) => !s.Waits(f) && f.Stats.Share("flees") is var share and > 0 && f.Hp * 100m < f.MaxHp * share;

    /// <summary>A thief goes when what it bears is worth more to its kind than what it would give up here: the best blow it has, by as much of
    /// it as is left. One that nobody stands beside any longer goes in any case.</summary>
    public static bool Leaves(BattleState s, Fighter f)
    {
        var borne = s.BorneBy(f).ToArray();
        if (borne.Length == 0) return false;
        if (!s.Living.Any(o => o.Side == f.Side && o.Id != f.Id)) return true;
        var mind = s.Content.Species[f.Build.Species].Mind;
        return mind.Packs * Math.Min(1, borne.Sum(p => p.Full) / 100m) >= mind.Damage * Means.Of(s, f).Best * f.Hp / f.MaxHp;
    }

    static IEnumerable<Option> Options(BattleState s, Fighter f, Paths paths, bool alone, Means means)
    {
        // Whoever holds its ground fights from there: it neither walks nor charges.
        var skills = Unmet(s, f) ? Array.Empty<string>() : f.Stats.Actor.Actions.Where(a => f.Stats.Ability(a).Slot == Slot.Main && (!s.Waits(f) || f.Stats.Ability(a).Skill.Shape is not (Shape.Dash or Shape.Charge))).ToArray();
        foreach (var hex in s.Waits(f) || s.Moved ? new[] { f.At } : Unmet(s, f) ? Unreached(s, f, paths) : paths.Reachable.Prepend(f.At))
        {
            var moved = new Resolver(s.Copy());
            var me = moved.S.All[f.Id];
            if (hex != f.At) moved.Move(me, paths.To(hex));
            yield return new Option(Score(s, moved.S, f.Id, alone, means), skills.Length, 0, hex, null, hex);
            if (!me.Alive || moved.Settled()) continue;
            for (var i = 0; i < skills.Length; i++)
            {
                var a = me.Stats.Ability(skills[i]);
                if (Battle.Unready(moved.S, me, a.Id) is not null) continue;
                foreach (var at in Aim.Targets(moved.S, me, a))
                {
                    var target = moved.S.At(at);
                    if (target is null) continue;
                    // Nobody takes aim through a friend, but for who cannot tell them apart; who walks into the line later is another matter.
                    if (a.Skill.Prepared && !a.Skill.Blind && Aim.Area(moved.S, me.At, at, a).Select(moved.S.At).Any(o => o is not null && o.Id != me.Id && o.Side == me.Side)) continue;
                    var tried = new Resolver(moved.S.Copy());
                    tried.Use(tried.S.All[f.Id], a, at);
                    // Healing the healthy, and whatever else changes nothing or only harms oneself, is no option.
                    if (tried.Events.All(e => e is Acted || e is StatusChanged { Gone: false } x && x.Actor == me.Name && s.Content.Statuses[x.Status.Id].Bad)) continue;
                    var worth = Worth(s, tried, f, a, alone, means);
                    // What one does to oneself may open one to the others, or close them out.
                    if (at == me.At && tried.S.All[f.Id] is { Alive: true } after) worth -= (Exposed(tried.S, after) - Exposed(moved.S, me)) * s.Content.Tuning.MindOutlook;
                    yield return new Option(worth, i, target.Id, hex, a.Id, at);
                }
            }
        }
    }

    /// <summary>Nobody of the other side has acted yet. A mind takes its place first and sees who comes, so no fight is decided
    /// before the first order.</summary>
    static bool Unmet(BattleState s, Fighter f) => s.Round == 1 && !s.All.Any(o => o.Side != f.Side && (o.Acted || o.Held));

    /// <summary>Where nobody of the other side could strike it in their next turn. Coming closer without striking would only be a
    /// gift.</summary>
    static IEnumerable<int> Unreached(BattleState s, Fighter f, Paths paths)
    {
        var foes = s.Living.Where(o => o.Side != f.Side && o.Stats.Strike is not null).Select(o => (Steps: Paths.Steps(s, o.At, o.Flies), Far: o.Stats.Move + o.Stats.Ability(o.Stats.Strike!).Range)).ToArray();
        return paths.Reachable.Where(h => foes.All(o => o.Steps[h] < 0 || o.Steps[h] > o.Far)).Prepend(f.At);
    }

    /// <summary>A prepared blow is worth a part of what it would do if nobody moved. That somebody will is no thought of theirs.</summary>
    static decimal Worth(BattleState before, Resolver tried, Fighter f, Ability a, bool alone, Means means)
    {
        var now = Score(before, tried.S, f.Id, alone, means);
        if (!a.Skill.Prepared) return now;
        var landed = new Resolver(tried.S.Copy());
        landed.LandMarks(landed.S.All[f.Id]);
        return now + (Score(before, landed.S, f.Id, alone, means) - now) * before.Content.Tuning.MindPrepared;
    }

    static decimal Score(BattleState before, BattleState after, int id, bool alone, Means means)
    {
        var (me, t) = (after.All[id], after.Content.Tuning);
        var mind = after.Content.Species[me.Build.Species].Mind;
        decimal score = 0;
        var felled = false;
        for (var i = 0; i < before.All.Count; i++)
        {
            var (was, now) = (before.All[i], after.All[i]);
            if (!was.Alive) continue;
            var lost = was.Hp + was.Ward - now.Hp - now.Ward;
            var percent = 100m * lost / was.MaxHp;
            if (was.Side != me.Side)
            {
                // Whoever draws them on is worth more to them than they should be.
                score += (mind.Damage * percent + mind.Kill * (was.Bodies - now.Bodies)) * (1 + was.Stats.Share("taunt") / 100);
                felled |= !now.Alive;
                if (lost > 0 && was.Lone) score += mind.Lone;
                if (mind.Status != 0) score += mind.Status * Math.Max(0, Bad(now) - Bad(was));
            }
            else if (now.Hp > was.Hp) score += mind.Heal * 100 * (now.Hp - was.Hp) / was.MaxHp;
            else if (i == id) score -= t.MindOwnLoss * percent;
            // A friend hurt is as bad as an enemy hurt is good.
            else score -= mind.Damage * percent + mind.Kill * (was.Bodies - now.Bodies);
        }
        if (!me.Alive) return score;
        score += mind.Damage * t.MindAhead * (means.Ahead(me) - means.Ahead(before.All[id]));
        score -= t.MindOwnLoss * InTheWay(after, me);
        if (mind.Packs != 0) score += mind.Packs * Lure(after, me);
        if (mind.Friends != 0) score += mind.Friends * after.Beside(me).Count(o => o.Side == me.Side);
        var near = Nearest(after, me);
        if (alone && !felled && near <= Contact) score -= t.MindAlone;
        return score - t.MindDistance * Math.Abs(near - mind.Keep);
    }

    /// <summary>How good a place this is for one who is after packs, from nothing to 1: all of it where a full one lies, and a
    /// part of that for every turn it is away.</summary>
    static decimal Lure(BattleState s, Fighter me)
    {
        var (move, near) = (me.Stats.Move, s.Content.Tuning.Piles.Near);
        decimal Worth(IGrouping<int, Pile> there)
        {
            var far = me.Hex.DistanceTo(s.Field.Hexes[there.Key]);
            if (far > 0 && move <= 0) return 0;
            return Enumerable.Repeat(near, far == 0 ? 0 : (far + move - 1) / move).Aggregate(Math.Min(1, there.Sum(p => p.Full) / 100m), (worth, part) => worth * part);
        }
        return s.Piles.Where(p => s.Wants(me, p)).GroupBy(p => p.At).Select(Worth).DefaultIfEmpty(0).Max();
    }

    /// <summary>What somebody can still make of what it has: the blows its pools will buy in its next turns, a later one counting for less. It
    /// knows no pool and no skill by name: what a skill takes and what it gives back stands in its costs. So nobody spends on a poor blow what
    /// the next good one needs, and getting back is worth as much as the blows it buys.</summary>
    sealed class Means
    {
        /// <param name="Worth">Percent of the health of whoever is nearest that one use takes.</param>
        /// <param name="Cools">It cannot be used twice running.</param>
        /// <param name="Cooling">So many of the turns ahead go by before it can be used again: a round for each.</param>
        /// <param name="Costs">By the pools of <see cref="_pools"/>.</param>
        readonly record struct Use(decimal Worth, bool Cools, int Cooling, int[] Costs);

        readonly Tuning _t;
        readonly PoolEntry[] _pools;
        readonly Use[] _uses;
        /// <summary>What there is left for it to fell, as its share: no breath is worth more than that.</summary>
        readonly decimal _there;
        readonly Dictionary<(int, long, long, long), decimal> _known = new();

        /// <summary>What the best of them takes of the nearest, whether it can be paid or not.</summary>
        public decimal Best { get; }

        Means(Tuning t, PoolEntry[] pools, Use[] uses, decimal there) => (_t, _pools, _uses, _there, Best) = (t, pools, uses, there, uses.Select(u => u.Worth).DefaultIfEmpty(0).Max());

        public static Means Of(BattleState s, Fighter f)
        {
            var mains = f.Stats.Actor.Actions.Select(f.Stats.Ability).Where(a => a.Slot == Slot.Main).ToArray();
            var pools = mains.SelectMany(a => a.Costs).Select(c => c.Pool).Where(p => p.Is is null && f.Fills.By.ContainsKey(p.Id)).DistinctBy(p => p.Id).ToArray();
            var foe = s.Living.Where(o => o.Side != f.Side).OrderBy(o => o.Hex.DistanceTo(f.Hex)).ThenBy(o => o.Id).FirstOrDefault();
            var uses = mains.Select(a => new Use(foe is null || a.Skill.Coef <= 0 ? 0 : Share(s, f, a, foe), a.Cooldown > 0, s.CooldownOf(f, a.Id),
                    pools.Select(p => a.Costs.Where(c => c.Pool.Id == p.Id).Sum(c => c.Amount)).ToArray()))
                .Where(u => u.Worth > 0 || u.Costs.Any(c => c < 0)).ToArray();
            // The health all of the other side have left, in that of the nearest, parted among those who are at it.
            var there = foe is null ? 0 : 100m * s.Living.Where(o => o.Side != f.Side).Sum(o => (long)o.Hp) / foe.MaxHp / Math.Max(1, s.Living.Count(o => o.Side == f.Side));
            return new(s.Content.Tuning, pools, uses, there);
        }

        /// <summary>What its next turns may bring with what it has now. Who acts less often gets less of it into the same time, and gets
        /// more back between two turns. Where nothing is spent, there is nothing to weigh.</summary>
        public decimal Ahead(Fighter f)
        {
            if (_pools.Length == 0) return 0;
            var takes = f.Takes(_t.Clock.Main);
            var left = _pools.Select(p => f.Fills.By[p.Id].Left).ToArray();
            var most = _pools.Select(p => f.Fills.By[p.Id].Most).ToArray();
            var back = _pools.Select(p => (int)((long)f.Stats.InFight(p) * takes / _t.Clock.Round)).ToArray();
            var key = (takes, Of(left), Of(most), Of(back));
            if (!_known.TryGetValue(key, out var ahead)) _known[key] = ahead = Math.Min(_there, Plan(0, left, -1, most, back, new()) * _t.Clock.Main / takes);
            return ahead;
        }

        static long Of(int[] amounts) => amounts.Aggregate(17L, (all, n) => unchecked(all * 1_000_003 + n));

        /// <summary>The most that so many turns can bring, one skill or none in each.</summary>
        /// <param name="last">Which was used in the turn before.</param>
        decimal Plan(int turn, int[] left, int last, int[] most, int[] back, Dictionary<(int, int, long), decimal> seen)
        {
            if (turn >= _t.MindTurns) return 0;
            if (seen.TryGetValue((turn, last, Of(left)), out var known)) return known;
            int[] After(int[]? costs) => left.Select((have, p) => Math.Min(most[p], Math.Min(most[p], have - (costs?[p] ?? 0)) + back[p])).ToArray();
            var best = _t.MindAhead * Plan(turn + 1, After(null), -1, most, back, seen);
            for (var i = 0; i < _uses.Length; i++)
            {
                var u = _uses[i];
                if (turn < u.Cooling || i == last && u.Cools || u.Costs.Where((c, p) => c > 0 && c > left[p]).Any()) continue;
                best = Math.Max(best, u.Worth + _t.MindAhead * Plan(turn + 1, After(u.Costs), i, most, back, seen));
            }
            return seen[(turn, last, Of(left))] = best;
        }
    }

    /// <summary>This close, it has begun the fight.</summary>
    const int Contact = 2;

    /// <summary>Most of its friends could not strike in their next turn. A fast one that closes in now fights by itself,
    /// so it waits a step back unless it can fell someone.</summary>
    static bool Alone(BattleState s, Fighter f)
    {
        var (friends, ready) = (0, 0);
        foreach (var o in s.Living.Where(o => o.Side == f.Side && o.Id != f.Id && o.Stats.Strike is not null))
        {
            if (Nearest(s, o) is not (> 0 and var steps)) continue;
            friends++;
            if (steps <= o.Stats.Move + o.Stats.Ability(o.Stats.Strike!).Range) ready++;
        }
        return friends > 0 && ready * 2 <= friends;
    }

    static int Bad(Fighter f) => f.Statuses.Where(s => f.Alive && s.Stacks > 0).Sum(s => s.Stacks);

    static int Nearest(BattleState s, Fighter me)
    {
        var steps = Paths.Steps(s, me.At, me.Flies);
        var near = s.Living.Where(o => o.Side != me.Side).Select(o => steps[o.At]).Where(d => d > 0).DefaultIfEmpty(0).Min();
        return near;
    }
}
