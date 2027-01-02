namespace Keepverse.Rpg;

/// <summary>The souls of the fallen that the player holds. There is one purse, whoever fills it and whoever asks a price.</summary>
public sealed record Purse(int Souls)
{
    const string Name = "souls";

    public static int Of(RunState run) => run.Kept.Of<Purse>(Name)?.Souls ?? 0;
    public static RunState Gains(RunState run, int souls) => run with { Kept = run.Kept.With(Name, new Purse(Of(run) + souls)) };

    /// <summary>Why a price cannot be paid; null when it can.</summary>
    public static string? Short(RunState run, int price) => Of(run) < price ? $"That takes {price} souls, and you have {Of(run)}." : null;
    public static RunState Pays(RunState run, int price) => Gains(run, -price);
}
