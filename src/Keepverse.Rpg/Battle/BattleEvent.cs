namespace Keepverse.Rpg;

public sealed record StatusView(string Id, int Stacks, int? Left);

/// <summary>One thing that happened, with the values it left behind, so a screen can play the list without a rule.</summary>
public abstract record BattleEvent
{
    /// <summary>Events with the same beat happen at the same moment.</summary>
    public int Beat { get; init; }

    /// <summary>The content record, or rule, behind it.</summary>
    public string Source { get; init; } = "";

    public virtual string Type => GetType().Name;
}

public sealed record RoundStart(int Round) : BattleEvent;
/// <summary>What burns, heals, grows and closes in does so now, and is nobody's turn.</summary>
public sealed record RoundEnd(int Round) : BattleEvent;
public sealed record Turn(string Actor) : BattleEvent;
/// <param name="Target">Who stands where it is aimed.</param>
public sealed record Acted(string Actor, string Skill, IReadOnlyList<string> Tags, Hex At, IReadOnlyList<Hex> Area, string? Target = null) : BattleEvent;

/// <summary>Someone gets ready for a blow that lands on these hexes when it acts again.</summary>
public sealed record Prepared(string Actor, string Skill, IReadOnlyList<string> Tags, IReadOnlyList<Hex> Area) : BattleEvent;

/// <summary>An actor went over the rim, alive.</summary>
public sealed record Left(string Actor, int Bodies) : BattleEvent;

/// <summary>A new actor is on the field.</summary>
public sealed record Arrived(string Actor, Hex At) : BattleEvent;

/// <param name="Path">The hexes entered, in order.</param>
/// <param name="How">walk, back, fly, dash, leap, pushed, charge or swap.</param>
public sealed record Moved(string Actor, IReadOnlyList<Hex> Path, string How) : BattleEvent;

/// <param name="Amount">All of it, the part its Ward absorbed included.</param>
/// <param name="Boosts">What made this hit bigger: pincer, momentum, statuses it used.</param>
/// <param name="Chance">In percent.</param>
public sealed record Odd(string Id, int Chance);

/// <param name="Amount">Nothing, when it missed. In a preview it is what it comes to on the whole.</param>
public sealed record Hit(string Actor, string? By, int Amount, int Hp, int Ward, IReadOnlyList<string> Tags, IReadOnlyList<string> Boosts) : BattleEvent
{
    /// <summary>What may come of it instead. Only a preview has them: what happened has happened.</summary>
    public IReadOnlyList<Odd> Odds { get; init; } = Array.Empty<Odd>();
}
public sealed record Impact(string Actor, Hex Into, int Amount, int Hp, int Ward) : BattleEvent;
public sealed record Tick(string Actor, string Status, int Amount, int Hp) : BattleEvent;

/// <summary>The status as it stands now; when it is gone, as it was.</summary>
public sealed record StatusChanged(string Actor, StatusView Status, bool Gone) : BattleEvent
{
    public override string Type => "Status";
}
public sealed record Ground(Hex At, [property: System.Text.Json.Serialization.JsonPropertyName("ground")] string Becomes) : BattleEvent;
public sealed record Healed(string Actor, int Amount, int Hp, int Bodies) : BattleEvent;
public sealed record WardChanged(string Actor, int Ward) : BattleEvent
{
    public override string Type => "Ward";
}
public sealed record Triggered(string Actor, string Name) : BattleEvent;
public sealed record BodyFell(string Actor, int Bodies) : BattleEvent;
public sealed record ActorFell(string Actor) : BattleEvent;
public sealed record Ended(string Result) : BattleEvent;

/// <summary>A pack lies on the ground now, because its bearer wanted it so.</summary>
public sealed record PutDown(string Actor, Hex At) : BattleEvent;
/// <summary>The same, because its bearer fell.</summary>
public sealed record LeftBehind(string Actor, Hex At) : BattleEvent;
/// <summary>An enemy has a pack on its back now.</summary>
/// <param name="Owner">Who bore it first.</param>
public sealed record TakenUp(string Actor, Hex At, string Owner) : BattleEvent;
/// <summary>It lies on the ground again, because that one fell.</summary>
public sealed record Dropped(string Actor, Hex At, string Owner) : BattleEvent;
/// <summary>It went over the rim with that one, for good.</summary>
public sealed record CarriedOff(string Actor, string Owner) : BattleEvent;
