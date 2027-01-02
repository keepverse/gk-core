namespace Keepverse.Rpg;

/// <summary>The souls of the fallen that the player holds. There is one purse, whoever fills it and whoever asks a price.</summary>
/// <param name="Kinds">Species whose souls were ever in it.</param>
public sealed record Purse(int Souls, IReadOnlyList<string> Kinds)
{
    const string Name = "souls";
    static readonly Purse Empty = new(0, Array.Empty<string>());
    static Purse In(RunState run) => run.Kept.Of<Purse>(Name) ?? Empty;
    static RunState With(RunState run, Purse purse) => run with { Kept = run.Kept.With(Name, purse) };

    public static int Of(RunState run) => In(run).Souls;
    public static bool Knows(RunState run, string species) => In(run).Kinds.Contains(species);

    /// <param name="kinds">Whose souls they are.</param>
    public static RunState Gains(RunState run, int souls, IEnumerable<string>? kinds = null) => With(run, In(run) is var p && kinds is null ? p with { Souls = p.Souls + souls }
        : new(p.Souls + souls, p.Kinds.Union(kinds!).OrderBy(id => id, StringComparer.Ordinal).ToArray()));

    /// <summary>Why a price cannot be paid; null when it can.</summary>
    public static string? Short(RunState run, int price) => Of(run) < price ? $"That takes {price} souls, and you have {Of(run)}." : null;
    public static RunState Pays(RunState run, int price) => Gains(run, -price);
}
