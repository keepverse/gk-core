namespace Keepverse.Rpg;

/// <summary>What an event names as its source, or a hit as its boost, when no content record is behind it.</summary>
internal static class RuleSource
{
    public const string Pincer = "pincer";
    public const string Momentum = "momentum";
    public const string Crowd = "crowd";
    public const string PartingBlow = "parting-blow";
    public const string Move = "move";
    public const string Turn = "turn";
    public const string Round = "round";
    public const string Rounds = "rounds";
    public const string Battle = "battle";
    public const string Leaving = "leaving";
    public const string Thwarted = "thwarted";
    public const string Astray = "astray";
    public const string Leaderless = "leaderless";
    public const string Unled = "unled";
    public const string Unrest = "unrest";
    public const string Wounded = "wounded";
    public const string Pact = "pact";
    public const string Patron = "patron";
    public const string Star = "star";

    public const string Packs = "packs";

    public static readonly IReadOnlyList<string> All = new[] { Pincer, Momentum, Crowd, PartingBlow, Move, Turn, Round, Rounds, Battle, Leaving, Thwarted, Astray, Leaderless, Unled, Unrest, Wounded, Pact, Patron, Star, Packs };
}
