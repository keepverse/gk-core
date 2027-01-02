namespace Keepverse.Rpg;

/// <summary>What a fight takes out of bodies, and what it lets them have back.</summary>
internal sealed partial class Resolver
{
    /// <summary>All of it was asked for before, so nobody pays half.</summary>
    void Pay(Fighter f, Ability a)
    {
        foreach (var (pool, amount) in a.Costs)
            if (pool.Is is not null) GiveHealth(f, amount, a);
            else Change(f, pool, -amount, a.Id);
    }

    /// <summary>Every body gives its own. Nobody gives their last, unless the skill takes that too.</summary>
    void GiveHealth(Fighter f, int each, Ability a)
    {
        if (each <= 0) { Heal(f, -each * f.Bodies, a.Id, spill: false); return; }
        var bodies = f.Bodies;
        f.Hp = Math.Max(a.Skill.Deadly ? 0 : 1, f.Hp - each * bodies);
        Emit(a.Id, new PoolChanged(f.Name, "hp", f.Hp, f.MaxHp));
        if (f.Bodies < bodies) Emit(a.Id, new BodyFell(f.Name, f.Bodies));
        if (f.Fell) Falls(f, a.Id);
    }

    void Change(Fighter f, PoolEntry pool, int by, string source)
    {
        if (!f.Fills.By.TryGetValue(pool.Id, out var was)) return;
        f.SetFills(f.Fills.Moved(pool.Id, by), S.Now);
        if (f.Fills.By[pool.Id] is var now && now.Left != was.Left) Emit(source, new PoolChanged(f.Name, pool.Id, now.Left, now.Most));
    }

    /// <summary>The time of a round gives it back, and not its turns: speed may buy more of those.</summary>
    void Breathe(Fighter f)
    {
        // Nobody catches their breath behind a raised guard.
        var held = S.StanceOf(f);
        if (held is not null) Wear(f, held, Math.Min(f.Fills.By[C.Statuses[held.Id].Stance!.Pool].Left, C.Statuses[held.Id].Stance!.EachRound));
        foreach (var pool in C.Pools.All.Where(p => p.Is is null && p.Id != (held is null ? null : C.Statuses[held.Id].Stance!.Pool)))
            if (f.Stats.InFight(pool) is not 0 and var back) Change(f, pool, back, RuleSource.Round);
    }
}
