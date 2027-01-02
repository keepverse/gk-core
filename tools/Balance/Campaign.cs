using System.Collections.Concurrent;
using System.Text.Json;
using Keepverse.Legion;
using Keepverse.Roster;
using LegionView = Keepverse.Legion.LegionView;

namespace Keepverse.Balance;

/// <summary>Whole games, one contract after another, by a player who uses everything the camp offers, and only by the game's own
/// commands. It says whether souls pile up or run out, where they go, and who does the felling.</summary>
sealed class Campaign(Arena arena)
{
    /// <param name="Kind">Of the contract: after a rest the one they came for may be gone.</param>
    /// <param name="Spent">Souls by what they were given for.</param>
    /// <param name="ByPeople">The share of enemies who fell to somebody with a name.</param>
    public sealed record Turn(int Fight, string Kind, bool Won, int Level, int Bodies, int People, int Marching, int Stars, int Souls, int Gained, IReadOnlyDictionary<string, int> Spent, int Felled, int ByPeople, int Down, int Dead);

    sealed class Player(Game game, ulong seed, string offer, bool alone)
    {
        public RunState Run = new();
        public Dictionary<string, int> Spent = new();

        public bool Do(string command, object give)
        {
            var (souls, reply) = (Purse.Of(Run), game.Send(Run, command, JsonSerializer.SerializeToElement(give, Game.Json)));
            if (reply.Refusal is not null) return false;
            Run = reply.Run!;
            if (Purse.Of(Run) < souls) Spent[command] = Spent.GetValueOrDefault(command) + souls - Purse.Of(Run);
            return true;
        }
        public T See<T>(string page) => (T)game.Read(Run, page).Value!;
        public RpgContent C => game.Rules.Content;

        public void Begin()
        {
            var (dice, t) = (new Random((int)seed), game.Rules.Content.Tuning);
            var preset = C.Presets.All[dice.Next(C.Presets.All.Count)];
            Run = new Run(game.Rules).Create(seed * 7919, preset.Name, preset.Species, preset.Weapon, alone ? Keepverse.Rpg.Run.Alone : preset.Stack, preset.Scores).Run;
        }

        /// <summary>Everything a player does in camp before the next contract.</summary>
        public void Camp()
        {
            Dress();
            foreach (var p in Run.People.ToArray()) Grow(p.Id);
            // A rest costs the best contract of the board: nothing to who takes another, and the very thing to who came for it.
            bool Hurt(string who, int tier) => Run.Find(who)?.Kept.Of<Wound>("wounds") is { } w && w.Tier >= tier;
            if (Run.Offers.Count > 1 && Run.Offers[^1].Kind != offer && Run.People.Any(p => p.Legion is null && Hurt(p.Id, 1))) Do("camp.rest", new { });
            // The player themselves never marches one fall from death: souls first, then time.
            while (Hurt(Run.Player, 3) && (Do("wound.tend", new { who = Run.Player }) || Do("camp.rest", new { }))) { }
            // Whoever goes alone calls nobody and leads nobody.
            if (alone) return;
            foreach (var p in Run.People.Where(p => p.Id != RunState.HeroId && Hurt(p.Id, 2)).ToArray()) Do("legion.station", new { who = p.Id, marches = false });

            while (Run.People.Count < Math.Min(7, 2 + Run.Stacks.Sum(s => s.Bodies) / 3) && Do("altar.call", new { rite = "rite.open", count = 1 })) { }
            foreach (var f in See<PactsView>("pacts").People.Where(p => p.Refuses)) Do("pact.ritual", new { who = f.Who });
            Fuse();
            foreach (var p in Run.People.Skip(1).Where(p => p.Legion is not null && p.Kept.Of<Wound>("wounds") is not { Tier: > 1 }).OrderByDescending(p => C.Species[p.Species].Rarity).ThenByDescending(p => p.Xp).ToArray())
                if (Run.People.Count(x => x.Legion is null) < 5 && !Do("legion.station", new { who = p.Id, marches = true }) && Do("pact.bind", new { who = p.Id })) Do("legion.station", new { who = p.Id, marches = true });
            if (See<PatronView>("patron") is { Who: null, Lends.Count: > 0 } patron) Do("patron.name", new { who = patron.Lends.MaxBy(l => l.Power)!.Who });
            // As many bodies as can be led, with something left for the next call.
            foreach (var b in See<AltarView>("altar").Bodies.OrderBy(b => b.Have > 0 ? 0 : 1).ThenByDescending(b => b.Price).ToArray())
                for (var n = Math.Min(40, (Purse.Of(Run) - (Run.Stacks.Sum(s => s.Bodies) < 12 ? 0 : 200)) / b.Price); n > 0; n /= 2)
                {
                    var (before, spent) = (Run, new Dictionary<string, int>(Spent));
                    if (Do("altar.bodies", new { species = b.Kind, bodies = n }) && See<LegionView>("legion").Stacks.Any(s => s.Control < 100)) (Run, Spent) = (before, spent);
                }
            while (Purse.Of(Run) >= 2400 && Do("altar.call", new { rite = "rite.open", count = 10 })) Fuse();
            foreach (var s in See<LegionView>("legion").Stacks.Where(s => s.Control < 100))
                foreach (var l in See<LegionView>("legion").Leaders.Where(l => l.Marches))
                {
                    var (before, was) = (Run, See<LegionView>("legion").Stacks.Min(x => x.Control));
                    if (Do("legion.lead", new { stack = s.Id, who = l.Id }) && See<LegionView>("legion").Stacks.Min(x => x.Control) <= was) Run = before;
                }
            foreach (var s in See<OutfitsView>("outfits").Stacks)
            {
                Do("outfit.fill", new { stack = s.Stack });
                foreach (var p in s.Places.Where(p => p.On is null))
                    foreach (var o in p.Offers) if (Do("outfit.give", new { stack = s.Stack, id = o.Id })) break;
            }
        }

        /// <summary>Points the way their kind spends them, then every node that opens.</summary>
        void Grow(string who)
        {
            var share = C.Species[Run.Find(who)!.Species].Share;
            while (share.OrderBy(a => Run.Find(who)!.Scores.GetValueOrDefault(a.Key) * 1000.0 / Math.Max(1, a.Value)).Any(a => a.Value > 0 && Do("attribute.raise", new { attribute = a.Key, who }))) { }
            while (C.Nodes.All.Any(n => !Run.Find(who)!.Nodes.Contains(n.Id) && Do("tree.open", new { node = n.Id, who }))) { }
        }

        /// <summary>Whatever lies in the bag goes to whoever marches and has nothing there; the best of it first.</summary>
        void Dress()
        {
            GearSlot Slot(Item i) => C.Bases[i.Base].Slot;
            foreach (var i in Run.Bag.OrderByDescending(i => i.Rarity).ThenByDescending(i => i.Level).ToArray())
                if (Run.People.Where(p => p.Legion is null).FirstOrDefault(p => p.Worn.All(w => Slot(w) != Slot(i)) || p.Worn.First(w => Slot(w) == Slot(i)) is var w && (w.Rarity, w.Level).CompareTo((i.Rarity, i.Level)) < 0) is { } p)
                {
                    var before = Run;
                    // Not what sends the troops home.
                    if (Do("gear.wear", new { item = i.Id, who = p.Id }) && Run.March(game.Rules, Run.Leaders(game.Rules)).Any(b => game.Rules.Stats(b).StartBodies == 0)) Run = before;
                }
        }

        /// <summary>Two into a rarer third where the book has it, and a star for the best from those nobody needs.</summary>
        void Fuse()
        {
            string[] Spare() => Run.People.Where(p => p.Id != RunState.HeroId && p.Legion is not null).OrderByDescending(p => C.Species[p.Species].Rarity).ThenByDescending(p => p.Xp).Skip(6).Select(p => p.Id).ToArray();
            for (var tries = 0; tries < 40; tries++)
            {
                var (spare, view) = (Spare(), See<FusionView>("fusion"));
                if (view.Book.Select(b => spare.Where(b.Ready.Contains).ToArray()).Any(x => x.Any(a => x.Any(b => a != b && Do("fusion.make", new { first = a, second = b }))))) continue;
                if (!view.People.Where(p => p.Takes is not null && Run.Find(p.Who) is { Legion: null }).OrderByDescending(p => p.Stars).Any(p =>
                    view.People.Where(o => spare.Contains(o.Who) && o.Rung == p.Rung).Take(p.Takes!.Value).Select(o => o.Who).ToArray() is var given && given.Length == p.Takes && Do("fusion.star", new { who = p.Who, given }))) return;
            }
        }
    }

    /// <param name="auto">Everybody fights by themselves; otherwise the simple player gives the orders.</param>
    public IReadOnlyList<Turn> Play(int games, int fights, string offer, bool auto, int cores, bool alone = false)
    {
        var (turns, game) = (new ConcurrentBag<Turn>(), arena.Game());
        Parallel.For(1, games + 1, new ParallelOptions { MaxDegreeOfParallelism = cores }, g =>
        {
            var p = new Player(game, (ulong)g, offer, alone);
            p.Begin();
            for (var n = 1; n <= fights && p.Run.Over is null; n++)
            {
                p.Spent.Clear();
                p.Camp();
                var kind = (p.Run.Offers.FirstOrDefault(o => o.Kind == offer) ?? p.Run.Offers[0]).Kind;
                var (souls, bodies, people) = (Purse.Of(p.Run), p.Run.Stacks.Where(s => s.Legion is null).Sum(s => s.Bodies), p.Run.People.Count);
                if (!p.Do("contract.take", new { contract = (p.Run.Offers.FirstOrDefault(o => o.Kind == offer) ?? p.Run.Offers[0]).Id })) break;
                var run = new Run(game.Rules);
                while (p.Run.Live!.Outcome == Outcome.None) p.Run = run.Act(p.Run, auto ? BattleCommand.Auto : Greedy.Choose(p.Run.Live)).Run;
                var story = FightStory.Of(game.Rules, p.Run);
                var named = p.Run.Live.Fighters.Where(f => f.Side == Side.Warband && f.Build.Unique).Select(f => f.Name).ToHashSet();
                var (felled, won, down, marching) = (story.Fallen.Where(f => f.Side == Side.Enemy).ToArray(), story.Won, p.Run.Live.Fighters.Count(f => named.Contains(f.Name) && f.Fell), named.Count - 1);
                p.Do("battle.leave", new { });
                turns.Add(new(n, kind, won, p.Run.Hero.Level(p.C), bodies, people, marching, p.See<FusionView>("fusion").People.Sum(x => x.Stars), souls, Purse.Of(p.Run) - souls, new Dictionary<string, int>(p.Spent), felled.Length, felled.Count(f => f.By is { } by && named.Contains(by)), down, p.Run.Dead.Count));
                if (!alone && p.See<LegionView>("legion").After?.Yielded is { } y) for (var take = y.Bodies; take > 0 && !(p.Run is var before && p.Do("legion.accept", new { bodies = take }) && (p.See<LegionView>("legion").Stacks.All(s => s.Control >= 100) || Back(p, before))); take /= 2) { }
                if (p.Run.Spoils is { } s) p.Do("drop.take", new { item = s.Items.OrderByDescending(i => i.Rarity).First().Id });
                if (p.See<WoundsView>("wounds").New.Count > 0) p.Do("wound.farewell", new { });
            }
        });
        return turns.ToArray();
        static bool Back(Player p, RunState before) { p.Run = before; return false; }
    }
}
