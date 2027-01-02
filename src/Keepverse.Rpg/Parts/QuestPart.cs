using System.Text.Json;
using Keepverse.World;

namespace Keepverse.Rpg;

/// <summary>Something people of the camp may ask for.</summary>
/// <param name="Asks">What it takes: one of <see cref="Errands"/>.</param>
/// <param name="Share">In a hundred: how many of those who are out there it is about.</param>
/// <param name="Days">How long they wait for it.</param>
/// <param name="Pays">What they may give for it; one of these is drawn.</param>
public sealed record QuestEntry(string Id, string Name, string Text, string Asks, int Share, int Days, IReadOnlyList<Pay> Pays) : Entry(Id, Name, Text);

/// <param name="Good">What they give, or</param>
/// <param name="Joins">the species of those who come along.</param>
public sealed record Pay(string? Good, string? Joins, int Count);

/// <summary>The three things a quest can ask for. Each reads from the chronicle or the bags whether it is done.</summary>
public static class Errands
{
    public const string Fell = "fell", Bring = "bring", Ward = "ward";
}

/// <summary>What was asked for, when it was taken on.</summary>
/// <param name="Of">The species, the good or the omen it is about.</param>
/// <param name="Since">The last fact before it: whatever it asks for has to happen after that.</param>
public sealed record Quest(string Id, string Record, string Of, string Place, int Need, int Until, int Since, Pay Pay, string? Land = null);

/// <param name="Done">Ids of those that are over, so that nobody asks twice.</param>
/// <param name="Shunned">Until that day nobody asks for anything, because a word was broken.</param>
public sealed record Quests(IReadOnlyList<Quest> Taken, IReadOnlyList<string> Done, int Shunned = 0)
{
    public static readonly Quests None = new(Array.Empty<Quest>(), Array.Empty<string>());
}

/// <param name="Of">The name of what it is about.</param>
/// <param name="Place">The part of the land where it was last heard of, and its middle.</param>
/// <param name="Left">Days until they stop waiting.</param>
/// <param name="State">"offered", "open", "ready", or "over" when it cannot be done any more.</param>
public sealed record QuestView(string Id, string Name, string Text, string Asks, string Of, string Place, Hex At, int Have, int Need, int Left, string State, PayView Pay);
public sealed record PayView(string Kind, string Name, string Text, int Count, bool Joins);
/// <param name="Here">Somebody of ours is at the tents, where a word can be given and kept.</param>
/// <param name="Takes">Days a contract takes.</param>
/// <param name="Shuns">So many days nobody asks for anything when a word is broken.</param>
public sealed record QuestsView(HeroBrief Hero, int Day, IReadOnlyList<QuestView> Quests, string? Nothing, bool Here, int Takes, int Shuns);

/// <summary>What people in the camp ask for. They ask only for what the land can give now, and what came of it is read from the
/// chronicle, so this part changes no other and no other knows of it.</summary>
public sealed class QuestPart : IGamePart
{
    public const string Name = "quests";
    const int Most = 3, Week = 7;

    static readonly FactKind Word = new("quest", new[] { "count" }, new[] { "quest", "of", "result" });

    readonly RpgContent _content;
    readonly WorldContent _world;
    readonly Book<QuestEntry> _quests;
    readonly GameTable _table;

    QuestPart(GameTable table, WorldContent world, Book<QuestEntry> quests)
    {
        (_table, _content, _world, _quests) = (table, table.Rules.Content, world, quests);
        foreach (var q in quests.All)
            foreach (var pay in q.Pays)
            {
                if (pay.Good is { } good) _ = _content.Goods[good]; else _ = _content.Species[pay.Joins!];
            }
    }

    /// <param name="file">The path of the records.</param>
    public static Func<GameTable, IGamePart> With(WorldContent world, string file) => With(world, JsonDocument.Parse(File.ReadAllText(file)).RootElement);

    public static Func<GameTable, IGamePart> With(WorldContent world, JsonElement records)
    {
        var quests = Book<QuestEntry>.Read("quests.json", records, n =>
        {
            var q = new QuestEntry(n.Text("id"), n.Text("name"), n.Text("text"), n.Text("asks"), n.Int("share", 0), n.Int("days"), n.Children("pays").Select(p =>
            {
                var pay = new Pay(p.TextOrNull("good"), p.TextOrNull("joins"), p.Int("count"));
                if (pay.Good is null == pay.Joins is null) throw p.Wrong("they give a good, or somebody joins");
                p.End();
                return pay;
            }).ToArray());
            if (q.Asks is not (Errands.Fell or Errands.Bring or Errands.Ward)) throw n.Wrong($"nobody can be asked to '{q.Asks}'");
            return q.Pays.Count == 0 ? throw n.Wrong("nobody works for nothing") : q;
        }, only: true);
        return table => new QuestPart(table, world, quests);
    }

    public string Id => Name;

    public IEnumerable<Page> Pages => new Page[] { new(Name, run => new(View(run))) };

    public IEnumerable<Command> Commands => new Command[] { new("quest.take", Take) { Gives = s => View(s.Run) }, new("quest.close", Close) { Gives = s => View(s.Run) } };

    public string? Named(string id) => _quests.Find(id)?.Name;

    static Quests Of(RunState run) => run.Kept.Of<Quests>(Name) ?? Quests.None;
    static RunState With(RunState run, Quests quests) => run with { Kept = run.Kept.With(Name, quests) };
    static World.World? Land(RunState run) => run.Kept.Of<LandPart.Kept>(LandPart.Name)?.World;

    public RunState Opened(RunState run)
    {
        if (run.Kept.Of<Quests>(Name) is not { } kept) return run;
        foreach (var q in kept.Taken) _ = _quests[q.Record];
        return With(run, kept);
    }

    /// <summary>What they ask for this week. It is worked out anew from how the land is, so nothing is asked that cannot be done.</summary>
    IEnumerable<Quest> Offered(RunState run, World.World w)
    {
        if (w.Day < Of(run).Shunned) yield break;
        var (kept, week, wild) = (Of(run), w.Day / Week, w.Of(Kinds.Wild).OrderBy(p => p.Id, StringComparer.Ordinal).ToArray());
        foreach (var q in _quests.All)
        {
            var draw = RandomStream.Of(w.Page.Seed, FormattableString.Invariant($"{q.Id}/{week}"));
            (string Of, int At, int Need, string Species)? about = null;
            switch (q.Asks)
            {
                case Errands.Fell when wild.Length > 0 && draw.Pick(wild) is var herd:
                    about = (herd.What, herd.At, Part(herd[Marching.Bodies], q.Share), herd.What);
                    break;
                case Errands.Bring when _content.Goods.All.Where(g => g.Asks.Count == 0 && wild.Any(p => p.What == g.From)).ToArray() is { Length: > 0 } goods && draw.Pick(goods) is var good:
                    var from = wild.Where(p => p.What == good.From).MaxBy(p => p[Marching.Bodies])!;
                    about = (good.Id, from.At, Part(from[Marching.Bodies], q.Share), from.What);
                    break;
                case Errands.Ward when w.Of(Kinds.Omen).FirstOrDefault(o => _world.Rules[o.What].Harms) is { } omen:
                    about = (omen.Id, omen.At, 1, "");
                    break;
            }
            if (about is not { } a) continue;
            // Nobody pays with what they ask for.
            var pays = q.Pays.Where(p => p.Good is null || _content.Goods[p.Good].From != a.Species).DefaultIfEmpty(q.Pays[0]).ToArray();
            var id = FormattableString.Invariant($"{q.Id}/{w.Page.Land}/{(q.Asks == Errands.Ward ? a.Of : week)}");
            if (kept.Done.Contains(id) || kept.Taken.Any(t => t.Id == id)) continue;
            yield return new(id, q.Id, a.Of, w.Page.ZoneAt(a.At).Name, a.Need, q.Asks == Errands.Ward ? w.Find(a.Of)![Warden.Due] - 1 : w.Day + q.Days, 0, draw.Pick(pays), w.Page.Land);
        }
    }

    /// <summary>What was promised to be brought and can still be.</summary>
    public IEnumerable<Pledged> Awaits(RunState run) => Land(run) is not { } w ? Array.Empty<Pledged>()
        : Of(run).Taken.Where(q => _quests[q.Record].Asks == Errands.Bring && Have(run, q, w.Day) is not null).Select(q => new Pledged(q.Of, q.Need, q.Until - w.Day));

    /// <summary>A promise that would run out while a contract lasts, and one that would not outlast two.</summary>
    public IEnumerable<string> Warns(RunState run)
    {
        if (Land(run) is not { } w) yield break;
        var takes = _table.Takes;
        foreach (var q in Of(run).Taken)
        {
            var (asks, have, left) = (_quests[q.Record].Asks, Have(run, q, w.Day), q.Until - w.Day);
            // What was done or warded off stays so; what is to be brought has to be handed over in time.
            if (have is null || left >= 2 * takes || have >= q.Need && asks != Errands.Bring) continue;
            var what = asks == Errands.Bring ? $"{q.Need} {_content.Goods[q.Of].Called(q.Need)}" : _quests[q.Record].Name;
            var waits = left == 0 ? "they wait no longer than today" : $"they wait {left} more {(left == 1 ? "day" : "days")}";
            yield return $"You gave your word ({what}): {waits}" + (left < takes ? $", and a contract takes {takes}. Take one now and it is broken." : ".")
                + (have >= q.Need ? " You have it: hand it over first." : "");
        }
    }

    static int Part(int of, int share) => Math.Max(1, (of * share + 99) / 100);

    /// <summary>How much of it is done, or null when it cannot be done any more.</summary>
    int? Have(RunState run, Quest q, int day)
    {
        var (asks, since) = (_quests[q.Record].Asks, ChroniclePart.Of(run).Read(since: q.Since));
        if (asks == Errands.Ward && since.Any(f => f.Key == $"averted/{q.Of}")) return 1;
        // What was done in time stays done, however late somebody comes to tell of it.
        if (asks == Errands.Fell) since = since.Where(f => f.Day <= q.Until);
        if (asks != Errands.Fell && day > q.Until || asks == Errands.Ward && since.Any(f => f.Key == $"came/{q.Of}")) return null;
        var fell = since.Where(f => f.Kind == ChroniclePart.FightKind.Id && f.Words["foe"] == q.Of && f.Words["from"] == LandPart.Name).Sum(f => f.Numbers["fell"]);
        if (asks == Errands.Fell) return fell < q.Need && day > q.Until ? null : fell;
        return asks switch
        {
            Errands.Bring => run.Goods.GetValueOrDefault(q.Of),
            _ => 0,
        };
    }

    /// <summary>In the camp, or on the land right beside the tents.</summary>
    static bool AtCamp(RunState run) => run.Place == "camp" || run.Place == LandPart.Name && Land(run) is { } w && w.Of(Kinds.Legion).Any(l => l.At == w.Page.Camp);

    RunStep Take(RunState run, JsonElement give)
    {
        if (!AtCamp(run)) return RunStep.No(run, "They ask for things in the camp. Go there first.");
        var (id, kept) = (Given.Text(give, "quest"), Of(run));
        if (Land(run) is not { } w || Offered(run, w).FirstOrDefault(q => q.Id == id) is not { } quest) return RunStep.No(run, "Nobody asks for that any more.");
        if (kept.Taken.Count >= Most) return RunStep.No(run, "You have given your word three times already. Keep one first.");
        var given = Written(run, w, quest, "given");
        return RunStep.To(With(given, kept with { Taken = kept.Taken.Append(quest with { Since = ChroniclePart.Of(given).Facts.Count }).ToArray() }));
    }

    /// <summary>What was asked for is done and paid, or it came to nothing.</summary>
    RunStep Close(RunState run, JsonElement give)
    {
        if (!AtCamp(run)) return RunStep.No(run, "They wait for you in the camp. Go there first.");
        var (id, kept) = (Given.Text(give, "quest"), Of(run));
        if (Land(run) is not { } w || kept.Taken.FirstOrDefault(q => q.Id == id) is not { } quest) return RunStep.No(run, "You have promised nobody that.");
        var (have, asks) = (Have(run, quest, w.Day), _quests[quest.Record].Asks);
        if (have < quest.Need) return RunStep.No(run, $"Not yet: {have} of {quest.Need}.");
        var after = With(run, new(kept.Taken.Where(q => q != quest).ToArray(), kept.Done.Append(id).ToArray(), have is null ? w.Day + Week : kept.Shunned));
        if (have is not null)
        {
            if (asks == Errands.Bring) after = Stock.Pays(after, new Dictionary<string, int> { [quest.Of] = quest.Need });
            if (quest.Pay.Good is { } good) after = after.Carrying(new Dictionary<string, int> { [good] = quest.Pay.Count });
            else if (_table.Welcome(after, quest.Pay.Joins!, quest.Pay.Count) is var step && step.Refusal is { } why) return RunStep.No(run, why);
            else after = step.Run;
        }
        return RunStep.To(Written(after, w, quest, have is null ? "broken" : "kept"));
    }

    /// <param name="result">"given", "kept" or "broken".</param>
    RunState Written(RunState run, World.World w, Quest q, string result) => run with
    {
        Kept = run.Kept.With(ChroniclePart.Name, ChroniclePart.Of(run).Write(Word, $"quest/{q.Id}/{result}", w.Day, q.Place, new[] { "hero", q.Record }, new Dictionary<string, int> { ["count"] = q.Need },
            new Dictionary<string, string> { ["quest"] = q.Record, ["of"] = w.Find(q.Of)?.What ?? q.Of, ["result"] = result }, new[] { Chronicle.Everyone })),
    };

    QuestsView View(RunState run)
    {
        if (Land(run) is not { } w) return new(_table.Pages.Brief(run), 0, Array.Empty<QuestView>(), "Nobody asks for anything yet. Go out and see the land first.", AtCamp(run), _table.Takes, Week);
        QuestView Show(Quest q, string? state)
        {
            var (record, have) = (_quests[q.Record], Have(run, q, w.Day));
            var of = record.Asks switch { Errands.Fell => _content.Species[q.Of].Name, Errands.Bring => _content.Goods[q.Of].Name, _ => _world.Rules[ChroniclePart.Of(run).Facts.First(f => f.Key == $"foretold/{q.Of}").Who[0]].Name };
            var pay = q.Pay.Good is { } good ? new PayView(good, _content.Goods[good].Name, _content.Goods[good].Text, q.Pay.Count, false) : new PayView(q.Pay.Joins!, _content.Species[q.Pay.Joins!].Name, _content.Species[q.Pay.Joins!].Text, q.Pay.Count, true);
            var there = (q.Land is { } land ? run.Kept.Of<LandPart.Kept>(LandPart.Name)!.Of(land) : null) ?? w;
            return new(q.Id, record.Name, record.Text, record.Asks, of, q.Place, there.Page.Grid.Hexes[there.Page.Zones.First(z => z.Name == q.Place).Centre], Math.Min(q.Need, state is null ? have ?? 0 : 0), q.Need, Math.Max(0, q.Until - w.Day),
                state ?? (have is null ? "over" : have >= q.Need ? "ready" : "open"), pay);
        }
        var all = Of(run).Taken.Select(q => Show(q, null)).Concat(Offered(run, w).Select(q => Show(q, "offered"))).ToArray();
        return new(_table.Pages.Brief(run), w.Day, all, w.Day < Of(run).Shunned ? $"You broke your word. Nobody asks you for anything for {Of(run).Shunned - w.Day} days." : all.Length == 0 ? "Nobody asks for anything this week." : null, AtCamp(run), _table.Takes, Week);
    }
}
