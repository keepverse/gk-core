using Keepverse.Rpg;

namespace Keepverse.Balance;

/// <summary>A player who takes whatever looks best right now. It sees the board and its own options, and never
/// looks at what the enemy will answer, so a thinking player should do better.</summary>
static class Greedy
{
    public static BattleCommand Choose(BattleState s) => Choose(s, null);

    /// <param name="also">What else it cares for, in the worth of a percent of somebody's health.</param>
    public static BattleCommand Choose(BattleState s, Func<BattleState, decimal>? also)
    {
        decimal Value(BattleState of) => Greedy.Value(of) + (also?.Invoke(of) ?? 0);
        // Who cannot pay for a Strike gets their breath back, as anybody would.
        if (Spent(s) is { } rest) return rest;
        var (best, bestValue) = (BattleCommand.End, Value(s));
        foreach (var c in Sensible(s, leaps: true))
        {
            var next = Battle.Imagine(s, c).State;
            var value = Value(next) + 0.01m;
            if (c.Do == "move" && next.Outcome == Outcome.None && next.Current?.Id == s.Current!.Id)
                foreach (var then in Sensible(next, leaps: false)) value = Math.Max(value, Value(Battle.Imagine(next, then).State));
            if (value > bestValue) (best, bestValue) = (c, value);
        }
        return best;
    }

    static BattleCommand? Spent(BattleState s) => s.Current is { } f && f.Stats.Strike is { } id && f.Stats.Ability(id).Costs.Any(c => c.Pool.Is is null && c.Amount > f.Fills.By[c.Pool.Id].Left)
        ? Battle.Legal(s).FirstOrDefault(c => c.Do == "skill" && f.Stats.Ability(c.Skill!).Costs.Any(x => x.Amount < 0)) : null;

    static IEnumerable<BattleCommand> Sensible(BattleState s, bool leaps) => Battle.Legal(s).Where(c => c.Do == "move" || c.Do == "skill" && Worth(s, c, leaps));

    /// <summary>An area on nobody is legal and never worth a look. A leap is weighed on its own, not after every move.</summary>
    static bool Worth(BattleState s, BattleCommand c, bool leaps) => s.Content.Skills[c.Skill!].Shape switch
    {
        Shape.Arc or Shape.Line => s.At(s.Field.IndexOf(c.At!.Value)) is { } f && f.Side == Side.Enemy,
        Shape.Leap or Shape.Walk => leaps,
        Shape.Ground => leaps && s.Living.Any(f => f.Side == Side.Enemy && f.Hex.DistanceTo(c.At!.Value) <= 1),
        _ => true,
    };

    static decimal Value(BattleState s)
    {
        if (s.Outcome == Outcome.Won) return 1_000_000 + s.Living.Sum(f => f.Hp);
        decimal value = 0;
        var foes = s.Living.Where(f => f.Side == Side.Enemy).ToArray();
        foreach (var f in s.Living)
        {
            var health = 100m * (f.Hp + f.Ward * 0.6m) / f.MaxHp;
            var strength = Threat(f);
            var worth = f.Side == Side.Enemy ? strength * 2 + 20 + f.Hp : f.Lone ? health * 2 + 60 : health + 20 * f.Bodies;
            foreach (var x in f.Statuses.Where(x => x.Stacks > 0))
            {
                var e = s.Content.Statuses[x.Id];
                var harm = e.StartTick > 0 ? Math.Min(f.Hp, x.Amount * s.Ticks(x)) : e.FreezeAt > 0 ? (x.Stacks >= e.FreezeAt ? strength * 2 : x.Stacks) : e.HitMore > 0 ? strength * x.Amount / 400 : e.Bad ? 3 : 0;
                worth -= f.Side == Side.Enemy ? harm : harm * 100 / f.MaxHp * 2;
            }
            value += f.Side == Side.Enemy ? -worth : worth;
            if (f.Side == Side.Warband)
            {
                // What waits for the enemy is worth the enemies it can wait for.
                var coming = foes.Count(o => o.Hex.DistanceTo(f.Hex) is > 1 and var d && d <= o.Stats.Move + 1 && o.Stats.Ability(o.Stats.Strike!).Range == 1);
                foreach (var e in f.Statuses.Select(x => s.Content.Statuses[x.Id]).Where(e => e.UntilTurn && !e.Bad)) value += e.Redirects ? f.Lone && coming > 0 ? 12 : 0 : 12 * coming;
                value += 15 * s.Marks.Where(m => m.Owner == f.Id).Sum(m => foes.Count(o => m.Hexes.Contains(o.At)));
            }
            if (f.Side == Side.Warband && foes.Length > 0)
            {
                var reach = f.Stats.Strike is { } id ? f.Stats.Ability(id).Range : 1;
                // Standing where many can strike next is a risk it can see without working out who will.
                value -= foes.Where(o => o.Hex.DistanceTo(f.Hex) <= o.Stats.Move + o.Stats.Ability(o.Stats.Strike!).Range).Sum(o => Threat(o)) * 40 / f.MaxHp * (f.Lone ? 2 : 1);
                value -= 2 * Math.Max(0, foes.Min(o => o.Hex.DistanceTo(f.Hex)) - reach);
                if (reach > 1) value -= 4 * foes.Count(o => o.Hex.DistanceTo(f.Hex) == 1);
            }
        }
        return value;
    }

    static decimal Threat(Fighter f) => f.Stats.Power * (f.Bodies + 1) / 2;
}
