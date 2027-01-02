namespace Keepverse.Rpg;

/// <summary>What somebody who holds a stance does when nobody orders it: hold on, or let go and give back.</summary>
internal static class Stances
{
    /// <returns>False when it holds nothing, and has its turn as ever.</returns>
    public static bool Act(Resolver real, Fighter who)
    {
        if (real.S.StanceOf(who) is not { } held) return false;
        var s = real.S.SeenBy(who.Side);
        var f = s.All[who.Id];
        var rule = s.Content.Statuses[held.Id].Stance!;
        var free = new Resolver(s.Copy());
        free.Release(free.S.All[f.Id], null);
        // What it would suffer more without it, against what the blow is worth.
        var risk = (Minds.Exposed(free.S, free.S.All[f.Id]) - Minds.Exposed(s, f)) * s.Content.Tuning.MindOutlook;
        var harder = 1 + Math.Min(rule.Most, rule.Riposte * held.Amount) / 100;
        var best = Battle.Ripostes(s).Select(h => (At: h, Worth: Minds.Share(s, f, f.Stats.Ability(f.Stats.Strike!), s.At(s.Field.IndexOf(h))!) * harder)).OrderByDescending(x => x.Worth).ThenBy(x => s.Field.IndexOf(x.At)).FirstOrDefault();
        var spent = f.Fills.By[rule.Pool];
        // Nobody waits behind a guard for who does not come, and one about to break is worth more let go.
        if (best.Worth > risk || risk <= 0 || spent.Left <= rule.EachRound * 2) real.Release(who, best.Worth > 0 ? s.Field.IndexOf(best.At) : null);
        return true;
    }
}
