using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    /// <summary>A blow that answers one is landing. Nobody answers an answer, or two who do would not stop before one is dead.</summary>
    bool _answering;

    void Fire(Happened h)
    {
        if (!h.Owner.Alive) return;
        foreach (var ready in h.Owner.Stats.Triggers(h.When))
            if (h.Owner.Alive && ready.For.Covers(h.Tags) && Met(ready.Rule, h)) Run(ready, h);
    }

    bool Met(TriggerRule r, Happened h)
    {
        if (r.OtherHad is { } had && !h.Had.Any(s => s.Id == had && !s.Immune)) return false;
        if (h.Distance < r.Distance || r.Without.Any(h.Tags.Has)) return false;
        return r.Ground.Count == 0 || PlaceOf(r, h) is var at and >= 0 && r.Ground.Contains(S.Grounds[at].Id);
    }

    static int PlaceOf(TriggerRule r, Happened h) => r.At switch
    {
        "self" => h.Owner.At,
        "hex" => h.Hex,
        _ => h.Other?.At ?? -1,
    };

    IReadOnlyList<Fighter> Receivers(TriggerRule r, Happened h)
    {
        switch (r.At)
        {
            case "self": return new[] { h.Owner };
            case "other": return h.Other is { Alive: true } o ? new[] { o } : Array.Empty<Fighter>();
            case "aroundOther": return h.Other is null ? Array.Empty<Fighter>() : S.Living.Where(f => Hostile(h.Owner, f) && f != h.Other && S.Adjacent(f, h.Other)).ToArray();
            case "lone": return S.Living.Where(f => Hostile(h.Owner, f)).OrderByDescending(f => f.Lone).ThenBy(f => f.Hex.DistanceTo(h.Owner.Hex)).ThenBy(f => f.Id).Take(1).ToArray();
            default: return Array.Empty<Fighter>();
        }
    }

    /// <summary>A trigger that would do nothing neither shows nor uses up its limit.</summary>
    void Run(Ready ready, Happened h)
    {
        var (r, owner) = (ready.Rule, h.Owner);
        var on = Receivers(r, h);
        var shown = false;
        switch (r.Effect)
        {
            case Effect.Strike:
                var doers = r.ByManaged ? S.Living.Where(f => f.Side == owner.Side && f.IsManagedBy(owner)).ToArray() : new[] { owner };
                var answers = r.When is Moment.HitTaken or Moment.EnemyAdjacent;
                if (_answering && r.When == Moment.HitTaken) break;
                foreach (var (doer, target) in doers.SelectMany(d => on.Select(t => (d, t))).Where(x => Hostile(x.d, x.t) && CanStrike(x.d, x.t, r.AnyRange, answers)).ToArray())
                {
                    if (!doer.Alive || !target.Alive || !Once()) continue;
                    var before = _answering;
                    _answering |= r.When == Moment.HitTaken;
                    FreeStrike(doer, target, ready.Amount, ready.Source, r.NoPush);
                    _answering = before;
                }
                break;
            case Effect.Heal:
                var healed = Rounding.HalfUp((r.OfDamage ? h.Damage : owner.MaxHp) * ready.Amount / 100);
                foreach (var f in on.Where(f => healed > 0 && f.Wound > 0))
                    if (Once()) Heal(f, healed, ready.Source);
                break;
            case Effect.ApplyStatus:
                var status = C.Statuses[r.What!];
                foreach (var f in on)
                    if (Once())
                    {
                        if (status.Absorbs) GiveWard(f, status, Rounding.HalfUp(owner.MaxHp * ready.Amount / 100), owner.Id, ready.Source);
                        else Gain(f, status, 1, StrengthOf(status, owner, f, owner.Stats.Strike is { } s ? owner.Stats.Ability(s).StatusFactor : 1), owner.Id, ready.Source);
                    }
                break;
            case Effect.CopyStatus:
                foreach (var f in on)
                    if (Once())
                        foreach (var s in h.Had.Where(s => s.Id == r.What && !s.Immune)) Gain(f, C.Statuses[s.Id], s.Stacks, s.Amount, owner.Id, ready.Source);
                break;
            case Effect.SpendStatus:
                foreach (var f in on.Where(f => f.Statuses.Any(s => s.Id == r.What && !s.Immune)))
                    if (Once()) Spend(f, r.What!, ready, owner);
                break;
            case Effect.MakeGround:
                if (PlaceOf(r, h) is var at and >= 0 && !S.Grounds[at].BlocksMove && S.Grounds[at].Id != r.What && Once()) SetGround(at, C.Grounds[r.What!], ready.Source);
                break;
            case Effect.RegainMain:
                if (owner == S.Current && Once()) S.Mains++;
                break;
            case Effect.DelayedHit:
                // One mark of a kind: who has already named a place lets it stand.
                foreach (var f in on.Where(_ => S.Marks.All(m => m.Owner != owner.Id || m.Skill != r.What)))
                    if (Once())
                    {
                        var skill = owner.Stats.Ability(r.What!);
                        S.Marks = S.Marks.Append(new Mark(owner.Id, skill.Id, Aim.Area(S, owner.At, f.At, skill))).ToArray();
                    }
                break;
        }

        bool Once()
        {
            // One use may reach several targets, so the limit is taken with the first.
            if (shown) return true;
            if (!FirstUse(owner, r.Key, r.Limit)) return false;
            shown = true;
            Beat();
            Emit(ready.Source, new Triggered(owner.Name, r.Name ?? C.NameOf(ready.Source)));
            return true;
        }
    }

    bool CanStrike(Fighter by, Fighter target, bool anyRange, bool answers) => by.Alive && target.Alive && by.Stats.Strike is { } id
        && !(answers && by.Stats.Is("Reeling")) && (anyRange || Aim.Reaches(S, by.At, target.At, by.Stats.Ability(id)));

    void FreeStrike(Fighter by, Fighter target, decimal percent, string source, bool noPush) =>
        Blow(by, by.Stats.Ability(by.Stats.Strike!), new[] { target.At }, percent / 100, source, noPush);

    void Spend(Fighter f, string status, Ready ready, Fighter owner)
    {
        var total = f.Statuses.Where(s => s.Id == status && !s.Immune).Sum(s => s.Amount * s.Turns);
        var near = S.Living.Where(o => Hostile(owner, o) && o != f && S.Adjacent(o, f)).ToArray();
        Lose(f, status, ready.Source);
        var then = new List<Happened>();
        var burst = new Status(status, 1, total, 1, 0, false, owner.Id);
        TakeTick(f, burst, total, then);
        foreach (var o in near) TakeTick(o, burst, total * ready.Amount / 100, then);
        foreach (var h in then) Fire(h);
    }
}
