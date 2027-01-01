namespace Keepverse.Rpg;

/// <summary>What an actor does when nobody orders it: it tries everything it could, on copies, with the rules the player
/// has, and takes what its species values most.</summary>
internal static class Minds
{
    readonly record struct Option(decimal Score, int Action, int Target, int Hex, string? Skill, int At);

    public static void Act(Resolver real, Fighter f)
    {
        var s = real.S;
        real.Rouse(f);
        if (Runs(s, f))
        {
            real.Leave(f);
            return;
        }
        var alone = Alone(s, f);
        var best = Best(Options(s, f, Paths.Of(s, f), alone));
        var plan = new List<Step>();
        if (best.Hex != f.At) plan.Add(new(null, best.Hex));
        if (best.Skill is { } skill) plan.Add(new(skill, best.At));
        foreach (var step in WithQuick(s, f, plan, alone)) Take(real, f, step);
    }

    static Option Best(IEnumerable<Option> options) => options.OrderByDescending(o => o.Score).ThenBy(o => o.Action).ThenBy(o => o.Target).ThenBy(o => o.Hex).First();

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
    /// Quick makes it impossible or opens something better.</summary>
    static IReadOnlyList<Step> WithQuick(BattleState s, Fighter f, IReadOnlyList<Step> plan, bool alone)
    {
        var quicks = f.Stats.Actor.Actions.Where(a => f.Stats.Ability(a) is { Slot: Slot.Quick } q && f.CooldownOf(a) == 0
            && !(s.Waiting && (q.Skill.Swaps || q.Skill.Shape is Shape.Walk or Shape.Leap or Shape.Dash))).ToArray();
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
                    if (Prospect(s, f.Id, whole, alone) is var worth && worth > most) (best, most) = (whole, worth);
                }
            }
        }
        return best;
    }

    /// <summary>What is left of a plan if it can still be done, and otherwise the best Main from here.</summary>
    static IEnumerable<Step> Rest(BattleState s, int id, IReadOnlyList<Step> plan, bool alone)
    {
        if (plan.Count > 0 && plan[^1].Skill is not null && plan.Select((step, n) => (step, n)).All(x => After(s, id, plan.Take(x.n)).S is var now && Can(now, now.All[id], x.step))) return plan;
        if (s.Mains <= 0) return Array.Empty<Step>();
        var still = s.Copy();
        still.Moved = true;
        return Best(Options(still, still.All[id], Paths.Of(still, still.All[id]), alone)) is { Skill: { } skill } o ? new[] { new Step(skill, o.At) } : Array.Empty<Step>();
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
        var now = Score(before, r.S, id, alone);
        if (!r.Settled()) r.Finish(r.S.All[id]);
        return now + Outlook(r, r.S.All[id]) * before.Content.Tuning.MindOutlook;
    }

    /// <summary>A look at the next round without playing it, in percent of health: what every enemy of this one could do with
    /// one Strike, what would meet it on the way, and what burns or is marked already.</summary>
    static decimal Outlook(Resolver r, Fighter me)
    {
        var s = r.S;
        decimal sum = 0;
        decimal Smoulders(Fighter f) => 100m * Math.Min(f.Hp, f.Statuses.Where(x => s.Content.Statuses[x.Id].StartTick > 0).Sum(x => x.Amount * x.Turns)) / f.MaxHp;
        foreach (var o in s.Living)
        {
            if (o.Side == me.Side) { sum -= Smoulders(o); continue; }
            sum += Smoulders(o);
            foreach (var m in s.Marks.Where(m => s.All[m.Owner].Side == me.Side && m.Hexes.Contains(o.At)))
                sum += Share(s.All[m.Owner], s.All[m.Owner].Stats.Ability(m.Skill), o) * s.Content.Tuning.MindPrepared;
            if (r.Frozen(o) || o.Stats.Strike is not { } id) continue;
            var strike = o.Stats.Ability(id);
            var from = Paths.Of(s, o).Reachable.Prepend(o.At).ToArray();
            decimal worst = 0, met = 0;
            foreach (var f in s.Living.Where(f => f.Side == me.Side && from.Any(h => Aim.Reaches(s, h, f.At, strike))))
            {
                var hit = Share(o, strike, s.InPlaceOf(f).Who);
                if (hit <= worst) continue;
                worst = hit;
                met = strike.Ranged || s.Adjacent(f, o) || f.Stats.Strike is not { } own ? 0
                    : f.Stats.Triggers(Moment.EnemyAdjacent).Where(t => t.Rule.Effect == Effect.Strike).Sum(t => t.Amount / 100 * Share(f, f.Stats.Ability(own), o));
            }
            sum += met - worst;
        }
        return sum;
    }

    /// <summary>What a blow would take of somebody, in percent of its health.</summary>
    static decimal Share(Fighter by, Ability a, Fighter on) => 100m * Math.Min(on.Hp, Resolver.Lands(by, on, a.Damage * on.Stats.Taken(a.Tags))) / on.MaxHp;

    /// <summary>What a friend's charge would do to this one where it stands. It can be pushed or called into that line, but never
    /// walks there by itself.</summary>
    static decimal InTheWay(BattleState s, Fighter me) => s.Marks.Where(m => m.Owner != me.Id && m.From >= 0 && s.All[m.Owner] is { Alive: true } o && o.Side == me.Side
        && o.Stats.Ability(m.Skill).Skill.Shape == Shape.Charge && Aim.Covered(s, m).Contains(me.At)).Sum(m => Share(s.All[m.Owner], s.All[m.Owner].Stats.Ability(m.Skill), me));

    /// <summary>It has had enough.</summary>
    static bool Runs(BattleState s, Fighter f) => !s.Waiting && f.Stats.Share("flees") is var share and > 0 && f.Hp * 100m < f.MaxHp * share;

    static IEnumerable<Option> Options(BattleState s, Fighter f, Paths paths, bool alone)
    {
        // Whoever holds its ground fights from there: it neither walks nor charges.
        var skills = Unmet(s, f) ? Array.Empty<string>() : f.Stats.Actor.Actions.Where(a => f.Stats.Ability(a).Slot == Slot.Main && (!s.Waiting || f.Stats.Ability(a).Skill.Shape is not (Shape.Dash or Shape.Charge))).ToArray();
        foreach (var hex in s.Waiting || s.Moved ? new[] { f.At } : Unmet(s, f) ? Unreached(s, f, paths) : paths.Reachable.Prepend(f.At))
        {
            var moved = new Resolver(s.Copy());
            var me = moved.S.All[f.Id];
            if (hex != f.At) moved.Move(me, paths.To(hex));
            yield return new Option(Score(s, moved.S, f.Id, alone), skills.Length, 0, hex, null, hex);
            if (!me.Alive || moved.Settled()) continue;
            for (var i = 0; i < skills.Length; i++)
            {
                var a = me.Stats.Ability(skills[i]);
                if (Battle.Unready(moved.S, me, a.Id) is not null) continue;
                foreach (var at in Aim.Targets(moved.S, me, a))
                {
                    var target = moved.S.At(at);
                    if (target is null) continue;
                    // Nobody takes aim through a friend; who walks into the line later is another matter.
                    if (a.Skill.Prepared && Aim.Area(moved.S, me.At, at, a).Select(moved.S.At).Any(o => o is not null && o.Id != me.Id && o.Side == me.Side)) continue;
                    var tried = new Resolver(moved.S.Copy());
                    tried.Use(tried.S.All[f.Id], a, at);
                    yield return new Option(Worth(s, tried, f, a, alone), i, target.Id, hex, a.Id, at);
                }
            }
        }
    }

    /// <summary>Nobody of the other side has acted yet. A mind takes its place first and sees who comes, so no fight is decided
    /// before the first order.</summary>
    static bool Unmet(BattleState s, Fighter f) => s.Round == 1 && !s.Order.Take(s.Turn).Concat(s.Order.Where(id => s.All[id].Held)).Any(id => s.All[id].Side != f.Side);

    /// <summary>Where nobody of the other side could strike it in their next turn. Coming closer without striking would only be a
    /// gift.</summary>
    static IEnumerable<int> Unreached(BattleState s, Fighter f, Paths paths)
    {
        var foes = s.Living.Where(o => o.Side != f.Side && o.Stats.Strike is not null).Select(o => (Steps: Paths.Steps(s, o.At, o.Stats.Is("Flying")), Far: o.Stats.Move + o.Stats.Ability(o.Stats.Strike!).Range)).ToArray();
        return paths.Reachable.Where(h => foes.All(o => o.Steps[h] < 0 || o.Steps[h] > o.Far)).Prepend(f.At);
    }

    /// <summary>A prepared blow is worth a part of what it would do if nobody moved. That somebody will is no thought of theirs.</summary>
    static decimal Worth(BattleState before, Resolver tried, Fighter f, Ability a, bool alone)
    {
        var now = Score(before, tried.S, f.Id, alone);
        if (!a.Skill.Prepared) return now;
        var landed = new Resolver(tried.S.Copy());
        landed.LandMarks(landed.S.All[f.Id]);
        return now + (Score(before, landed.S, f.Id, alone) - now) * before.Content.Tuning.MindPrepared;
    }

    static decimal Score(BattleState before, BattleState after, int id, bool alone)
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
                score += mind.Damage * percent + mind.Kill * (was.Bodies - now.Bodies);
                felled |= !now.Alive;
                if (lost > 0 && was.Lone) score += mind.Lone;
                if (mind.Status != 0) score += mind.Status * Math.Max(0, Bad(now) - Bad(was));
            }
            else if (now.Hp > was.Hp) score += mind.Heal * 100 * (now.Hp - was.Hp) / was.MaxHp;
            else if (i == id) score -= t.MindOwnLoss * percent;
        }
        if (!me.Alive) return score;
        score -= t.MindOwnLoss * InTheWay(after, me);
        if (mind.Friends != 0) score += mind.Friends * after.Beside(me).Count(o => o.Side == me.Side);
        var near = Nearest(after, me);
        if (alone && !felled && near <= Contact) score -= t.MindAlone;
        return score - t.MindDistance * Math.Abs(near - mind.Keep);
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
        var steps = Paths.Steps(s, me.At, me.Stats.Is("Flying"));
        var near = s.Living.Where(o => o.Side != me.Side).Select(o => steps[o.At]).Where(d => d > 0).DefaultIfEmpty(0).Min();
        return near;
    }
}
