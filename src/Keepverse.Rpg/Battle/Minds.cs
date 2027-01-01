namespace Keepverse.Rpg;

/// <summary>What an enemy does: it tries everything it could, on copies, with the rules the player has, and takes
/// what its unit values most.</summary>
internal static class Minds
{
    readonly record struct Option(decimal Score, int Action, int Target, int Hex, string? Skill, int At);

    public static void Act(Resolver real, Fighter f)
    {
        var s = real.S;
        var paths = Paths.Of(s, f);
        var best = Options(s, f, paths).OrderByDescending(o => o.Score).ThenBy(o => o.Action).ThenBy(o => o.Target).ThenBy(o => o.Hex).First();
        if (best.Hex != f.At) real.Move(f, paths.To(best.Hex));
        if (best.Skill is { } skill) real.Use(f, f.Stats.Ability(skill), best.At);
    }

    static IEnumerable<Option> Options(BattleState s, Fighter f, Paths paths)
    {
        var skills = f.Stats.Actor.Actions;
        foreach (var hex in paths.Reachable.Prepend(f.At))
        {
            var moved = new Resolver(s.Copy());
            var me = moved.S.All[f.Id];
            if (hex != f.At) moved.Move(me, paths.To(hex));
            yield return new Option(Score(s, moved.S, f.Id), skills.Count, 0, hex, null, hex);
            if (!me.Alive || moved.Settled()) continue;
            for (var i = 0; i < skills.Count; i++)
            {
                var a = me.Stats.Ability(skills[i]);
                if (me.CooldownOf(a.Id) > 0) continue;
                foreach (var at in Aim.Targets(moved.S, me, a))
                {
                    var target = moved.S.At(at);
                    if (target is null) continue;
                    var tried = new Resolver(moved.S.Copy());
                    tried.Use(tried.S.All[f.Id], a, at);
                    yield return new Option(Score(s, tried.S, f.Id), i, target.Id, hex, a.Id, at);
                }
            }
        }
    }

    static decimal Score(BattleState before, BattleState after, int id)
    {
        var (me, t) = (after.All[id], after.Content.Tuning);
        var mind = after.Content.Units[me.Build.Body].Mind;
        decimal score = 0;
        for (var i = 0; i < before.All.Count; i++)
        {
            var (was, now) = (before.All[i], after.All[i]);
            if (!was.Alive) continue;
            var lost = was.Hp + was.Ward - now.Hp - now.Ward;
            var percent = 100m * lost / was.MaxHp;
            if (was.Side != me.Side)
            {
                score += mind.Damage * percent + mind.Kill * (was.Bodies - now.Bodies);
                if (lost > 0 && was.Stats.Is("Hero")) score += mind.Hero;
                if (mind.Status != 0) score += mind.Status * Math.Max(0, Bad(now) - Bad(was));
            }
            else if (now.Hp > was.Hp) score += mind.Heal * 100 * (now.Hp - was.Hp) / was.MaxHp;
            else if (i == id) score -= t.MindOwnLoss * percent;
        }
        if (!me.Alive) return score;
        if (mind.Friends != 0) score += mind.Friends * after.Beside(me).Count(o => o.Side == me.Side);
        return score - t.MindDistance * Math.Abs(Nearest(after, me) - mind.Keep);
    }

    static int Bad(Fighter f) => f.Statuses.Where(s => f.Alive && s.Stacks > 0).Sum(s => s.Stacks);

    static int Nearest(BattleState s, Fighter me)
    {
        var steps = Paths.Steps(s, me.At, me.Stats.Is("Flying"));
        var near = s.Living.Where(o => o.Side != me.Side).Select(o => steps[o.At]).Where(d => d > 0).DefaultIfEmpty(0).Min();
        return near;
    }
}
