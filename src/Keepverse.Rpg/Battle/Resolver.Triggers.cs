using Keepverse.Actor;

namespace Keepverse.Rpg;

internal sealed partial class Resolver
{
    /// <summary>A blow that answers one is landing. Nobody answers an answer, or two who do would not stop before one is dead.</summary>
    bool _answering;

    /// <summary>How many triggers deep this is: what answers an answer is caused by it, whatever it is, and there is one end for all.</summary>
    int _deep;

    void Fire(Happened h)
    {
        if (_deep < T.ChainDepth) Answer(h);
        foreach (var s in h.Owner.Statuses.Where(s => !s.Immune && C.Statuses[s.Id].EndsAt.Contains(h.When)).ToArray()) Lose(h.Owner, s.Id, s.Id);
    }

    void Answer(Happened h)
    {
        foreach (var ready in h.Owner.Stats.Triggers(h.When))
            if (h.Owner.Alive && ready.For.Covers(h.Tags) && ready.Rule.Met(S, ready.Rule, h) && !(_answering && h.When == Moment.HitTaken && ready.Rule.Effect.Id == Effects.Strike))
            {
                _deep++;
                ready.Rule.Effect.Do(new Hand(this, ready, h));
                _deep--;
            }
    }

    IReadOnlyList<Fighter> Receivers(TriggerRule r, Happened h)
    {
        switch (r.At)
        {
            case "self": return new[] { h.Owner };
            case "other": return h.Other is { Alive: true } o ? new[] { o } : Array.Empty<Fighter>();
            case "aroundOther": return h.Other is null ? Array.Empty<Fighter>() : S.Living.Where(f => Hostile(h.Owner, f) && f != h.Other && S.Adjacent(f, h.Other)).ToArray();
            case "lone": return S.Living.Where(f => Hostile(h.Owner, f) && S.Sees(h.Owner.Side, f)).OrderByDescending(f => f.Lone).ThenBy(f => f.Hex.DistanceTo(h.Owner.Hex)).ThenBy(f => f.Id).Take(1).ToArray();
            default: return Array.Empty<Fighter>();
        }
    }

    /// <summary>What one trigger may do to this fight while it answers.</summary>
    sealed class Hand : IHand
    {
        readonly Resolver _r;
        readonly Ready _ready;
        bool _shown;

        public Hand(Resolver r, Ready ready, Happened h) => (_r, _ready, Because, On) = (r, ready, h, r.Receivers(ready.Rule, h));

        public BattleState Field => _r.S;
        public TriggerRule Rule => _ready.Rule;
        public Happened Because { get; }
        public decimal Amount => _ready.Amount;
        public string Source => _ready.Source;
        public Fighter Owner => Because.Owner;
        public IReadOnlyList<Fighter> On { get; }
        public int Place => Rule.PlaceOf(Because);

        public bool Once()
        {
            // One use may reach several targets, so the limit is taken with the first.
            if (_shown) return true;
            if (!_r.FirstUse(Owner, Rule.Key, Rule.Limit)) return false;
            _shown = true;
            _r.Beat();
            _r.Emit(Source, new Triggered(Owner.Name, Rule.Name ?? _r.C.NameOf(Source)));
            return true;
        }

        public bool CanStrike(Fighter by, Fighter target) => _r.Hostile(by, target) && _r.CanStrike(by, target, Rule.AnyRange, Rule.When is Moment.HitTaken or Moment.EnemyAdjacent);

        public void Strike(Fighter by, Fighter target)
        {
            var before = _r._answering;
            _r._answering |= Rule.When == Moment.HitTaken;
            _r.FreeStrike(by, target, Amount, Source, Rule.NoPush);
            _r._answering = before;
        }

        public void Heal(Fighter f, int amount) => _r.Heal(f, amount, Source);
        public void Gain(Fighter f, string status, int stacks, decimal amount) => _r.Gain(f, _r.C.Statuses[status], stacks, amount, Owner.Id, Source);
        public decimal StrengthOf(string status, Fighter on) => Resolver.StrengthOf(_r.C.Statuses[status], Owner, on, Owner.Stats.Strike is { } s ? Owner.Stats.Ability(s).StatusFactor : 1);
        public void Ward(Fighter f, string status, int amount) => _r.GiveWard(f, _r.C.Statuses[status], amount, Owner.Id, Source);
        public void Burst(Fighter f, string status, decimal percentBeside) => _r.Burst(f, status, percentBeside, Owner, Source);
        public void Ground(int hex, string ground) => _r.SetGround(hex, _r.C.Grounds[ground], Source);
        public void AnotherMain() => _r.S.Mains++;

        public void Mark(string skill, int hex)
        {
            var a = Owner.Stats.Ability(skill);
            _r.S.Marks = _r.S.Marks.Append(new Mark(Owner.Id, a.Id, Aim.Area(_r.S, Owner.At, hex, a))).ToArray();
        }
    }

    bool CanStrike(Fighter by, Fighter target, bool anyRange, bool answers) => by.Alive && target.Alive && by.Stats.Strike is { } id
        && !(answers && by.Stats.Is("Reeling")) && (anyRange || Aim.Reaches(S, by.At, target.At, by.Stats.Ability(id)));

    void FreeStrike(Fighter by, Fighter target, decimal percent, string source, bool noPush)
    {
        ShowItself(by);
        Blow(by, by.Stats.Ability(by.Stats.Strike!), new[] { target.At }, percent / 100, source, noPush);
    }

    /// <summary>Whoever does something is about to be seen doing it.</summary>
    void ShowItself(Fighter f) => Fire(new(Moment.Acts, f, null, TagSet.Any, f.At, 0, 0, Array.Empty<Status>()));

    void Burst(Fighter f, string status, decimal percentBeside, Fighter owner, string source)
    {
        var total = f.Statuses.Where(s => s.Id == status && !s.Immune).Sum(s => s.Amount * S.Ticks(s));
        var near = S.Living.Where(o => Hostile(owner, o) && o != f && S.Adjacent(o, f)).ToArray();
        Lose(f, status, source);
        var then = new List<Happened>();
        var burst = new Status(status, 1, total, 0, owner.Id);
        TakeTick(f, burst, total, then);
        foreach (var o in near) TakeTick(o, burst, total * percentBeside / 100, then);
        foreach (var h in then) Fire(h);
    }
}
