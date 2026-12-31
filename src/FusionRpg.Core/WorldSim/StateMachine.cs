namespace FusionRpg.Core.WorldSim;

/// <summary>
/// Server state-machine wrapper from snapshot <c>ext/state-machine.service.ts</c>
/// (W8 T8.3-3a): legacy behavior (MODE off) allows all pairs within the five states;
/// MODE on uses <see cref="ModeModel.ValidModeTransition"/>.
/// </summary>
public static class StateMachine
{
    public static IReadOnlyList<string> GameStates => ModeModel.GameActiveStates;

    public static bool IsValidTransition(string from, string to, bool mode = false) =>
        ModeModel.IsValidTransition(from, to, mode);

    public static string ValidateTransition(string from, string to, bool mode = false) =>
        ModeModel.ValidateTransition(from, to, mode);
}
