namespace Keepverse.Rpg;

/// <summary>What the enemies will do if the player does nothing more: the battle played forward on a copy, until
/// each has acted once. Until the player has another turn it is certain; after that it is a guess.</summary>
public static class Forecast
{
    /// <remarks>Stacks of the player that are about to go their own way are told too: they ask for no order. Who is quick enough to
    /// act twice before the player can answer is told twice.</remarks>
    public static IReadOnlyList<IntentView> Intents(BattleState state)
    {
        static bool Unasked(Fighter f) => f.Side == Side.Enemy || f.Astray;
        if (state.Current is null) return Array.Empty<IntentView>();
        state = state.SeenBy(Side.Warband);
        var r = new Resolver(state.Copy());
        var waiting = r.S.Living.Where(f => Unasked(f) && !f.Begun || f.Side == Side.Enemy).Select(f => f.Id).ToHashSet();
        var intents = new List<IntentView>();
        var sure = true;
        if (r.S.Current!.Begun) r.Finish(r.S.Current);
        while ((waiting.Count > 0 || sure) && r.S.Outcome == Outcome.None)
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
            // What has become of it before the player can answer is worth telling, however often it acts.
            var told = waiting.Remove(next.Id) || sure;
            var from = r.Events.Count;
            var played = false;
            r.Advance(_ => played || !(played = true));
            waiting.RemoveWhere(id => !r.S.All[id].Alive);
            if (!told) continue;
            // Once it has one, it is counted from there how long it still takes.
            sure &= !r.Open;
            var bears = r.S.BorneBy(next).Any();
            var goes = bears && (next.Left || Minds.Leaves(r.S, next));
            intents.Add(Read(state.Content, next, r.Events.Skip(from).ToArray(), sure) with { Off = !goes ? null : next.Left ? 1 : 1 + Resolver.TurnsToLeave(r.S, next), Stays = bears && !goes });
        }
        return intents;
    }

    /// <summary>The field as it would be if everything this one has marked landed now.</summary>
    internal static (BattleState State, IReadOnlyList<BattleEvent> Events) Landed(BattleState state, int owner)
    {
        var r = new Resolver(state.Copy());
        r.LandMarks(r.S.All[owner]);
        return (r.S, r.Events);
    }

    internal static IReadOnlyList<Harm> Harms(BattleState state, Mark m)
    {
        var alone = state.Copy();
        alone.Marks = new[] { m };
        return Harms(Landed(alone, m.Owner).Events);
    }

    /// <summary>Everyone hurt in what happened. All that comes of a blow belongs to it: being thrown into something, and whatever
    /// that sets off.</summary>
    static IReadOnlyList<Harm> Harms(IReadOnlyList<BattleEvent> events)
    {
        var fell = events.OfType<ActorFell>().Select(f => f.Actor).ToHashSet();
        return events.Select(e => e switch { Hit h => (h.Actor, h.Amount), Impact i => (i.Actor, i.Amount), Tick t => (t.Actor, t.Amount), _ => (Actor: "", Amount: 0) })
            .Where(x => x.Amount > 0).GroupBy(x => x.Actor, StringComparer.Ordinal).Select(g => new Harm(g.Key, g.Sum(x => x.Amount), fell.Contains(g.Key))).ToArray();
    }

    static IntentView Read(RpgContent c, Fighter f, IReadOnlyList<BattleEvent> events, bool sure)
    {
        // The last Main after its own move is the choice; what landed before belongs to marks it made earlier.
        var turn = events.SkipWhile(e => e is not Turn).Skip(1).TakeWhile(e => e is not (Turn or RoundEnd)).ToArray();
        var acts = turn.OfType<Acted>().Where(a => a.Actor == f.Name).ToArray();
        bool IsQuick(Acted a) => c.Skills[a.Skill].Slot == Slot.Quick;
        var (act, quick) = (acts.LastOrDefault(a => !IsQuick(a)), acts.FirstOrDefault(IsQuick));
        IReadOnlyList<Hex> Steps(Func<Moved, bool> which) => turn.OfType<Moved>().Where(m => m.Actor == f.Name && m.How is not "pushed" && which(m)).SelectMany(m => m.Path).ToArray();
        var path = Steps(m => m.Source != quick?.Skill);
        var main = turn.SkipWhile(e => e != act).ToArray();
        var hits = main.OfType<Hit>().Where(h => h.By == f.Name).ToArray();
        var harms = Harms(turn);
        var healed = main.OfType<Healed>().FirstOrDefault(h => h.Source == act?.Skill);
        // What it does to itself alone is aimed at itself.
        var target = act is null ? null : hits.FirstOrDefault()?.Actor ?? healed?.Actor ?? (act.Target == f.Name ? f.Name : null);
        var (ready, leaves) = (turn.OfType<Prepared>().LastOrDefault(p => p.Actor == f.Name && p.Source != quick?.Skill), turn.OfType<Left>().Any(l => l.Actor == f.Name));
        var with = quick is null ? null : new QuickIntent(quick.Skill, quick.Target, Steps(m => m.Source == quick.Skill) is { Count: > 0 } steps ? steps : quick.Area, act is null || Array.IndexOf(turn, quick) < Array.IndexOf(turn, act));
        // At whom it will lower its head is its own thought until it does. Whoever looks along the lines can guess.
        if (ready is not null && target is null) return new(f.Name, Array.Empty<Hex>(), null, ready.Skill, 0, sure) { Harms = harms };
        return new IntentView(f.Name, path, target, act?.Skill, target is null ? 0 : hits.Length > 0 ? Harms(main).First(h => h.Actor == target).Amount : healed?.Amount ?? 0, sure) { Leaves = leaves, Quick = with, Harms = harms, Takes = turn.OfType<TakenUp>().Where(t => t.Actor == f.Name).Select(t => new TakeView(t.Owner, t.At)).ToArray() };
    }
}
