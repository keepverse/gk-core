using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    /// <summary>Plays on until the player has a choice or the battle is over.</summary>
    /// <param name="stop">Lets a forecast end early.</param>
    public void Advance(Func<Fighter, bool>? stop = null)
    {
        while (!Settled())
        {
            if (S.Acting < 0 && !Pass()) continue;
            var f = S.All[S.Acting];
            if (!f.Alive) { S.Acting = -1; continue; }
            if (stop?.Invoke(f) == true) return;
            Begin(f);
            if (Settled()) return;
            if (f.Alive && Pulls(f)) Stray(f);
            else if (f.Alive && f.Side == Side.Warband) return;
            else if (f.Alive) Minds.Act(this, f);
            if (Settled()) return;
            Finish(f);
        }
    }

    /// <summary>Lets time go by until the next thing happens. Of what happens at once, a round ends first, then what has lasted long
    /// enough, and then somebody acts.</summary>
    /// <returns>True when that is somebody's turn.</returns>
    bool Pass()
    {
        var (next, end) = (S.Next(), S.NextEnd());
        var at = Math.Max(S.Now, S.When(next));
        if (S.RoundEnds <= Math.Min(at, end))
        {
            S.Now = S.RoundEnds;
            EndRound();
            if (!Settled()) StartRound();
            return false;
        }
        if (end <= at)
        {
            S.Now = Math.Max(S.Now, end);
            EndStatuses();
            return false;
        }
        (S.Now, S.Acting) = (at, next.Id);
        return true;
    }

    /// <summary>The active actor is done. What it did says how long it takes until it acts again.</summary>
    public void Finish(Fighter f)
    {
        if (f.Alive)
        {
            Fire(new(Moment.ActivationEnd, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));
            Beat();
            if (f.Alive) TakeUp(f);
            f.Plan(Math.Max(T.Clock.Least, (S.Moved && S.StanceOf(f) is null ? T.Clock.Move : 0) + S.Spent), Thaws(f) ?? S.Now - S.Lag(f));
        }
        (f.Begun, f.Held, f.Acted) = (false, false, true);
        // Its side has had its answer: what is suffered from here on is counted anew.
        foreach (var o in S.All.Where(o => o.Side == f.Side)) o.Suffered = 0;
        S.Done.Add(f.Id);
        S.Acting = -1;
    }

    /// <summary>Ends the waiting of an enemy that holds its ground, when the one about to act has a reason.</summary>
    public void Rouse(Fighter f)
    {
        if (!S.Waiting || S.Opening?.Hold is not { } hold) return;
        var enemies = S.Living.Where(o => o.Side == f.Side).ToArray();
        if (S.Round < hold.Round && enemies.All(o => o.Hp == o.MaxHp) && !S.Living.Any(o => Hostile(o, f) && enemies.Any(e => e.Hex.DistanceTo(o.Hex) <= hold.Near))) return;
        S.Waiting = false;
        Beat();
        Emit(S.Opening.Id, new Triggered(f.Name, hold.Call));
    }

    public void Hold(Fighter f)
    {
        f.Held = true;
        f.Plan(T.Clock.Hold, S.Now - S.Lag(f));
        S.Acting = -1;
    }

    void Begin(Fighter f)
    {
        S.Used.RemoveAll(u => !u.Round);
        (S.Moved, S.Mains, S.Quicks, S.Travelled, S.Followed, S.Spent, _fresh) = (false, f.Stats.Mains, 1, 0, false, 0, !f.Begun);
        Beat();
        Emit(RuleSource.Turn, new Turn(f.Name));
        // Whoever holds on does nothing else.
        if (S.StanceOf(f) is not null) (S.Moved, S.Mains, S.Quicks) = (true, 0, 0);
        if (f.Begun) return;
        f.Begun = true;
        EndGiven(f);
        LandMarks(f);
        if (Living(f)) Fire(new(Moment.ActivationStart, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));
    }

    bool Living(Fighter f) => f.Alive && Winner() == Outcome.None;

    public void StartRound()
    {
        S.Round++;
        S.Used.Clear();
        S.Done.Clear();
        Beat();
        Emit(RuleSource.Round, new RoundStart(S.Round));
        foreach (var a in S.Arrivals.Where(a => a.Round == S.Round)) Arrive(a);
        S.Arrivals = S.Arrivals.Where(a => a.Round > S.Round).ToArray();
    }

    /// <summary>Somebody is on the field now.</summary>
    public void Begins(Fighter f) => Fire(new(Moment.Begins, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));

    void Arrive(Arrival a)
    {
        var at = Enumerable.Range(0, S.Field.Count).Where(i => S.At(i) is null && !S.Grounds[i].BlocksMove)
            .OrderBy(i => S.Field.Hexes[i].DistanceTo(a.At)).ThenBy(i => i).First();
        var f = new Fighter(S.Rules, S.Field, S.All.Count, a.Name, a.Build, at, S.Twists);
        f.Plan(T.Clock.First, S.Now);
        S.All.Add(f);
        Begins(f);
        Beat();
        Emit(S.Twists.First(id => C.Twists[id].Late is not null), new Arrived(f.Name, f.Hex));
    }

    void EndRound()
    {
        Beat();
        Emit(RuleSource.Round, new RoundEnd(S.Round));
        // Nobody burns more often for being quick, or heals more often.
        foreach (var f in S.Living.ToArray())
        {
            if (Living(f)) Wash(f);
            if (Living(f)) TickAll(f, e => e.StartTick > 0);
            if (Living(f)) Kindle(f);
            if (Living(f)) Breathe(f);
            if (Living(f)) Fire(new(Moment.RoundEnd, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));
        }
        if (Winner() != Outcome.None) return;
        EndRoundGround();
        // Who has only thieves left to see off is not beaten: that ends when they are gone.
        if (S.Round < T.Rounds || S.All.Where(f => f.Stands).All(f => f.Side == Side.Warband || S.BorneBy(f).Any())) return;
        S.Outcome = Outcome.Lost;
        Emit(RuleSource.Rounds, new Ended("lost"));
    }

    void CoolStilled()
    {
        foreach (var f in S.Living.Where(f => f.Cooldowns.Any(c => c.Falls > 0)))
            f.Cooldowns = f.Cooldowns.Select(c => c with { Falls = Math.Max(0, c.Falls - 1) }).ToArray();
    }

    Outcome Winner() => !S.All.Any(f => f.Stands && f.Side == Side.Enemy) ? Outcome.Won : !S.All.Any(f => f.Stands && f.Side == Side.Warband) ? Outcome.Lost : Outcome.None;

    /// <summary>True once the battle is over. Both sides falling together is a win.</summary>
    public bool Settled()
    {
        if (S.Outcome != Outcome.None) return true;
        if ((S.Outcome = Winner()) == Outcome.None) return false;
        Beat();
        Emit(RuleSource.Battle, new Ended(S.Outcome == Outcome.Won ? "won" : "lost"));
        return true;
    }
}
