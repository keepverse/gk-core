using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    /// <summary>How strong a status is when this fighter causes it.</summary>
    static decimal StrengthOf(StatusEntry e, Fighter by, Fighter on, decimal factor) =>
        e.HitMore > 0 ? Math.Min(e.HitMoreMax, e.HitMore * factor) : (e.StartTick + e.HexTick) * by.Stats.Power * factor * by.Blows(on);

    void Gain(Fighter f, StatusEntry e, int stacks, decimal amount, int by, string source)
    {
        // Whoever is losing a turn already loses that one, and not a later one instead.
        if (!f.Alive || f.Statuses.Any(s => s.Id == e.Id && (s.Immune || e.FreezeAt > 0 && s.Stacks >= e.FreezeAt))) return;
        var most = f.Stats.MostStacks(e);
        var gained = new Status(e.Id, 1, amount, e.Turns, e.Rounds > 0 ? S.Round + e.Rounds : 0, f == S.Current, by);
        var all = f.Statuses.ToList();
        var mine = all.Where(s => s.Id == e.Id).ToArray();
        switch (e.Stacking)
        {
            case Stacking.Count:
                all.RemoveAll(s => s.Id == e.Id);
                all.Add(gained with { Stacks = Math.Min(most, stacks + mine.Sum(s => s.Stacks)), Fresh = gained.Fresh || mine.Any(s => s.Fresh) });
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
                    if (mine.Length >= most) all.Remove(mine.OrderBy(s => s.Amount * s.Turns).First());
                    all.Add(gained);
                }
                break;
        }
        f.SetStatuses(all);
        Tell(f, e, source);
    }

    /// <summary>Ward is a status, but everyone receives it the same way: a whole number, and the troops' part.</summary>
    void GiveWard(Fighter f, StatusEntry e, int amount, int by, string source, bool spill = true)
    {
        if (amount <= 0) return;
        Gain(f, e, 1, amount, by, source);
        if (spill) Spill(f, amount, (t, n) => GiveWard(t, e, n, by, source, spill: false));
    }

    void Lose(Fighter f, string status, string source)
    {
        if (!f.Statuses.Any(s => s.Id == status && !s.Immune)) return;
        var was = f.Statuses;
        f.SetStatuses(was.Where(s => s.Id != status || s.Immune).ToArray());
        if (C.Statuses[status].Absorbs) Emit(source, new WardChanged(f.Name, 0));
        else Emit(source, new StatusChanged(f.Name, View(was, status), true));
    }

    void Absorb(Fighter f, int amount)
    {
        var left = new List<Status>();
        foreach (var s in f.Statuses)
        {
            if (!C.Statuses[s.Id].Absorbs) { left.Add(s); continue; }
            var used = Math.Min((int)s.Amount, amount);
            amount -= used;
            if (s.Amount > used) left.Add(s with { Amount = s.Amount - used });
        }
        f.SetStatuses(left);
    }

    void Tell(Fighter f, StatusEntry e, string source) =>
        Emit(source, e.Absorbs ? new WardChanged(f.Name, f.Ward) : new StatusChanged(f.Name, View(f.Statuses, e.Id), false));

    /// <summary>One status as a screen shows it: separate burns are one icon with a count.</summary>
    internal static StatusView View(IReadOnlyList<Status> all, string id)
    {
        var mine = all.Where(s => s.Id == id && !s.Immune).ToArray();
        return new StatusView(id, mine.Sum(s => s.Stacks), mine.Select(s => s.Turns).DefaultIfEmpty(0).Max() is var turns and > 0 ? turns : null);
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

    public bool Frozen(Fighter f) => f.Statuses.Any(s => C.Statuses[s.Id].FreezeAt is var at and > 0 && s.Stacks >= at && !s.Fresh);

    /// <summary>The end of its activation: one turn less of everything it did not gain just now.</summary>
    void AgeStatuses(Fighter f)
    {
        var left = new List<Status>();
        foreach (var s in f.Statuses)
        {
            var e = C.Statuses[s.Id];
            if (s.Until > 0) left.Add(s);
            else if (e.UntilTurn) left.Add(s with { Fresh = false });
            else if (s.Fresh) left.Add(s with { Fresh = false });
            else if (e.FreezeAt > 0 && s.Stacks >= e.FreezeAt) left.Add(s with { Stacks = 0, Turns = 1, Immune = true });
            else if (e.Stacking == Stacking.Count && !s.Immune) { if (s.Stacks > 1) left.Add(s with { Stacks = s.Stacks - 1 }); }
            else if (s.Turns > 1) left.Add(s with { Turns = s.Turns - 1 });
        }
        var was = f.Statuses;
        f.SetStatuses(left);
        foreach (var id in was.Where(s => s.Until == 0 && !s.Immune).Select(s => s.Id).Distinct())
        {
            var (before, now) = (View(was, id), View(left, id));
            if (now.Stacks == 0) Emit(id, new StatusChanged(f.Name, before, true));
            else if (now != before) Emit(id, new StatusChanged(f.Name, now, false));
        }
    }

    /// <summary>Whatever lasts until this one acts again.</summary>
    void EndGiven(Fighter giver)
    {
        foreach (var f in S.Living.ToArray())
            foreach (var s in f.Statuses.Where(s => s.By == giver.Id && C.Statuses[s.Id].UntilTurn).ToArray()) Lose(f, s.Id, s.Id);
    }

    void EndRoundStatuses()
    {
        foreach (var f in S.Living)
            foreach (var s in f.Statuses.Where(s => s.Until > 0 && s.Until <= S.Round).ToArray()) Lose(f, s.Id, s.Id);
    }
}
