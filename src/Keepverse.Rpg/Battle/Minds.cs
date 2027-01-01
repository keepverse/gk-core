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
        var paths = Paths.Of(s, f);
        var best = Options(s, f, paths).OrderByDescending(o => o.Score).ThenBy(o => o.Action).ThenBy(o => o.Target).ThenBy(o => o.Hex).First();
        if (best.Hex != f.At) real.Move(f, paths.To(best.Hex));
        if (best.Skill is { } skill) real.Use(f, f.Stats.Ability(skill), best.At);
    }

    /// <summary>It has had enough.</summary>
    static bool Runs(BattleState s, Fighter f) => !s.Waiting && f.Stats.Share("flees") is var share and > 0 && f.Hp * 100m < f.MaxHp * share;

    static IEnumerable<Option> Options(BattleState s, Fighter f, Paths paths)
    {
        // Whoever holds its ground fights from there: it neither walks nor charges.
        var skills = Unmet(s, f) ? Array.Empty<string>() : f.Stats.Actor.Actions.Where(a => !s.Waiting || f.Stats.Ability(a).Skill.Shape != Shape.Dash).ToArray();
        var alone = Alone(s, f);
        foreach (var hex in s.Waiting || s.Moved ? new[] { f.At } : paths.Reachable.Prepend(f.At))
        {
            var moved = new Resolver(s.Copy());
            var me = moved.S.All[f.Id];
            if (hex != f.At) moved.Move(me, paths.To(hex));
            yield return new Option(Score(s, moved.S, f.Id, alone), skills.Length, 0, hex, null, hex);
            if (!me.Alive || moved.Settled()) continue;
            for (var i = 0; i < skills.Length; i++)
            {
                var a = me.Stats.Ability(skills[i]);
                if (me.CooldownOf(a.Id) > 0 || (a.Slot == Slot.Main ? moved.S.Mains : moved.S.Quicks) <= 0) continue;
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
