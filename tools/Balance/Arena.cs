using Keepverse.Server;

namespace Keepverse.Balance;

/// <summary>What one fight said.</summary>
/// <param name="Strength">How strong the enemy was made: 1 is the contract as drawn.</param>
/// <param name="Margin">Health left on the own side less what is left of the enemy, each as a share: 1 is a flawless win, -1 a rout.
/// It says more than win or loss, so fewer fights are needed.</param>
sealed record Fought(bool Won, double Margin, double Strength, int Rounds);

/// <summary>Plays builds against contracts. The same build, seed and strength always give the same fight.</summary>
sealed class Arena(string folder)
{
    readonly Dictionary<double, Game> _games = new();

    /// <summary>The whole game with enemies of this strength.</summary>
    public Game Game(double strength = 1)
    {
        lock (_games) return _games.TryGetValue(strength, out var g) ? g : _games[strength] = WholeGame.In(folder, Path.Combine(folder, "..", "world"), () => 1, new Handicap(strength));
    }

    public RpgRules Rules(double strength = 1) => Game(strength).Rules;

    public RpgContent Content => Rules().Content;

    /// <summary>One contract of the hero's own level, drawn from the seed.</summary>
    public Fought Play(Draft draft, ulong seed, double strength, string offer = "Even")
    {
        var rules = Rules(strength);
        var run = draft.Run(rules, seed);
        var fight = run.Offers.Single(o => o.Kind == offer).Fight;
        var state = Keepverse.Rpg.Battle.Start(rules, run.Meet(rules, fight)).State;
        while (state.Outcome == Outcome.None) state = Keepverse.Rpg.Battle.Apply(state, Greedy.Choose(state)).State;
        double Left(Side side) => state.Fighters.Where(f => f.Side == side).ToArray() is var all && all.Sum(f => (double)f.MaxHp) is > 0 and var most ? all.Sum(f => (double)Math.Max(0, f.Hp)) / most : 0;
        return new(state.Outcome == Outcome.Won, Left(Side.Warband) - Left(Side.Enemy), strength, state.Round);
    }
}
