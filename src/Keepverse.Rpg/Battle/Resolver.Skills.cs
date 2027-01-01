namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    public void Use(Fighter f, Ability a, int at)
    {
        if (a.Slot == Slot.Main) S.Mains--;
        else S.Quicks--;
        if (a.Cooldown > 0) f.Cooldowns = f.Cooldowns.Where(c => c.Skill != a.Id).Append(new Cooldown(a.Id, a.Cooldown, true)).ToArray();

        var area = Aim.Area(S, f.At, at, a);
        var target = S.At(at);
        Beat();
        if (a.Skill.Prepared)
        {
            S.Marks = S.Marks.Append(new Mark(f.Id, a.Id, area, f.At)).ToArray();
            Emit(a.Id, new Prepared(f.Name, a.Id, a.Tags.Tags, area.Select(i => S.Field.Hexes[i]).ToArray()));
            return;
        }
        Emit(a.Id, new Acted(f.Name, a.Id, a.Tags.Tags, S.Field.Hexes[at], area.Select(i => S.Field.Hexes[i]).ToArray()));
        switch (a.Skill.Shape)
        {
            case Shape.Dash:
                foreach (var hex in Aim.DashPath(S, f, a, at)!)
                {
                    if (!f.Alive) return;
                    Beat();
                    Enter(f, hex, "dash", a.Id, null);
                    S.Travelled++;
                }
                if (f.Alive) Blow(f, a, area, 1, a.Id);
                break;
            case Shape.Leap:
                Beat();
                Enter(f, at, "leap", a.Id, null);
                break;
            case Shape.Friend:
                Beat();
                if (a.Skill.Heal > 0) Heal(target!, Rounding.HalfUp(f.MaxHp * a.Skill.Heal * f.Stats.Heart / 100), a.Id);
                if (a.Skill.Cleanses)
                    foreach (var s in target!.Statuses.Where(s => C.Statuses[s.Id].Bad).Select(s => s.Id).Distinct().ToArray()) Lose(target, s, a.Id);
                if (a.Skill.Status is { } ward) GiveWard(target!, C.Statuses[ward], Rounding.HalfUp(f.MaxHp * a.Skill.Ward * f.Stats.Heart / 100), f.Id, a.Id);
                break;
            case Shape.Order:
                foreach (var follower in Aim.Followers(S, f).ToArray())
                {
                    if (!target!.Alive || Aim.Answer(S, f, follower, target) is not { } way) continue;
                    foreach (var hex in way)
                    {
                        if (!follower.Alive) break;
                        Beat();
                        Enter(follower, hex, "walk", a.Id, null);
                    }
                    if (follower.Alive && target.Alive) FreeStrike(follower, target, a.Skill.Order, a.Id, noPush: false);
                }
                break;
            default:
                Blow(f, a, area, 1, a.Id);
                break;
        }
    }
}
