using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Plays one change on a battle and writes down what happened. Its state is its own copy. Each file of
/// this class holds one rule: hits, pushes, statuses, ground, triggers, movement, skills, turns.</summary>
internal sealed partial class Resolver
{
    public Resolver(BattleState state) => (S, C, T) = (state, state.Content, state.Content.Tuning);

    public BattleState S { get; }
    public List<BattleEvent> Events { get; } = new();

    readonly RpgContent C;
    readonly Tuning T;
    int _beat;

    void Beat() => _beat++;

    void Emit(string source, BattleEvent e)
    {
        // One walk is one event until something interrupts it.
        if (e is Moved m && Events.Count > 0 && Events[^1] is Moved last && last.Actor == m.Actor && last.How == m.How && last.Source == source)
            Events[^1] = last with { Path = last.Path.Concat(m.Path).ToArray() };
        else
            Events.Add(e with { Beat = _beat, Source = source });
    }

    /// <summary>Something triggers may answer, kept until the blow that caused it is over.</summary>
    /// <param name="Had">What the other one carried just before.</param>
    readonly record struct Happened(Moment When, Fighter Owner, Fighter? Other, TagSet Tags, int Hex, int Distance, int Damage, IReadOnlyList<Status> Had);

    bool Hostile(Fighter a, Fighter b) => a.Side != b.Side || a == _wild && a != b;

    /// <summary>Who strikes friend and foe alike right now.</summary>
    Fighter? _wild;

    bool FirstUse(Fighter who, string what, Limit limit)
    {
        if (limit == Limit.None) return true;
        if (S.Used.Contains((who.Id, what, limit == Limit.Round))) return false;
        S.Used.Add((who.Id, what, limit == Limit.Round));
        return true;
    }
}
