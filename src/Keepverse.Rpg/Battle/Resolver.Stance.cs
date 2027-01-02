using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>A stance: held until it is let go or breaks, paid for as it is raised, by what it stops, and by the time it is held.</summary>
internal sealed partial class Resolver
{
    /// <summary>What of a blow it stops, and what that takes. Whoever has too little left for all of it stops a part, and that is the end of it.</summary>
    int Stop(Fighter f, Fighter? by, TagSet tags, int amount)
    {
        if (S.StanceOf(f) is not { } held || amount <= 0) return amount;
        var (rule, left) = (C.Statuses[held.Id].Stance!, f.Fills.By[C.Statuses[held.Id].Stance!.Pool].Left);
        var worn = rule.Against is { } against && by is not null ? Math.Max(0, by.Stats.Share(against, tags)) : 0;
        var stopped = amount * rule.Stops / 100 / (1 + worn / rule.Half);
        var takes = rule.Drain * stopped / f.MaxHp;
        if (takes > left) stopped *= left / takes;
        Emit(held.Id, new Triggered(f.Name, C.NameOf(held.Id)));
        Wear(f, held, Math.Min(left, (int)Math.Ceiling(takes)));
        return Math.Max(1, amount - Rounding.HalfUp(stopped));
    }

    void Wear(Fighter f, Status held, int takes)
    {
        var pool = C.Pools[C.Statuses[held.Id].Stance!.Pool];
        Change(f, pool, -takes, held.Id);
        f.SetStatuses(f.Statuses.Select(s => s == held ? s with { Amount = s.Amount + takes } : s).ToArray(), S.Now);
        if (f.Fills.By[pool.Id].Left > 0) return;
        Lose(f, held.Id, held.Id);
        Fire(new(Moment.Broken, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));
    }

    /// <summary>Lets go. What was spent on holding is in the blow that follows, when there is somebody to give it to.</summary>
    public void Release(Fighter f, int? at)
    {
        var held = S.StanceOf(f)!;
        var rule = C.Statuses[held.Id].Stance!;
        Beat();
        Lose(f, held.Id, held.Id);
        S.Spent = T.Clock.Main;
        if (at is { } hex && S.At(hex) is { } target) FreeStrike(f, target, 100 + Math.Min(rule.Most, rule.Riposte * held.Amount), held.Id, noPush: false);
    }
}
