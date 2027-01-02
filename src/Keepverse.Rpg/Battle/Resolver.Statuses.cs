using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    /// <summary>How strong a status is when this fighter causes it.</summary>
    static decimal StrengthOf(StatusEntry e, Fighter by, Fighter on, decimal factor) =>
        e.HitMore > 0 ? Math.Min(e.HitMoreMax, e.HitMore * factor) : (e.StartTick + e.HexTick) * by.Stats.Power * factor * by.Blows(on);

    /// <summary>What ails somebody takes hold the weaker and passes the sooner, the better they bear it, and bearing it wears them: with nothing
    /// left to bear it with, all of it lands.</summary>
    (decimal Amount, int Lasts) Withstand(Fighter f, StatusEntry e, decimal amount, int lasts)
    {
        decimal Less(string channel) => 1 + Math.Max(0, f.Stats.Share(channel, e.Tag)) / 50;
        if (T.Affliction is { } rule && f.Fills.By.TryGetValue(rule.Pool, out var left))
        {
            if (left.Left <= 0) return (amount, lasts);
            Change(f, C.Pools[rule.Pool], -rule.Toll, e.Id);
        }
        return (amount / Less("steadfast"), Math.Max(1, (int)(lasts / Less("recovery"))));
    }

    int Lasts(StatusEntry e) => (int)(e.Rounds * T.Clock.Round);

    void Gain(Fighter f, StatusEntry e, int stacks, decimal amount, int by, string source)
    {
        // Who is held fast already is not held any longer by more of it.
        if (!f.Alive || f.Statuses.Any(s => s.Id == e.Id && (s.Immune || e.FreezeAt > 0 && s.Stacks >= e.FreezeAt))) return;
        var (most, hid) = (f.Stats.MostStacks(e), f.Hidden);
        var lasts = Lasts(e);
        if (e.Bad && (by < 0 || S.All[by].Side != f.Side)) (amount, lasts) = Withstand(f, e, amount, lasts);
        var gained = new Status(e.Id, 1, amount, e.Rounds > 0 ? S.Now + lasts : 0, by);
        var all = f.Statuses.ToList();
        var mine = all.Where(s => s.Id == e.Id).ToArray();
        switch (e.Stacking)
        {
            case Stacking.Count:
                all.RemoveAll(s => s.Id == e.Id);
                var many = Math.Min(most, stacks + mine.Sum(s => s.Stacks));
                // More of it does not keep what was there any longer, until there is so much that it holds.
                all.Add(gained with { Stacks = many, Ends = mine.Length == 0 || e.FreezeAt > 0 && many >= e.FreezeAt ? gained.Ends : mine[0].Ends });
                break;
            case Stacking.Stronger:
                if (mine.Any(s => s.Amount > amount)) return;
                all.RemoveAll(s => s.Id == e.Id);
                all.Add(gained);
                break;
            case Stacking.Separate:
                for (var i = 0; i < stacks; i++)
                {
                    mine = all.Where(s => s.Id == e.Id).ToArray();
                    if (mine.Length >= most) all.Remove(mine.OrderBy(s => s.Amount * S.Ticks(s)).ThenBy(s => s.Ends).First());
                    all.Add(gained);
                }
                break;
        }
        f.SetStatuses(all, S.Now);
        Tell(f, e, source, hid);
        if (Thaws(f) is { } until) Freeze(f, until);
    }

    /// <summary>So many of different kinds lie over one another.</summary>
    const int MostWards = 3;

    /// <summary>Ward is a status, but everyone receives it the same way: a whole number, and the troops' part.</summary>
    void GiveWard(Fighter f, StatusEntry e, int amount, int by, string source, bool spill = true)
    {
        if (amount <= 0) return;
        var larger = Rounding.HalfUp(amount * (1 + f.Stats.Share("shield") / 100));
        var others = f.Statuses.Where(s => s.Id != e.Id && C.Statuses[s.Id].Absorbs).ToArray();
        if (others.Length >= MostWards && others.MinBy(s => s.Amount) is { } weakest)
        {
            if (weakest.Amount >= larger) return;
            f.SetStatuses(f.Statuses.Where(s => s != weakest).ToArray(), S.Now);
        }
        Gain(f, e, 1, larger, by, source);
        if (spill) Spill(f, amount, (t, n) => GiveWard(t, e, n, by, source, spill: false));
    }

    void Lose(Fighter f, string status, string source)
    {
        if (!f.Statuses.Any(s => s.Id == status && !s.Immune)) return;
        var was = f.Statuses;
        f.SetStatuses(was.Where(s => s.Id != status || s.Immune).ToArray(), S.Now);
        if (C.Statuses[status].Absorbs) Emit(source, new WardChanged(f.Name, 0));
        else Emit(source, new StatusChanged(f.Name, View(S, was, status), true));
    }

    void Absorb(Fighter f, int amount)
    {
        var left = new List<Status>();
        foreach (var s in f.Statuses.OrderByDescending(s => C.Statuses[s.Id].Layer))
        {
            if (!C.Statuses[s.Id].Absorbs) { left.Add(s); continue; }
            var used = Math.Min((int)s.Amount, amount);
            amount -= used;
            if (s.Amount > used) left.Add(s with { Amount = s.Amount - used });
        }
        f.SetStatuses(left, S.Now);
    }

    void Tell(Fighter f, StatusEntry e, string source, bool hid) =>
        Emit(source, e.Absorbs ? new WardChanged(f.Name, f.Ward) : new StatusChanged(f.Name, View(S, f.Statuses, e.Id), false), hid);

    /// <summary>One status as a screen shows it: separate burns are one icon with a count.</summary>
    internal static StatusView View(BattleState s, IReadOnlyList<Status> all, string id)
    {
        var mine = all.Where(x => x.Id == id && !x.Immune).ToArray();
        return new StatusView(id, mine.Sum(x => x.Stacks), mine.Select(x => s.RoundsTo(x.Ends)).DefaultIfEmpty(0).Max() is var rounds and > 0 ? rounds : null);
    }

    /// <summary>Lands a tick. A bearer that turns this damage around is healed by it.</summary>
    void TakeTick(Fighter f, Status s, decimal amount, List<Happened> then)
    {
        var tags = TagSet.From(C.Statuses[s.Id].Tag.Tags.Append("Tick"));
        var by = s.By < 0 ? null : S.All[s.By];
        var landed = Through(by, f, null, tags, Way.Tick, amount, s.Id).Amount;
        if (landed < 0) { Heal(f, Rounding.HalfUp(-landed), s.Id); return; }
        var ward = f.Ward;
        Harm(f, Whole(landed), by, tags, s.Id, then, (hp, _, n) => new Tick(f.Name, s.Id, n, hp));
        if (ward != f.Ward) Emit(s.Id, new WardChanged(f.Name, f.Ward));
    }

    void TickAll(Fighter f, Func<StatusEntry, bool> which)
    {
        var due = f.Statuses.Where(s => !s.Immune && which(C.Statuses[s.Id])).ToArray();
        if (due.Length == 0) return;
        var then = new List<Happened>();
        Beat();
        foreach (var s in due)
            if (f.Alive) TakeTick(f, s, s.Amount, then);
        foreach (var h in then) Fire(h);
    }

    /// <summary>It cannot do anything yet.</summary>
    public bool Frozen(Fighter f) => Thaws(f) is not null;

    /// <summary>When it can move again, or null when nothing holds it.</summary>
    int? Thaws(Fighter f) => f.Statuses.Where(s => C.Statuses[s.Id].FreezeAt is var at and > 0 && s.Stacks >= at).Select(s => (int?)s.Ends).Max();

    /// <summary>Time stands still for it, and what it had prepared comes to nothing.</summary>
    void Freeze(Fighter f, int until)
    {
        f.Halt(S.Now, until);
        var lost = S.Marks.Where(m => m.Owner == f.Id && m.From >= 0).ToArray();
        S.Marks = S.Marks.Except(lost).ToArray();
        foreach (var _ in lost) Emit(RuleSource.Thwarted, new Triggered(f.Name, C.NameOf(RuleSource.Thwarted)));
    }

    /// <summary>Takes away whatever has lasted long enough by now.</summary>
    void EndStatuses()
    {
        Beat();
        foreach (var f in S.Living.Where(f => f.Statuses.Any(s => s.Ends > 0 && s.Ends <= S.Now)).ToArray())
        {
            var (was, left) = (f.Statuses, new List<Status>());
            foreach (var s in was)
            {
                var e = C.Statuses[s.Id];
                if (s.Ends == 0 || s.Ends > S.Now) left.Add(s);
                else if (s.Immune) continue;
                // Who was held fast cannot be held again at once.
                else if (e.FreezeAt > 0 && s.Stacks >= e.FreezeAt) left.Add(s with { Stacks = 0, Ends = S.Now + T.Clock.Round, Immune = true });
                else if (e.Stacking == Stacking.Count && s.Stacks > 1) left.Add(s with { Stacks = s.Stacks - 1, Ends = s.Ends + Lasts(e) });
            }
            f.SetStatuses(left, S.Now);
            foreach (var id in was.Where(s => s.Ends > 0 && s.Ends <= S.Now && !s.Immune).Select(s => s.Id).Distinct())
            {
                if (C.Statuses[id].Absorbs) { Emit(id, new WardChanged(f.Name, f.Ward)); continue; }
                var now = View(S, left, id);
                Emit(id, new StatusChanged(f.Name, now.Stacks == 0 ? View(S, was, id) : now, now.Stacks == 0));
            }
        }
    }

    /// <summary>Whatever lasts until this one acts again.</summary>
    void EndGiven(Fighter giver)
    {
        foreach (var f in S.Living.ToArray())
            foreach (var s in f.Statuses.Where(s => s.By == giver.Id && C.Statuses[s.Id].UntilTurn).ToArray()) Lose(f, s.Id, s.Id);
    }
}
