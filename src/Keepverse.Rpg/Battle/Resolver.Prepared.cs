using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Blows that were announced. What was shown is what comes, whoever stands there now.</summary>
internal sealed partial class Resolver
{
    /// <summary>Lands what this actor has marked. A prepared blow that meets something costs it the Main action of this turn too;
    /// one that meets nothing leaves it that, so whoever steps aside should look where it will stand. It is lost when its
    /// owner is frozen, and a charge also when its owner no longer stands where it took aim.</summary>
    public void LandMarks(Fighter f)
    {
        var due = S.Marks.Where(m => m.Owner == f.Id).ToArray();
        S.Marks = S.Marks.Where(m => m.Owner != f.Id).ToArray();
        foreach (var m in due)
        {
            if (!f.Alive) return;
            var a = f.Stats.Ability(m.Skill);
            var (prepared, charges) = (m.From >= 0, a.Skill.Shape == Shape.Charge);
            Beat();
            if (prepared && (Frozen(f) || charges && f.At != m.From))
            {
                Emit(RuleSource.Thwarted, new Triggered(f.Name, C.NameOf(RuleSource.Thwarted)));
                continue;
            }
            var area = Aim.Covered(S, m);
            Emit(a.Id, new Acted(f.Name, a.Id, a.Tags.Tags, S.Field.Hexes[area[0]], area.Select(i => S.Field.Hexes[i]).ToArray()));
            var from = Events.Count;
            if (charges) Charge(f, a, area);
            else Blow(f, a, area, 1, a.Id);
            if (prepared && a.Slot == Slot.Main && Events.Skip(from).Any(e => e is Hit or Impact)) S.Mains--;
        }
    }

    /// <summary>Down the whole line: whoever does not stand aside is struck once and pushed along, friend or not, and the run goes
    /// on while the way is free. Stone ends it as it ends someone who is thrown.</summary>
    void Charge(Fighter f, Ability a, IReadOnlyList<int> way)
    {
        S.Moved = true;
        var struck = new HashSet<int>();
        for (var i = 0; i < way.Count && f.Alive; i++)
        {
            if (S.Grounds[way[i]].BlocksMove)
            {
                var then = new List<Happened>();
                Collide(f, a, f, S.Field.Hexes[way[i]], way.Count - i + S.Travelled, 1, a.Id, then);
                foreach (var h in then) Fire(h);
                return;
            }
            if (S.At(way[i]) is { } o)
            {
                if (struck.Add(o.Id)) Blow(f, a, new[] { way[i] }, 1, a.Id, friends: true);
                if (!f.Alive || S.At(way[i]) is not null) return;
            }
            Beat();
            var near = S.Beside(f).ToArray();
            Enter(f, way[i], "charge", a.Id, null);
            S.Travelled++;
            // Whoever holds a spear at it strikes before it does.
            foreach (var met in S.Beside(f).Where(x => Hostile(x, f) && !near.Contains(x)).ToArray())
                if (f.Alive) Fire(new(Moment.EnemyAdjacent, met, f, TagSet.Any, f.At, 1, 0, f.Statuses));
        }
    }
}
