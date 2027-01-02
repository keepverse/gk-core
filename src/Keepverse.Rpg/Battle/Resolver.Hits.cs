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
        var hit = new List<Fighter>();
        Beat();
        foreach (var hex in area)
        {
            var target = S.At(hex) is { } o && o != by && (friends || Hostile(by, o)) ? InPlaceOf(o) : null;
            if (target is not null)
            {
                hit.Add(target);
                Land(by, a, target, scale, source, then);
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
            Land(by, a, next, scale, source, then);
            React(by, a, next.At, next, scale, source, then);
        }
        if (!noPush)
            foreach (var target in hit.Where(t => t.Alive)) Push(by, a, target, scale, source, then);
        foreach (var h in then) Fire(h);
    }

    /// <summary>What one body's damage comes to from this stack, through that armour.</summary>
    public static int Lands(Fighter by, Fighter target, decimal damage)
    {
        var through = Math.Max(damage * by.LeastShare, damage - target.Stats.Armour);
        return Math.Max(1, Rounding.HalfUp(through * by.Blows(target)));
    }

    /// <summary>Who takes a hit meant for this one: it, or whoever stands in for it.</summary>
    Fighter InPlaceOf(Fighter meant)
    {
        var (who, why) = S.InPlaceOf(meant);
        if (why is not null) Emit(why, new Triggered(who.Name, C.NameOf(why)));
        return who;
    }

    /// <summary>Damage and statuses of one hit.</summary>
    /// <param name="carried">It came through the ground, so it is nobody's hit: no Hit or HitTaken.</param>
    void Land(Fighter by, Ability a, Fighter target, decimal scale, string source, List<Happened> then, bool carried = false)
    {
        var had = target.Statuses;
        var distance = by.Hex.DistanceTo(target.Hex);
        var boosts = new List<string>();
        var damage = a.Damage * scale * target.Stats.Taken(a.Tags);

        if (by == S.Current && by.Stats.Share("momentum") is var momentum and > 0 && S.Travelled > 0)
        {
            damage *= 1 + momentum / 100 * Math.Min(S.Travelled, T.MomentumHexes);
            boosts.Add(RuleSource.Momentum);
        }
        if (a.Pincer > 0 && S.Living.Any(f => f.Side == by.Side && f.Id != by.Id && S.Adjacent(f, target) && !S.Adjacent(f, by)))
        {
            damage *= 1 + a.Pincer / 100;
            boosts.Add(RuleSource.Pincer);
        }
        foreach (var s in had.Where(s => C.Statuses[s.Id] is { HitMore: > 0 } e && !s.Immune && !e.Tag.Covers(a.Tags)))
        {
            damage *= 1 + s.Amount / 100;
            boosts.Add(s.Id);
            Lose(target, s.Id, source);
        }
        var shelter = S.Beside(target).Where(f => f.Side == target.Side).Select(f => f.Stats.Shelter).DefaultIfEmpty(0).Max();
        damage *= 1 - shelter / 100;
        var ground = S.Grounds[target.At];
        if (ground.Cover != 0 && a.Ranged && distance >= ground.CoverFrom)
        {
            damage *= 1 - ground.Cover / 100;
            if (ground.Cover < 0) boosts.Add(ground.Id);
        }

        if (target.Stats.Actor.Applied.FirstOrDefault(c => c.Gives is Gift.Tag { Value: "Reeling" }) is { } reeling) boosts.Add(reeling.Source);
        if (by.Reaching(target) < by.Bodies) boosts.Add(RuleSource.Crowd);
        var total = Lands(by, target, damage);
        var dealt = Harm(target, total, by, a.Tags, source, then, (hp, ward, amount) => new Hit(target.Name, by.Name, amount, hp, ward, a.Tags.Tags, boosts));

        if (target.Alive)
        {
            if (a.Skill.Status is { } own) Gain(target, C.Statuses[own], 1, StrengthOf(C.Statuses[own], by, target, a.StatusFactor), by.Id, source);
            foreach (var e in C.Elements.All)
                if (e.Status is { } status && a.Tags.Has(e.Id))
                    Gain(target, C.Statuses[status], a.Skill.Stacks, StrengthOf(C.Statuses[status], by, target, a.StatusFactor), by.Id, source);
        }
        if (carried) return;
        then.Add(new(Moment.Hit, by, target, a.Tags, target.At, distance, dealt, had));
        then.Add(new(Moment.HitTaken, target, by, a.Tags, by.At, distance, dealt, by.Statuses));
    }

    /// <summary>Every loss of health goes through here: shared out, then Ward, then bodies.</summary>
    /// <returns>What it really took, Ward included.</returns>
    int Harm(Fighter target, int amount, Fighter? by, TagSet tags, string source, List<Happened> then, Func<int, int, int, BattleEvent> tell, bool sharing = true)
    {
        var friends = sharing && target.Stats.Shared > 0 ? S.Living.Where(f => f.Side == target.Side && f.Id != target.Id).ToArray() : Array.Empty<Fighter>();
        var away = friends.Length > 0 ? Rounding.HalfUp(amount * target.Stats.Shared / 100) : 0;
        amount -= away;

        var had = target.Statuses;
        var ward = target.Ward;
        var absorbed = Math.Min(ward, amount);
        if (absorbed > 0) Absorb(target, absorbed);
        var bodies = target.Bodies;
        var lost = Math.Min(target.Hp, amount - absorbed);
        target.Hp -= lost;
        Emit(source, tell(target.Hp, target.Ward, amount));

        if (target.Bodies < bodies)
        {
            Emit(source, new BodyFell(target.Name, target.Bodies));
            for (var i = target.Bodies; i < bodies; i++) CoolStilled();
            if (target.Fell)
            {
                Emit(source, new ActorFell(target.Name));
                S.Marks = S.Marks.Where(m => m.Owner != target.Id).ToArray();
                LeaveBehind(target);
                LeaveLeaderless(target);
                EndGiven(target);
            }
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
