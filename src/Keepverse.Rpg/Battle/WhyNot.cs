namespace Keepverse.Rpg;

/// <summary>Why a hex cannot be chosen, as one sentence, in the order a player would put it right.</summary>
internal static class WhyNot
{
    public static string Move(BattleState s, Fighter f, Hex? to)
    {
        if (to is not { } hex || s.Field.IndexOf(hex) is not (>= 0 and var at)) return "That is off the field.";
        if (Standing(s, at) is { } why) return why;
        var far = f.Hex.DistanceTo(hex) > f.Stats.Move;
        return far ? $"Too far: you can move {f.Stats.Move}." : $"The way there is too long: you can move {f.Stats.Move}.";
    }

    public static string Leave(BattleState s, Fighter f) => f.Stats.Is("Rooted") && f.Stats.Move == 0 ? "It cannot move." : s.Moved ? "It has already moved." : "The rim is too far: going over it takes one step more.";

    public static string Aim(BattleState s, Fighter f, Ability a, Hex? to)
    {
        if (to is not { } hex || s.Field.IndexOf(hex) is not (>= 0 and var at)) return "That is off the field.";
        var (there, shape, distance) = (s.At(at), a.Skill.Shape, f.Hex.DistanceTo(hex));
        if (shape is Shape.Single or Shape.Foe or Shape.Dash or Shape.Charge or Shape.Order && there?.Side != Other(f.Side)) return "It needs an enemy.";
        if (shape == Shape.Friend && there?.Side != f.Side) return "It needs a friend.";
        if (shape == Shape.Fallen) return "It needs somebody of yours with a name who lies there, with nobody on them, and has not been helped up before.";
        if (shape == Shape.Friend && there == f && distance <= a.Range) return "It needs someone else.";
        if (shape == Shape.Anyone && (there is null || there == f)) return "It needs someone beside you.";
        if (shape == Shape.Anyone && distance <= a.Range) return there!.Stats.Is("Rooted") ? "Nothing moves them." : "Nothing moves you.";
        if (shape == Shape.Order) return Rpg.Aim.Followers(s, f).Any() ? "Your troops cannot reach it." : "You have no troops.";
        if (shape is Shape.Leap or Shape.Walk && Standing(s, at) is { } taken) return taken;
        if (shape == Shape.Walk) return $"Too far: this is {a.Range} steps at most.";
        if (shape is Shape.Arc or Shape.Line or Shape.Ground && there is null && s.Grounds[at].BlocksMove) return $"{s.Grounds[at].Name} is in the way.";
        if (shape is Shape.Line or Shape.Dash or Shape.Charge && f.Hex.StraightTo(hex) < 0) return "Not in a straight line.";
        if (distance > a.Range) return $"Too far: reaches {a.Range}, this is {distance} away.";
        if (shape is Shape.Dash or Shape.Charge) return "Something stands in the way.";
        if (a.Ranged && Hides(s, f.At, at) is { } ground) return $"{ground.Name} blocks the view.";
        if (shape == Shape.Ground && s.Grounds[at].Id == a.Skill.Makes) return $"There is {s.Grounds[at].Name} already.";
        return "That skill cannot be aimed there.";
    }

    static string? Standing(BattleState s, int at) => s.At(at) is not null ? "Somebody stands there." : s.Grounds[at].BlocksMove ? $"{s.Grounds[at].Name} is in the way." : null;

    /// <summary>The ground that is in the way on both sides of the line; what can be walked around comes last.</summary>
    static GroundEntry? Hides(BattleState s, int from, int to) => s.Content.Grounds.All.Where(g => g.BlocksSight).OrderByDescending(g => g.BlocksMove)
        .FirstOrDefault(g => !s.Field.Clear(from, to, i => s.Grounds[i] == g)) ?? (s.Field.Clear(from, to, i => s.Grounds[i].BlocksSight) ? null : s.Content.Grounds.All.First(g => g.BlocksSight && g.BlocksMove));

    static Side Other(Side side) => side == Side.Warband ? Side.Enemy : Side.Warband;
}
