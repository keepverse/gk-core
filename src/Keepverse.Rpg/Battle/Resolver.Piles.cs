namespace Keepverse.Rpg;

/// <summary>What somebody bore until they put it down or fell.</summary>
/// <param name="Owner">The fighter who bore it.</param>
/// <param name="At">Where it lies, or lay last.</param>
/// <param name="Full">How full their back was, in percent: so much it is worth a look.</param>
/// <param name="By">The enemy who has it on its back, or went over the rim with it; none while it lies on the ground.</param>
public sealed record Pile(int Owner, int At, int Full, int? By = null);

/// <summary>Packs that are off their owner's back. The battle knows whose they are and who has them, not what is in them.</summary>
internal sealed partial class Resolver
{
    /// <summary>It weighs on its owner no longer, and lies there for whoever wants it. Its owner does not take it up again in the fight.</summary>
    public void PutDown(Fighter f)
    {
        Lay(f);
        Beat();
        Emit(RuleSource.Packs, new PutDown(f.Name, f.Hex));
    }

    /// <summary>Whoever falls leaves what it bore where it fell, its own and what it took.</summary>
    void LeaveBehind(Fighter f)
    {
        foreach (var p in S.BorneBy(f)) Emit(RuleSource.Packs, new Dropped(f.Name, f.Hex, S.All[p.Owner].Name));
        S.Piles = S.Piles.Select(p => p.By == f.Id ? p with { At = f.At, By = null } : p).ToArray();
        if (!f.Carries) return;
        Lay(f);
        Emit(RuleSource.Packs, new LeftBehind(f.Name, f.Hex));
    }

    void Lay(Fighter f)
    {
        S.Piles = S.Piles.Append(new Pile(f.Id, f.At, Rounding.HalfUp(f.Stats.Share("pack")))).ToArray();
        f.Unload(S.Now);
    }

    /// <summary>Whoever wants a pack and ends its turn on it has it on its back from now on, and that burdens it.</summary>
    void TakeUp(Fighter f)
    {
        var found = S.Piles.Where(p => p.At == f.At && S.Wants(f, p)).ToArray();
        if (found.Length == 0) return;
        Beat();
        S.Piles = S.Piles.Select(p => found.Contains(p) ? p with { By = f.Id } : p).ToArray();
        foreach (var p in found) Emit(RuleSource.Packs, new TakenUp(f.Name, f.Hex, S.All[p.Owner].Name));
        Gain(f, C.Statuses[T.Piles.Status], 1, 0, f.Id, RuleSource.Packs);
    }
}
