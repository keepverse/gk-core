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
            if (S.Turn >= S.Strip.Count)
            {
                if (S.Round > 0) EndRound();
                if (!Settled()) StartRound();
                continue;
            }
            var f = S.All[S.Strip[S.Turn]];
            if (!f.Alive) { S.Turn++; continue; }
            if (stop?.Invoke(f) == true) return;
            var acts = Begin(f);
            if (Settled()) return;
            if (acts && f.Side == Side.Warband) return;
            if (acts) Minds.Act(this, f);
            if (Settled()) return;
            Finish(f);
        }
    }

    /// <summary>The active actor is done; its statuses and cooldowns move on.</summary>
    public void Finish(Fighter f)
    {
        if (f.Alive)
        {
            Fire(new(Moment.ActivationEnd, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));
            Beat();
            AgeStatuses(f);
            f.Cooldowns = f.Cooldowns.Select(c => c.Fresh ? c with { Fresh = false } : f.Stats.Is("Stilled") ? c : c with { Left = c.Left - 1 }).Where(c => c.Left > 0).ToArray();
        }
        S.Turn++;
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
        S.Strip.RemoveAt(S.Turn);
        S.Strip.Add(f.Id);
    }

    /// <returns>False when it cannot act.</returns>
    bool Begin(Fighter f)
    {
        S.Used.RemoveAll(u => !u.Round);
        (S.Moved, S.Mains, S.Quicks, S.Travelled) = (false, f.Stats.Mains, 1, 0);
        Beat();
        Emit(RuleSource.Turn, new Turn(f.Name));
        if (!f.Begun)
        {
            f.Begun = true;
            LandMarks(f);
            if (Living(f)) Wash(f);
            if (Living(f)) TickAll(f, e => e.StartTick > 0);
            if (Living(f)) Kindle(f);
            if (Living(f)) Fire(new(Moment.ActivationStart, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));
        }
        return f.Alive && !Frozen(f);
    }

    bool Living(Fighter f) => f.Alive && Winner() == Outcome.None;

    void LandMarks(Fighter f)
    {
        var due = S.Marks.Where(m => m.Owner == f.Id).ToArray();
        S.Marks = S.Marks.Where(m => m.Owner != f.Id).ToArray();
        foreach (var m in due)
        {
            var a = f.Stats.Ability(m.Skill);
            Beat();
            Emit(a.Id, new Acted(f.Name, a.Id, a.Tags.Tags, S.Field.Hexes[m.Hexes[0]], m.Hexes.Select(i => S.Field.Hexes[i]).ToArray()));
            Blow(f, a, m.Hexes, 1, a.Id);
        }
    }

    public void StartRound()
    {
        S.Round++;
        S.Turn = 0;
        S.Used.Clear();
        Beat();
        Emit(RuleSource.Round, new RoundStart(S.Round));
        foreach (var a in S.Arrivals.Where(a => a.Round == S.Round)) Arrive(a);
        S.Arrivals = S.Arrivals.Where(a => a.Round > S.Round).ToArray();
        foreach (var f in S.All) (f.Begun, f.Held) = (false, false);
        S.Strip.Clear();
        S.Strip.AddRange(S.NextOrder());
    }

    void Arrive(Arrival a)
    {
        var at = Enumerable.Range(0, S.Field.Count).Where(i => S.At(i) is null && !S.Grounds[i].BlocksMove)
            .OrderBy(i => S.Field.Hexes[i].DistanceTo(a.At)).ThenBy(i => i).First();
        var f = new Fighter(S.Rules, S.Field, S.All.Count, a.Name, a.Build, at, S.Twists);
        S.All.Add(f);
        Beat();
        Emit(S.Twists.First(id => C.Twists[id].Late is not null), new Arrived(f.Name, f.Hex));
    }

    void EndRound()
    {
        EndRoundGround();
        EndRoundStatuses();
        if (S.Round >= T.Rounds) S.Outcome = Outcome.Lost;
        else return;
        Emit(RuleSource.Rounds, new Ended("lost"));
    }

    void CoolStilled()
    {
        foreach (var f in S.Living.Where(f => f.Cooldowns.Count > 0 && f.Stats.Is("Stilled")))
            f.Cooldowns = f.Cooldowns.Select(c => c with { Left = c.Left - 1 }).Where(c => c.Left > 0).ToArray();
    }

    Outcome Winner() => !S.Living.Any(f => f.Side == Side.Enemy) ? Outcome.Won : !S.Living.Any(f => f.Side == Side.Warband) ? Outcome.Lost : Outcome.None;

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
