using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Nobody sends the king out first: a stack beside its leader may take a blow for them.</summary>
internal sealed partial class Resolver
{
    /// <summary>Lets somebody step in, if there is reason and anybody fit for it.</summary>
    /// <param name="amount">What is about to land on the leader.</param>
    /// <returns>What still does.</returns>
    int StepIn(Fighter leader, Fighter by, Ability a, int amount, List<Happened> then)
    {
        if (!leader.Lone) return amount;
        foreach (var rule in C.Blows.Guards)
        {
            if (rule.Past is { } past && a.Tags.Has(past)) continue;
            if ((leader.Suffered + Math.Min(leader.Hp, amount - leader.Ward)) * 100 <= leader.MaxHp * rule.Above) continue;
            var (used, ready) = leader.Guarded(rule.Id);
            if (used >= Math.Min(rule.Most, rule.Uses + Rounding.HalfUp(leader.Stats.Share("guards"))) || S.Now < ready) continue;
            var onLeader = Weigh(S, by, a, leader);
            var best = S.Beside(leader).Where(g => g.Side == leader.Side && g.IsManagedBy(leader) && g != by && !Frozen(g) && !g.Stats.Is("Reeling") && !g.Stats.Is("Blind") && g.Stats.Control >= T.Control.Late)
                .Select(g => (Who: g, Blow: (decimal)amount * Weigh(S, by, a, g) / onLeader)).Select(x => (x.Who, x.Blow, Part: PartOf(rule, x.Who, x.Blow)))
                .OrderByDescending(x => x.Part).ThenBy(x => x.Who.Id).FirstOrDefault();
            if (best.Who is null || best.Part * 100 < rule.Least) continue;
            leader.Guard(rule.Id, used + 1, S.Now + (int)(rule.Pause * T.Clock.Round));
            Emit(rule.Id, new Triggered(best.Who.Name, rule.Word.Name));
            Feels(best.Who, by);
            Harm(best.Who, Whole(best.Blow * best.Part), by, a.Tags, rule.Id, then, (hp, ward, n) => new Hit(best.Who.Name, by.Name, n, hp, ward, a.Tags.Tags, Array.Empty<string>()));
            return Math.Max(0, amount - Rounding.HalfUp(amount * best.Part));
        }
        return amount;
    }

    /// <summary>The part of a blow these bodies stop: as many as find room, each by what it can bear of it and then by that again. So they never
    /// stop more than they can pay for with their lives.</summary>
    static decimal PartOf(GuardRule rule, Fighter guard, decimal blow)
    {
        if (blow <= 0) return 0;
        var bears = guard.Stats.BodyHp / blow;
        return new[] { 1, Math.Min(rule.Bodies, guard.Bodies) * bears * bears, guard.Hp / blow }.Min();
    }
}
