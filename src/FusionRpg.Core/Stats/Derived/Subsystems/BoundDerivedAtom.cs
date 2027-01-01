namespace FusionRpg.Core.Stats.Derived.Subsystems;

/// <summary>One bound <c>stat.derived</c> line, parsed once at bind time.</summary>
public readonly record struct BoundDerivedAtom(
    string Channel, DerivedModifierOp Op, double Amount, string SourceId)
{
    /// <summary>Reads content's operation word. There is no <c>more</c> on this kind, and an unknown word is a
    /// content error, so neither is turned into something else.</summary>
    public static bool TryParseOp(string? op, out DerivedModifierOp parsed)
    {
        switch (op)
        {
            case "flat": parsed = DerivedModifierOp.Flat; return true;
            case "increased": parsed = DerivedModifierOp.Increased; return true;
            case "replace": parsed = DerivedModifierOp.Replace; return true;
            case "flag": parsed = DerivedModifierOp.Flag; return true;
            default: parsed = default; return false;
        }
    }
}

/// <summary>One line of a live status. <paramref name="SourceId"/> names the status instance, so two stacks
/// end separately.</summary>
public readonly record struct StatusDerivedMod(
    string Channel, DerivedModifierOp Op, double Amount, string SourceId);
