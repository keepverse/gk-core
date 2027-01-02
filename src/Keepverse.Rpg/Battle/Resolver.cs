using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Plays one change on a battle and writes down what happened. Its state is its own copy. Each file of
/// this class holds one rule: hits, pushes, statuses, ground, triggers, movement, skills, turns.</summary>
internal sealed partial class Resolver
{
    /// <param name="real">It happens. Everything else is only thought of: a preview, a forecast, the trials of a mind. Those never see a roll.</param>
    public Resolver(BattleState state, bool real = false) => (S, C, T, _fate) = (state, state.Content, state.Content.Tuning, real ? new Rolls(state) : new Guess());

    readonly IFate _fate;
    /// <summary>Something in it may come otherwise, for it hangs on chance.</summary>
    public bool Open => _fate is Guess { Open: true };

    public BattleState S { get; }
    public List<BattleEvent> Events { get; } = new();

    readonly RpgContent C;
    readonly Tuning T;
    int _beat;

    void Beat() => _beat++;

    /// <param name="hid">Whether the one it is about hid before it, where it changes just that.</param>
    void Emit(string source, BattleEvent e, bool? hid = null)
    {
        if (e is IOfActor { Actor: var who } && S.All.FirstOrDefault(f => f.Name == who) is { } about && (hid ?? about.Hidden))
            e = e with { Unknown = about.Side == Side.Enemy ? Side.Warband : Side.Enemy };
        // One walk is one event until something interrupts it.
        if (e is Moved m && Events.Count > 0 && Events[^1] is Moved last && last.Actor == m.Actor && last.How == m.How && last.Source == source && last.Unknown == m.Unknown)
            Events[^1] = last with { Path = last.Path.Concat(m.Path).ToArray() };
        else
            Events.Add(e with { Beat = _beat, Source = source });
    }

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
