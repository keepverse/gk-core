using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    void SetGround(int hex, GroundEntry ground, string source, bool forGood = false)
    {
        var same = S.Grounds[hex] == ground;
        // Making a ground again renews it, but never puts a limit on one that stays.
        if (same && S.GroundLeft[hex] == 0) return;
        (S.Grounds[hex], S.GroundLeft[hex]) = (ground, forGood ? 0 : ground.Lasts);
        if (same) return;
        Emit(source, new Ground(S.Field.Hexes[hex], ground.Id));
        if (S.At(hex) is { } there) Fire(new(Moment.GroundTurned, there, null, TagSet.Any, hex, 0, 0, Array.Empty<Status>()));
    }

    /// <summary>What the elements of a hit do to the hex it lands on.</summary>
    void React(Fighter by, Ability a, int hex, Fighter? target, decimal scale, string source, List<Happened> then)
    {
        foreach (var e in C.Elements.All)
        {
            if (!a.Tags.Has(e.Id)) continue;
            if (target is not null && e.Conducts is { } carrier && S.Grounds[hex].Id == carrier)
                foreach (var f in Connected(hex).Select(S.At).ToArray())
                    if (f is not null && f.Alive && f != target) Land(by, a, f, scale * e.ConductShare / 100, source, then, carried: true);
            if (e.Changes.TryGetValue(S.Grounds[hex].Id, out var becomes)) SetGround(hex, C.Grounds[becomes], source);
        }
    }

    IReadOnlyList<int> Connected(int hex)
    {
        var found = new List<int> { hex };
        for (var i = 0; i < found.Count; i++)
            for (var d = 0; d < 6; d++)
                if (S.Field.Neighbour(found[i], d) is var n and >= 0 && S.Grounds[n] == S.Grounds[hex] && !found.Contains(n)) found.Add(n);
        return found;
    }

    void Wash(Fighter f)
    {
        if (S.Grounds[f.At].Clears is { } status) Lose(f, status, S.Grounds[f.At].Id);
    }

    void Kindle(Fighter f)
    {
        var g = S.Grounds[f.At];
        if (g.Grants is { } status) Gain(f, C.Statuses[status], 1, f.MaxHp * g.GrantShare / 100, -1, g.Id);
    }

    /// <summary>Spread first, then age, then whatever the twists close in.</summary>
    void EndRoundGround()
    {
        Beat();
        var spreading = Enumerable.Range(0, S.Field.Count).Where(i => S.Grounds[i].SpreadsTo is not null).ToArray();
        foreach (var i in spreading)
        {
            var ground = S.Grounds[i];
            for (var d = 0; d < 6; d++)
                if (S.Field.Neighbour(i, d) is var n and >= 0 && S.Grounds[n].Id == ground.SpreadsTo) SetGround(n, ground, ground.Id);
        }
        for (var i = 0; i < S.Field.Count; i++)
            if (S.GroundLeft[i] > 0 && --S.GroundLeft[i] == 0) SetGround(i, C.PlainGround, S.Grounds[i].Id);
        foreach (var (id, ring) in S.Twists.Select(id => (id, C.Twists[id].Ring)))
        {
            if (ring is null || S.Round < ring.Round) continue;
            var closing = S.Radius - (S.Round - ring.Round);
            foreach (var i in Enumerable.Range(0, S.Field.Count).Where(i => S.Field.Hexes[i].DistanceTo(default) == closing && !S.Grounds[i].BlocksMove))
                SetGround(i, C.Grounds[ring.Ground], id, forGood: true);
        }
    }
}
