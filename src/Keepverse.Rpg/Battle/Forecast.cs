namespace Keepverse.Rpg;

/// <summary>What the enemies will do if the player does nothing more: the battle played forward on a copy, until
/// each has acted once. Until the player has another turn it is certain; after that it is a guess.</summary>
public static class Forecast
{
    /// <remarks>Stacks of the player that are about to go their own way are told too: they ask for no order.</remarks>
    public static IReadOnlyList<IntentView> Intents(BattleState state)
    {
        static bool Unasked(Fighter f) => f.Side == Side.Enemy || f.Astray;
        if (state.Current is null) return Array.Empty<IntentView>();
        var r = new Resolver(state.Copy());
        var waiting = r.S.Living.Where(f => Unasked(f) && !f.Begun || f.Side == Side.Enemy).Select(f => f.Id).ToHashSet();
        var intents = new List<IntentView>();
        var sure = true;
        if (r.S.Current!.Begun) r.Finish(r.S.Current);
        while (waiting.Count > 0 && r.S.Outcome == Outcome.None)
        {
            Fighter? next = null;
            r.Advance(f => (next = Unasked(f) ? f : null) is not null);
            if (next is null)
            {
                if (r.S.Current is not { } passing) break;
                sure = false;
                r.Finish(passing);
                continue;
            }
            if (!waiting.Remove(next.Id))
            {
                if (next.Side == Side.Enemy) break;
                r.Advance(f => f != next);
                continue;
            }
            var from = r.Events.Count;
            var played = false;
            r.Advance(_ => played || !(played = true));
            intents.Add(Read(next, r.Events.Skip(from).ToArray(), sure));
        }
        return intents;
    }

    static IntentView Read(Fighter f, IReadOnlyList<BattleEvent> events, bool sure)
    {
        // The first use after its own move is the choice; what landed before belongs to marks it made earlier.
        var turn = events.SkipWhile(e => e is not Turn).Skip(1).TakeWhile(e => e is not Turn).ToArray();
        var path = turn.OfType<Moved>().Where(m => m.Actor == f.Name && m.How is "walk" or "fly" or "dash" or "charge").SelectMany(m => m.Path).ToArray();
        var act = turn.OfType<Acted>().LastOrDefault(a => a.Actor == f.Name);
        var hits = turn.SkipWhile(e => e != act).OfType<Hit>().Where(h => h.By == f.Name).ToArray();
        var healed = turn.SkipWhile(e => e != act).OfType<Healed>().FirstOrDefault(h => h.Source == act?.Skill);
        var target = hits.FirstOrDefault()?.Actor ?? healed?.Actor;
        var (ready, leaves) = (turn.OfType<Prepared>().LastOrDefault(p => p.Actor == f.Name), turn.OfType<Left>().Any(l => l.Actor == f.Name));
        if (ready is not null && target is null) return new(f.Name, path, null, ready.Skill, 0, sure) { Marks = ready.Area };
        return new IntentView(f.Name, path, target, act?.Skill, target is null ? 0 : hits.Length > 0 ? hits.Where(h => h.Actor == target).Sum(h => h.Amount) : healed!.Amount, sure) { Leaves = leaves };
    }
}
