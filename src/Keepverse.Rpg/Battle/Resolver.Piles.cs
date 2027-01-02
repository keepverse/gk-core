namespace Keepverse.Rpg;

/// <summary>What somebody bore, on the hex where they put it down or fell.</summary>
/// <param name="Owner">The fighter who bore it.</param>
/// <param name="Full">How full their back was, in percent: so much it is worth a look.</param>
/// <param name="Times">How often an enemy has been at it. Each time spoils a part of what is left.</param>
public sealed record Pile(int Owner, int At, int Full, int Times = 0);

/// <summary>Packs on the ground. The battle knows whose they are and how much of them is left, not what is in them.</summary>
internal sealed partial class Resolver
{
    /// <summary>It weighs on its owner no longer, and lies there for whoever wants it. Nobody takes it up again in the fight.</summary>
    public void PutDown(Fighter f)
    {
        Lay(f);
        Beat();
        Emit(RuleSource.Packs, new PutDown(f.Name, f.Hex));
    }

    void LeaveBehind(Fighter f)
    {
        if (!f.Carries) return;
        Lay(f);
        Emit(RuleSource.Packs, new LeftBehind(f.Name, f.Hex));
    }

    void Lay(Fighter f)
    {
        S.Piles = S.Piles.Append(new Pile(f.Id, f.At, Rounding.HalfUp(f.Stats.Share("pack")))).ToArray();
        f.Unload();
    }

    /// <summary>An enemy of the player who ends its turn on the player's packs tears into them. The player's own people harm nothing
    /// that lies there, for all of it is theirs when they win.</summary>
    void Spoil(Fighter f)
    {
        if (f.Side != Side.Enemy || !S.Piles.Any(p => p.At == f.At && S.Wants(f, p))) return;
        Beat();
        S.Piles = S.Piles.Select(p => p.At == f.At && S.Wants(f, p) ? p with { Times = p.Times + 1 } : p).ToArray();
        foreach (var p in S.Piles.Where(p => p.At == f.At && S.Wants(f, p)))
            Emit(RuleSource.Packs, new Spoiled(f.Name, f.Hex, S.All[p.Owner].Name, Rounding.HalfUp(T.Piles.Left(p.Times))));
    }
}
