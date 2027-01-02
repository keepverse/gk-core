namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    void Push(Fighter by, Ability a, Fighter target, decimal scale, string source, List<Happened> then)
    {
        var pulls = a.Pull > 0;
        var left = (pulls ? a.Pull : a.Push) is var k and > 0 ? k + Rounding.HalfUp(target.Stats.Share("pushed")) : 0;
        if (left <= 0 || target.Stats.Is("Rooted")) return;
        var direction = by.Hex.DirectionTo(target.Hex);
        int from = target.At, entered = 0;
        var struck = false;
        Beat();
        while (left > 0 && entered < T.PushHexes && target.Alive)
        {
            if (pulls)
            {
                if (S.Adjacent(by, target)) break;
                direction = target.Hex.DirectionTo(by.Hex);
            }
            var next = S.Field.Neighbour(target.At, direction);
            if (next < 0 || S.Grounds[next].BlocksMove || S.At(next) is not null)
            {
                Collide(by, a, target, target.Hex + Hex.Directions[direction], left, scale, source, then);
                struck = true;
                break;
            }
            Enter(target, next, "pushed", source, then);
            entered++;
            left += S.Grounds[next].Slides - 1;
        }
        if (entered == 0 && !struck) return;
        // Throwing a friend is help, not a blow.
        if (!Hostile(by, target)) return;
        then.Add(new(Moment.Pushed, by, target, a.Tags, from, 1, 0, target.Statuses));
        if (struck) then.Add(new(Moment.Impact, by, target, a.ImpactTags, target.At, 1, 0, target.Statuses));
    }

    /// <summary>The pushed one and whoever it hits take the same damage, straight through armour.</summary>
    void Collide(Fighter by, Ability a, Fighter target, Hex into, int left, decimal scale, string source, List<Happened> then)
    {
        var hex = S.Field.IndexOf(into);
        var other = hex < 0 ? null : S.At(hex);
        var damage = a.ImpactStep * scale * Math.Min(left, T.ImpactSteps);
        Beat();
        foreach (var f in new[] { target, other })
            if (f is not null)
            {
                Feels(f, by);
                Harm(f, Whole(Through(by, f, a, a.ImpactTags, Way.Impact, damage, source).Amount), by, a.ImpactTags, source, then, (hp, ward, n) => new Impact(f.Name, f == target ? into : f.Hex, n, hp, ward));
            }
        if (hex >= 0 && S.Grounds[hex].Breaks) SetGround(hex, C.PlainGround, source);
        Gain(target, C.Statuses[T.ImpactStatus], 1, 0, by.Id, source);
    }
}
