namespace Keepverse.Rpg;

/// <summary>The outcome of a command: the next state and everything that happened, or why it is refused.</summary>
public sealed record BattleStep(BattleState State, IReadOnlyList<BattleEvent> Events, string? Refusal = null)
{
    /// <summary>It was only thought of, and chance may have it otherwise.</summary>
    public bool Open { get; init; }
}

/// <summary>The whole battle as functions on values. A preview is the same call; the caller keeps the old state.</summary>
public static class Battle
{
    public static BattleStep Start(RpgRules rules, BattleSetup setup)
    {
        var s = new BattleState(rules, setup.Radius, setup.Twists, setup.Opening is { } opening ? rules.Content.Openings[opening] : null) { Arrivals = setup.Arrivals, Seed = setup.Seed };
        s.Waiting = s.Opening?.Hold is not null;
        foreach (var (hex, id) in setup.Ground.OrderBy(g => g.Key.Q).ThenBy(g => g.Key.R))
        {
            var i = s.Field.IndexOf(hex);
            (s.Grounds[i], s.GroundLeft[i]) = (rules.Content.Grounds[id], rules.Content.Grounds[id].Lasts);
        }
        foreach (var p in setup.Warband.Concat(setup.Enemies)) s.All.Add(new Fighter(rules, s.Field, s.All.Count, p.Name, p.Build, s.Field.IndexOf(p.At), setup.Twists));
        foreach (var f in s.All) f.Plan(rules.Content.Tuning.Clock.First, 0);
        var r = new Resolver(s, real: true);
        foreach (var f in s.All.Where(f => setup.Down?.Contains(f.Name) == true && f.Carries)) r.PutDown(f);
        // What is so from the outset is no news.
        foreach (var f in s.All.Where(f => f.Alive).ToArray()) r.Begins(f);
        r.Events.RemoveAll(e => e is not PutDown);
        r.StartRound();
        var from = s.Copy();
        r.Advance();
        s.Before = (from, r.Events);
        return new BattleStep(s, r.Events);
    }

    /// <summary>Plays the command on a copy, then everyone who acts before the player's next choice.</summary>
    public static BattleStep Apply(BattleState state, BattleCommand command) => Play(state, command, real: true);

    /// <summary>The same as it would come on the whole, for whoever thinks about it: it never tells how a roll falls.</summary>
    public static BattleStep Imagine(BattleState state, BattleCommand command) => Play(state, command, real: false);

    static BattleStep Play(BattleState state, BattleCommand command, bool real)
    {
        if (Refuse(state, command) is { } why) return new BattleStep(state, Array.Empty<BattleEvent>(), why);
        if (!real) state = state.SeenByActing();
        if (command.Do == "back") return Back(state);
        var r = new Resolver(state.Copy(), real);
        var f = r.S.Current!;
        switch (command.Do)
        {
            case "move": r.Move(f, Paths.Of(r.S.SeenBy(f.Side), f).To(r.S.Field.IndexOf(command.To!.Value))); break;
            case "skill": r.Use(f, f.Stats.Ability(command.Skill!), r.S.Field.IndexOf(command.At!.Value)); break;
            case "leave": r.Leave(f); break;
            case "release": r.Release(f, command.At is { } there ? r.S.Field.IndexOf(there) : null); break;
            case "hold": r.Hold(f); r.Advance(); return new BattleStep(r.S, r.Events) { Open = r.Open };
            case "down": r.PutDown(f); r.S.Spent = r.S.Content.Tuning.Clock.Main; r.Finish(f); r.Advance(); return new BattleStep(r.S, r.Events) { Open = r.Open };
            case "auto": Minds.Act(r, f); r.Finish(f); r.Advance(); return new BattleStep(r.S, r.Events) { Open = r.Open };
            case "end": r.Finish(f); r.Advance(); return new BattleStep(r.S, r.Events) { Open = r.Open };
        }
        if (!r.Settled() && !f.Alive)
        {
            r.Finish(f);
            r.Advance();
        }
        // No roll was seen, so steps that nobody answered are only a thought.
        if (command.Do == "move" && r.Events.All(e => e is Moved m && m.Actor == f.Name)) r.S.Unmoved = state;
        return new BattleStep(r.S, r.Events) { Open = r.Open };
    }

    static BattleStep Back(BattleState state)
    {
        var before = state.Unmoved!.Copy();
        var f = before.Current!;
        return new BattleStep(before, new[] { new Moved(f.Name, new[] { f.Hex }, "back") { Source = RuleSource.Move } });
    }

    /// <summary>Null when the command is legal now.</summary>
    public static string? Refuse(BattleState s, BattleCommand c)
    {
        s = s.SeenByActing();
        if (s.Current is not { } f) return "The battle is over.";
        switch (c.Do)
        {
            case "end" or "auto": return null;
            case "release": return s.StanceOf(f) is null ? "It holds nothing." : c.At is null || Ripostes(s).Contains(c.At.Value) ? null : "Its blow does not reach there.";
            case "move" or "skill" or "leave" or "down" when s.StanceOf(f) is { } held: return $"It holds {s.Content.NameOf(held.Id)}. Let go first.";
            case "hold": return CanHold(s) ? null : f.Held ? "It has already held this turn." : Untouched(s, f) ? "Nobody acts before it would again." : "It has already acted.";
            case "down": return CanPutDown(s) ? null : f.Carries ? "It takes the whole turn, and it has already acted." : f.Down ? "Its pack is down already." : "It bears nothing.";
            case "leave": return Resolver.WayOut(s, f, Paths.Of(s, f)) is null ? WhyNot.Leave(s, f) : null;
            case "back": return CanTakeBack(s) ? null : s.Moved ? "Too late: something came of that move, or has been done since." : "It has not moved.";
            case "move":
                if (s.Moved) return "It has already moved.";
                return c.To is { } to && s.Field.Has(to) && Paths.Of(s, f).Reaches(s.Field.IndexOf(to)) ? null : WhyNot.Move(s, f, c.To);
            case "skill":
                if (c.Skill is null || !s.Content.Skills.Has(c.Skill) || !s.Content.SkillsOf(f.Build).Contains(c.Skill)) return "It does not know that skill.";
                if (Unready(s, f, c.Skill) is { } unready) return unready;
                return c.At is { } at && s.Field.Has(at) && Aim.Targets(s, f, f.Stats.Ability(c.Skill)).Contains(s.Field.IndexOf(at)) ? null : WhyNot.Aim(s, f, f.Stats.Ability(c.Skill), c.At);
            default: return $"'{c.Do}' is not a battle command.";
        }
    }

    /// <summary>Why the active fighter cannot use a skill at all now, or null.</summary>
    public static string? Blocked(BattleState s, Fighter f, string skill) =>
        Unready(s, f, skill) ?? (Aim.Targets(s.SeenBy(f.Side), f, f.Stats.Ability(skill)).Any() ? null : "No target in reach.");

    /// <summary>The same, whatever it might be aimed at.</summary>
    internal static string? Unready(BattleState s, Fighter f, string skill)
    {
        if (!f.Stats.Actor.Actions.Contains(skill))
            return "Needs " + NeedText.Of(s.Content, s.Content.Skills[skill].Need) + ".";
        var a = f.Stats.Ability(skill);
        if (s.CooldownOf(f, skill) is var left and > 0) return f.Cooldowns.First(c => c.Skill == skill).Falls > 0 ? $"Ready after {left} more bodies fall." : left == 1 ? "Ready within a round." : $"Ready in {left} rounds.";
        if ((a.Slot == Slot.Main ? s.Mains : s.Quicks) <= 0) return $"No {a.Slot} action left.";
        if (a.Skill.Follows && !s.Followed) return "Only after a Main skill.";
        foreach (var (pool, amount) in a.Costs.Where(c => c.Amount > 0))
            if ((pool.Is is null ? f.Fills.By.GetValueOrDefault(pool.Id)?.Left ?? 0 : a.Skill.Deadly ? int.MaxValue : (f.Hp - 1) / Math.Max(1, f.Bodies)) is var has && has < amount)
                return $"Needs {amount} {pool.Name}, and there is {has}.{GetsBack(f, pool)}";
        return null;
    }

    /// <summary>What one can do to have more of it, as a sentence to follow the refusal; nothing when there is no such thing.</summary>
    static string GetsBack(Fighter f, PoolEntry pool) => f.Stats.Actor.Actions.Select(f.Stats.Ability).Where(a => a.Costs.Any(c => c.Pool.Id == pool.Id && c.Amount < 0)).Select(a => a.Skill.Name).ToArray()
        is { Length: > 0 } names ? $" {string.Join(" or ", names)} gives it back." : "";

    /// <summary>Every legal command, in a fixed order.</summary>
    public static IReadOnlyList<BattleCommand> Legal(BattleState s)
    {
        s = s.SeenByActing();
        if (s.Current is not { } f) return Array.Empty<BattleCommand>();
        var all = new List<BattleCommand>();
        if (!s.Moved) all.AddRange(Moves(s).Select(BattleCommand.Move));
        foreach (var id in f.Stats.Actor.Actions.Where(id => Blocked(s, f, id) is null))
            all.AddRange(Targets(s, id).Select(at => BattleCommand.Use(id, at)));
        if (s.StanceOf(f) is not null) all.AddRange(Ripostes(s).Select(h => (Hex?)h).Prepend(null).Select(BattleCommand.Release));
        if (CanTakeBack(s)) all.Add(BattleCommand.Back);
        if (CanHold(s)) all.Add(BattleCommand.Hold);
        if (CanPutDown(s)) all.Add(BattleCommand.Down);
        all.Add(BattleCommand.End);
        return all;
    }

    public static IReadOnlyList<Hex> Moves(BattleState s) => s.Moved || s.Current is not { } f ? Array.Empty<Hex>() : Paths.Of(s.SeenBy(f.Side), f).Reachable.Select(i => s.Field.Hexes[i]).ToArray();

    public static IReadOnlyList<Hex> Targets(BattleState s, string skill) => s.Current is not { } f ? Array.Empty<Hex>()
        : Aim.Targets(s.SeenBy(f.Side), f, f.Stats.Ability(skill)).Select(i => s.Field.Hexes[i]).ToArray();

    /// <summary>The hexes a skill would cover, for the active fighter.</summary>
    public static IReadOnlyList<Hex> Area(BattleState s, string skill, Hex at) =>
        Aim.Area(s, s.Current!.At, s.Field.IndexOf(at), s.Current.Stats.Ability(skill)).Select(i => s.Field.Hexes[i]).ToArray();

    /// <summary>Where the blow may go with which whoever acts lets go of a stance.</summary>
    public static IReadOnlyList<Hex> Ripostes(BattleState s) => s.Current is { } f && s.StanceOf(f) is not null && f.Stats.Strike is { } id
        ? s.SeenBy(f.Side).Living.Where(o => o.Side != f.Side && Aim.Reaches(s, f.At, o.At, f.Stats.Ability(id))).Select(o => o.Hex).ToArray() : Array.Empty<Hex>();

    public static bool CanLeave(BattleState s) => s.Current is { } held && s.StanceOf(held) is null && s.Current is { } f && Resolver.WayOut(s, f, Paths.Of(s, f)) is not null;

    public static bool CanTakeBack(BattleState s) => s.Unmoved is not null;

    public static bool CanHold(BattleState s) => s.Current is { Held: false } f && Untouched(s, f) && s.Living.Any(o => o != f && s.When(o) <= s.Now + f.Takes(s.Content.Tuning.Clock.Hold));

    /// <summary>It may have walked first, but has done nothing else.</summary>
    public static bool CanPutDown(BattleState s) => s.Current is { Carries: true } f && s.StanceOf(f) is null && Unspent(s, f);

    static bool Untouched(BattleState s, Fighter f) => !s.Moved && Unspent(s, f);
    static bool Unspent(BattleState s, Fighter f) => s.Mains == f.Stats.Mains && s.Quicks == 1;
}
