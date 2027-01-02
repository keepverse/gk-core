using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    /// <summary>A skill, or a free Strike, landing on hexes. Everyone is hit in the same moment; pushes follow,
    /// then whatever it triggers.</summary>
    /// <param name="friends">It cannot tell them apart.</param>
    void Blow(Fighter by, Ability a, IReadOnlyList<int> area, decimal scale, string source, bool noPush = false, bool friends = false)
    {
        var then = new List<Happened>();
        var (hit, missed) = (new List<Fighter>(), new List<Fighter>());
        Beat();
        foreach (var hex in area)
        {
            var target = S.At(hex) is { } o && o != by && (friends || Hostile(by, o)) ? InPlaceOf(o) : null;
            if (target is not null)
            {
                hit.Add(target);
                if (!Land(by, a, target, scale, source, then)) missed.Add(target);
            }
            React(by, a, hex, target, scale, source, then);
        }
        for (var i = 0; i < a.Chains && hit.Count > 0; i++)
        {
            var from = hit[^1].Hex;
            var next = S.Living.Where(o => Hostile(by, o) && !hit.Contains(o) && o.Hex.DistanceTo(from) <= T.ChainReach)
                .OrderBy(o => o.Hex.DistanceTo(from)).ThenBy(o => o.Hp).ThenBy(o => o.Id).FirstOrDefault();
            if (next is null) break;
            Beat();
            next = InPlaceOf(next);
            hit.Add(next);
            if (!Land(by, a, next, scale, source, then)) missed.Add(next);
            React(by, a, next.At, next, scale, source, then);
        }
        if (!noPush)
            foreach (var target in hit.Where(t => t.Alive && !missed.Contains(t))) Push(by, a, target, scale, source, then);
        foreach (var h in then) Fire(h);
    }

    /// <summary>Sends harm through the steps of the pack.</summary>
    /// <returns>What it comes to, before it is rounded.</returns>
    Harming Through(Fighter? by, Fighter on, Ability? with, TagSet tags, Way comes, decimal amount, string source)
    {
        var blow = new Harming(S, by, on, with, tags, comes, amount, _fate, status => Lose(on, status, source));
        C.Blows.Take(blow);
        return blow;
    }

    /// <summary>What one would take of the other with this, wherever they stand.</summary>
    public static int Weigh(BattleState s, Fighter by, Ability a, Fighter on)
    {
        var blow = new Harming(s, by, on, a, a.Tags, Way.Hit, a.Damage, new Guess());
        s.Content.Blows.Take(blow);
        return Whole(blow.Amount * (1 - StopsOf(s, on, by, a.Tags)));
    }

    /// <summary>Whoever is struck feels it.</summary>
    static int Whole(decimal amount) => Math.Max(1, Rounding.HalfUp(amount));

    /// <summary>Who takes a hit meant for this one: it, or whoever stands in for it.</summary>
    Fighter InPlaceOf(Fighter meant)
    {
        var (who, why) = S.InPlaceOf(meant);
        if (why is not null) Emit(why, new Triggered(who.Name, C.NameOf(why)));
        return who;
    }

    /// <summary>Damage and statuses of one hit.</summary>
    /// <param name="carried">It came through the ground, so it is nobody's hit: no Hit or HitTaken.</param>
    /// <returns>False when nothing of it reached this one.</returns>
    bool Land(Fighter by, Ability a, Fighter target, decimal scale, string source, List<Happened> then, bool carried = false)
    {
        var had = target.Statuses;
        var distance = by.Hex.DistanceTo(target.Hex);
        var blow = Through(by, target, a, a.Tags, Way.Hit, a.Damage * scale, source);
        foreach (var (who, moment) in blow.Answers) then.Add(new(moment, who, who == by ? target : by, a.Tags, who == by ? target.At : by.At, distance, 0, had));
        if (blow.Missed)
        {
            Emit(source, new Hit(target.Name, by.Name, 0, target.Hp, target.Ward, a.Tags.Tags, blow.Why));
            return false;
        }
        Feels(target, by);
        var health = target.Hp;
        var landed = Stop(target, by, a.Tags, Whole(blow.Amount));
        if (!carried) landed = StepIn(target, by, a, landed, then);
        if (landed == 0) return false;
        var dealt = Harm(target, landed, by, a.Tags, source, then, (hp, ward, amount) => new Hit(target.Name, by.Name, amount, hp, ward, a.Tags.Tags, blow.Why) { Odds = blow.Odds });

        if (by.Alive && a.Skill.Leech + by.Stats.Share("leech", a.Tags) is > 0 and var leech && Rounding.HalfUp((health - target.Hp) * leech / 100) is > 0 and var drunk) Heal(by, drunk, source, spill: false);
        // It is no blow of its own: no step changes it, and nothing of it comes back again.
        if (by.Alive && blow.BackWhy is { } why && Rounding.HalfUp((health - target.Hp) * blow.Back / 100) is > 0 and var back)
            Harm(by, back, target, a.Tags, why, then, (hp, ward, amount) => new Hit(by.Name, target.Name, amount, hp, ward, a.Tags.Tags, Array.Empty<string>()));

        if (target.Alive)
        {
            if (a.Skill.Status is { } own) Gain(target, C.Statuses[own], 1, StrengthOf(C.Statuses[own], by, target, a.StatusFactor), by.Id, source);
            foreach (var e in C.Elements.All)
                if (e.Status is { } status && a.Tags.Has(e.Id))
                    Gain(target, C.Statuses[status], a.Skill.Stacks, StrengthOf(C.Statuses[status], by, target, a.StatusFactor), by.Id, source);
        }
        if (carried) return true;
        then.Add(new(Moment.Hit, by, target, a.Tags, target.At, distance, dealt, had));
        then.Add(new(Moment.HitTaken, target, by, a.Tags, by.At, distance, dealt, by.Statuses));
        return true;
    }

    /// <summary>A blow or a body is about to meet it.</summary>
    void Feels(Fighter f, Fighter by) => Fire(new(Moment.Touched, f, by, TagSet.Any, f.At, f.Hex.DistanceTo(by.Hex), 0, by.Statuses));

    /// <summary>Every loss of health goes through here: shared out, then Ward, then bodies.</summary>
    /// <returns>What it really took, Ward included.</returns>
    int Harm(Fighter target, int amount, Fighter? by, TagSet tags, string source, List<Happened> then, Func<int, int, int, BattleEvent> tell, bool sharing = true)
    {
        var friends = sharing && target.Stats.Shared > 0 ? S.Living.Where(f => f.Side == target.Side && f.Id != target.Id).ToArray() : Array.Empty<Fighter>();
        var away = friends.Length > 0 ? Rounding.HalfUp(amount * target.Stats.Shared / 100) : 0;
        amount -= away;

        var had = target.Statuses;
        var ward = target.Ward;
        var wear = WearOf(target, by, tags);
        var absorbed = ward == 0 ? 0 : Math.Min(amount, Math.Max(1, (int)(ward / wear)));
        if (absorbed > 0) Absorb(target, Math.Min(ward, Math.Max(1, Rounding.HalfUp(absorbed * wear))));
        var bodies = target.Bodies;
        var lost = Math.Min(target.Hp, amount - absorbed);
        target.Hp -= lost;
        target.Suffered += lost;
        Emit(source, tell(target.Hp, target.Ward, amount));

        if (target.Bodies < bodies)
        {
            Emit(source, new BodyFell(target.Name, target.Bodies));
            for (var i = target.Bodies; i < bodies; i++) CoolStilled();
            if (target.Fell) Falls(target, source);
            if (by is not null && Hostile(by, target))
                then.Add(new(Moment.BodyFell, by, target, tags, target.At, by.Hex.DistanceTo(target.Hex), lost, had));
        }
        if (away > 0)
        {
            var giver = target.Stats.Actor.Explain("shared", TagSet.Any).First().Source;
            var each = Rounding.HalfUp((decimal)away / friends.Length);
            foreach (var f in friends.Where(_ => each > 0))
                Harm(f, each, by, tags, giver, then, (hp, w, n) => new Hit(f.Name, null, n, hp, w, Array.Empty<string>(), Array.Empty<string>()), sharing: false);
        }
        return lost + absorbed;
    }

    /// <summary>What a Ward loses for each point it stops. It is never for nothing, and never ruinous.</summary>
    static decimal WearOf(Fighter target, Fighter? by, TagSet tags) => Math.Clamp((1 + Math.Max(0, by?.Stats.Share("sunder", tags) ?? 0) / 50) / (1 + Math.Max(0, target.Stats.Share("toughness", tags)) / 50), 0.1m, 3);

    /// <summary>Nothing it did or held lasts longer than it does.</summary>
    void Falls(Fighter f, string source)
    {
        Emit(source, new ActorFell(f.Name));
        S.Marks = S.Marks.Where(m => m.Owner != f.Id).ToArray();
        LeaveBehind(f);
        LeaveLeaderless(f);
        EndGiven(f);
    }

    /// <summary>Somebody with a name stands again, with nothing left of what ailed them, and those they led know it.</summary>
    void GetUp(Fighter f, Ability a)
    {
        f.SetStatuses(Array.Empty<Status>(), S.Now);
        (f.Hp, f.GotUp, f.Begun, f.Held) = (Math.Max(1, Rounding.HalfUp(f.MaxHp * a.Skill.Raises / 100)), true, false, false);
        f.Plan(T.Clock.Main, S.Now - S.Lag(f));
        Emit(a.Id, new StoodUp(f.Name, f.Hex, f.Hp));
        foreach (var o in S.Living.Where(o => o.IsManagedBy(f) && o.Statuses.Any(s => s.Id == T.Control.Leaderless && s.By == f.Id)).ToArray()) Lose(o, T.Control.Leaderless, a.Id);
    }

    /// <summary>It mends the wounded body of a stack and never raises the dead.</summary>
    void Heal(Fighter f, int amount, string source, bool spill = true)
    {
        var healed = Math.Min(amount, f.Wound);
        if (f.Alive && healed > 0)
        {
            f.Hp += healed;
            Emit(source, new Healed(f.Name, healed, f.Hp, f.Bodies));
        }
        if (spill) Spill(f, amount, (t, n) => Heal(t, n, source, spill: false));
    }

    void Spill(Fighter f, int amount, Action<Fighter, int> give)
    {
        if (f.Stats.Share("spill") is var share and > 0)
            foreach (var t in S.Living.Where(t => t.Side == f.Side && t.IsManagedBy(f)).ToArray())
                give(t, Rounding.HalfUp(amount * share / 100));
    }
}
