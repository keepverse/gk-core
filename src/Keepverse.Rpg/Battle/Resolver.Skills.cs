namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    public void Use(Fighter f, Ability a, int at)
    {
        if (a.Slot == Slot.Main) (S.Mains, S.Followed) = (S.Mains - 1, true);
        else S.Quicks--;
        S.Spent = Math.Max(S.Spent, a.Skill.Time > 0 ? a.Skill.Time : a.Slot == Slot.Main ? T.Clock.Main : 0);
        if (a.Skill.Stands) S.Moved = true;
        if (a.Cooldown > 0) f.Cooldowns = f.Cooldowns.Where(c => c.Skill != a.Id && (c.Falls > 0 || c.Ready > S.Now))
                // So many turns of somebody of middling speed go by without it.
                .Append(f.Stats.Is("Stilled") ? new Cooldown(a.Id, 0, a.Cooldown) : new Cooldown(a.Id, S.Now + a.Cooldown * T.Clock.Round + T.Clock.Round / 2, 0)).ToArray();

        ShowItself(f);
        Pay(f, a);
        if (!f.Alive) return;
        // It was aimed by what its side knows.
        var known = S.SeenBy(f.Side);
        var area = Aim.Area(S, f.At, at, a);
        var target = S.At(at);
        Beat();
        if (a.Skill.Prepared)
        {
            S.Marks = S.Marks.Append(new Mark(f.Id, a.Id, area, f.At)).ToArray();
            Emit(a.Id, new Prepared(f.Name, a.Id, a.Tags.Tags, area.Select(i => S.Field.Hexes[i]).ToArray()));
            return;
        }
        Emit(a.Id, new Acted(f.Name, a.Id, a.Tags.Tags, S.Field.Hexes[at], area.Select(i => S.Field.Hexes[i]).ToArray(), target?.Name));
        switch (a.Skill.Shape)
        {
            case Shape.Dash:
                foreach (var hex in Aim.DashPath(known, f, a, at)!)
                {
                    if (!f.Alive) return;
                    Beat();
                    if (!Enter(f, hex, "dash", a.Id, null)) return;
                    S.Travelled++;
                }
                if (f.Alive) Blow(f, a, area, 1, a.Id);
                break;
            case Shape.Leap:
                Beat();
                Enter(f, at, "leap", a.Id, null);
                break;
            case Shape.Walk:
                Walk(f, Paths.Of(known, f, a.Range).To(at), a.Id);
                break;
            case Shape.Ground:
                Beat();
                if (a.Skill.Makes is { } ground) SetGround(at, C.Grounds[ground], a.Id);
                if (a.Skill.Marks is { } marks)
                {
                    S.Marks = S.Marks.Append(new Mark(f.Id, marks, area)).ToArray();
                    Emit(a.Id, new Prepared(f.Name, marks, f.Stats.Ability(marks).Tags.Tags, area.Select(i => S.Field.Hexes[i]).ToArray()));
                }
                break;
            case Shape.Fallen:
                GetUp(S.All.First(o => o.Side == f.Side && o.Fell && !o.Left && !o.GotUp && o.Build.Unique && o.StartBodies > 0 && o.At == at), a);
                break;
            case Shape.Friend or Shape.Foe or Shape.Anyone:
                Touch(f, a, target!);
                break;
            case Shape.Order:
                foreach (var follower in Aim.Followers(S, f).ToArray())
                {
                    // An answer to the one before may have felled the next.
                    if (!follower.Alive || !target!.Alive || Aim.Answer(known, f, follower, target) is not { } way) continue;
                    foreach (var hex in way)
                    {
                        if (!follower.Alive) break;
                        Beat();
                        if (!Enter(follower, hex, "walk", a.Id, null)) break;
                    }
                    if (follower.Alive && target.Alive && (way.Count == 0 || follower.At == way[^1])) FreeStrike(follower, target, a.Skill.Order, a.Id, noPush: false);
                }
                break;
            default:
                Blow(f, a, area, 1, a.Id);
                break;
        }
    }

    /// <summary>What a skill does to one actor without a blow.</summary>
    void Touch(Fighter f, Ability a, Fighter target)
    {
        Beat();
        if (a.Skill.Heal > 0) Heal(target, Rounding.HalfUp(f.MaxHp * a.Skill.Heal * f.Stats.Heart / 100), a.Id);
        if (a.Skill.Cleanses)
            foreach (var s in target.Statuses.Where(s => C.Statuses[s.Id].Bad).Select(s => s.Id).Distinct().ToArray()) Lose(target, s, a.Id);
        if (a.Skill.Status is { } id && C.Statuses[id] is var status)
        {
            if (status.Absorbs) GiveWard(target, status, Rounding.HalfUp(f.MaxHp * a.Skill.Ward * f.Stats.Heart / 100), f.Id, a.Id);
            else Gain(target, status, 1, StrengthOf(status, f, target, a.StatusFactor), f.Id, a.Id);
        }
        if (a.Skill.Makes is { } ground) SetGround(target.At, C.Grounds[ground], a.Id);
        if (a.Skill.Swaps) Swap(f, target, a.Id);
        if (a.Push > 0)
        {
            var then = new List<Happened>();
            Push(f, a, target, 1, a.Id, then);
            foreach (var h in then) Fire(h);
        }
    }
}
