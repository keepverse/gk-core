namespace Keepverse.Rpg;

/// <summary>What somebody learned in the last fight.</summary>
/// <param name="Who">The id of a person or a stack.</param>
/// <param name="Xp">For each of its bodies.</param>
public sealed record Lesson(string Who, int Xp, int Bodies);

/// <summary>Experience comes from whom one beat and from nowhere else. A fight has one amount of it, and those who were there share it
/// by what they did: more of them learn no more, each only learns less.</summary>
public static class Learning
{
    /// <summary>What the whole fight teaches if nobody of the other side is left.</summary>
    public static int Of(RpgContent c, Fight f) => Teaches(c, f, f.All.Sum(x => x.Bodies * c.Species[x.Species].Cost + (x.Elite ? c.Tuning.EliteCost : 0)));

    /// <summary>It rises with the level of a fight far slower than the strength of the enemy does, or learning would feed itself.</summary>
    static int Teaches(RpgContent c, Fight f, decimal worth) => c.Tuning.Learning is var t
        ? Rounding.HalfUp((t.First + t.PerLevel * (f.Level - 1)) * worth * (100 + t.PerTwist * f.Twists.Count) / 100) : 0;

    /// <summary>The run after everybody took their share of what fell. Who was lost or walked off the field teaches nothing more than
    /// those of them who fell.</summary>
    public static (RunState Run, IReadOnlyList<Lesson> Lessons) Shared(RpgContent c, RunState run, BattleState field, FightStory story)
    {
        var (t, fight) = (c.Tuning.Learning, story.Fight);
        var all = Teaches(c, fight, story.Fallen.Where(f => f.Side == Side.Enemy).Sum(f => c.Species[f.Species].Cost) + story.Remains.Count(WildMaker.Felled) * c.Tuning.EliteCost);
        var there = field.Fighters.Where(f => f.Side == Side.Warband && f.Build.Id is not null && f.Build.Bodies > 0).ToArray();
        decimal Deeds(Fighter f) => story.Deeds.GetValueOrDefault(f.Name);
        var (bodies, deeds) = (there.Sum(f => f.Build.Bodies), there.Sum(Deeds));
        // Who only stood by learns a little from watching; the rest goes to those who struck, held and mended.
        decimal Part(Fighter f) => deeds == 0 ? (decimal)f.Build.Bodies / bodies : (t.There * f.Build.Bodies / (decimal)bodies + (100 - t.There) * Deeds(f) / deeds) / 100;
        // Whoever is far above an enemy has nothing to learn from it.
        decimal Fresh(string who) => Math.Max(0, 100 - t.Beneath * Math.Max(0, LevelOf(c, run, who) - fight.Level)) / 100m;

        var pupil = run.Pupil is { } p && there.Any(f => f.Build.Id == p) ? p : null;
        var lessons = there.Select(f => new Lesson(f.Build.Id!, pupil is null || pupil == f.Build.Id ? Rounding.HalfUp(all * Part(f) * Fresh(f.Build.Id!) / f.Build.Bodies) : 0, f.Build.Bodies)).ToList();
        if (pupil is not null)
        {
            var handed = there.Where(f => f.Build.Id != pupil).Sum(f => all * Part(f)) * t.Passed / 100;
            var at = lessons.FindIndex(l => l.Who == pupil);
            lessons[at] = lessons[at] with { Xp = lessons[at].Xp + Rounding.HalfUp(handed * Fresh(pupil)) };
        }
        var learned = lessons.ToDictionary(l => l.Who, l => l.Xp, StringComparer.Ordinal);
        return (run with
        {
            People = run.People.Select(x => x with { Xp = x.Xp + learned.GetValueOrDefault(x.Id) }).ToArray(),
            Stacks = run.Stacks.Select(s => s with { Xp = s.Xp + learned.GetValueOrDefault(s.Id) }).ToArray(),
        }, lessons);
    }

    static int LevelOf(RpgContent c, RunState run, string who) => Levels.Of(c, run.Find(who)?.Xp ?? run.Stacks.FirstOrDefault(s => s.Id == who)?.Xp ?? 0);
}
