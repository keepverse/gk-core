using System.Text.Json;

namespace Keepverse.Rpg;

/// <summary>What the player knows of a wild creature, where its legions are, and what its parts make.</summary>
/// <param name="Uses">The names of what it goes into, also of what nobody can make yet.</param>
/// <param name="Owned">The level of the one the player has.</param>
/// <param name="From">The name of the thing the player has that is used up in it.</param>
public sealed record GoodView(string Id, string Name, string Text, int Have, IReadOnlyList<string> Uses);
public sealed record HerdView(string Id, string Strength, int Level, int Bodies, int Met, int Full, IReadOnlyList<string> Grounds, OpeningView Opening, IReadOnlyDictionary<string, Word> Words);
public sealed record RecipeView(string Id, ItemView Makes, IReadOnlyList<RecipeNeed> Needs, bool Ready, int? Owned, string? From, IReadOnlyList<ChangeView> Changes);
public sealed record RecipeNeed(string Good, string Name, int Needs, int Have);
public sealed record CreatureView(string Kind, string Name, string Text, string Habit, IReadOnlyList<HeroSkill> Skills, IReadOnlyList<Fact> Facts, IReadOnlyList<GoodView> Parts, IReadOnlyList<HerdView> Herds, IReadOnlyList<RecipeView> Recipes);

/// <summary>The last fight with wild creatures, told from the chronicle.</summary>
public sealed record TaleView(bool Won, int Fell, int Escaped, int Lost, int Dodged, int Walled, IReadOnlyList<string> Notable, IReadOnlyDictionary<string, int> Parts);
public sealed record CompendiumView(HeroBrief Hero, IReadOnlyList<CreatureView> Creatures, TaleView? Last);

/// <summary>The book of wild creatures: it tells of them, leads to them, and keeps what was won from them. W4 of the map plan
/// puts the same legions on the land.</summary>
internal sealed class CompendiumPart : IGamePart
{
    public const string Name = "compendium";

    /// <param name="Parts">What the last fight gave.</param>
    public sealed record Book(Wild Wild, IReadOnlyDictionary<string, int>? Parts);

    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly Run _run;
    readonly CampPages _pages;
    readonly Func<RunState, Fight, RunStep> _begin;

    public CompendiumPart(RpgRules rules, Run run, CampPages pages) => (_rules, _content, _run, _pages, _begin) = (rules, rules.Content, run, pages, run.Begin);

    public string Id => Name;

    /// <summary>Legions are drawn from the seed the first time anyone looks, so looking changes nothing that is not already so.</summary>
    Book Of(RunState run)
    {
        var book = run.Kept.Of<Book>(Name) ?? new Book(Wild.Nobody, null);
        return book with { Wild = WildMaker.Filled(_content, run, book.Wild) };
    }

    public IEnumerable<Page> Pages => new Page[] { new(Name, run => new(View(run))) };

    public IEnumerable<Command> Commands => new[]
    {
        new("wild.meet", Meet),
        new Command("good.make", Make) { Gives = step => View(step.Run) },
    };

    public RunState Opened(RunState run)
    {
        foreach (var g in run.Goods.Keys) _ = _content.Goods[g];
        if (run.Kept.Of<Book>(Name) is not { } book) return run;
        foreach (var h in book.Wild.Herds) _ = _content.Species[h.Species].Wild ?? throw new ContentException($"save: {h.Species} is not wild any more");
        return run with { Kept = run.Kept.With(Name, book) };
    }

    RunStep Meet(RunState run, JsonElement give)
    {
        if (run.Place != "camp") return RunStep.No(run, "Finish what you are at first.");
        var (id, book) = (Given.Text(give, "herd"), Of(run));
        if (book.Wild.Herds.FirstOrDefault(h => h.Id == id) is not { } herd) return RunStep.No(run, "They are not there any more.");
        return _begin(run with { Kept = run.Kept.With(Name, book with { Parts = null }), News = null }, WildMaker.Meet(_content, run, herd));
    }

    /// <summary>The dead stay dead: what is left of them is there again, as many as it was. Parts come from the fallen only,
    /// also of a fight that was lost.</summary>
    public RunStep Settle(RunState run)
    {
        var (book, story) = (Of(run), FightStory.Of(_rules, run));
        var start = run.Battle!.Fight.Foes.Sum(f => f.Bodies);
        var herd = book.Wild.Herds.First(h => h.Id == story.Fight.About);
        var left = story.Remains.Where(r => r.Side == Side.Enemy).Sum(r => r.Bodies);
        var herds = book.Wild.Herds.Where(h => h != herd || left > 0).Select(h => h == herd ? h with { Bodies = left, Met = h.Met + 1 } : h).ToArray();
        var parts = WildMaker.PartsOf(_content, story.Fallen);
        var t = _content.Tuning.Contract;
        // By the worth of those who fell, against a plain contract of their level: few pay little, whatever the page calls them.
        var worth = (start - left) * _content.Species[herd.Species].Cost / (t.Budget + t.BudgetPerLevel * (herd.Level - 1));
        var xp = Rounding.HalfUp((t.Xp + t.XpPerLevel * herd.Level) * worth);
        var after = Run.Earned(run, run.Live!, xp) with
        {
            Battle = null, Live = null, Kept = run.Kept.With(Name, new Book(book.Wild with { Herds = herds }, parts)),
            Goods = new SortedDictionary<string, int>(run.Goods.Concat(parts).GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.Sum(x => x.Value)), StringComparer.Ordinal),
        };
        return RunStep.To(after with { News = new News(story.Won, xp, after.Hero.Level(_content) > run.Hero.Level(_content)) }) with { Goes = Name };
    }

    public RunState Ended(RunState before, FightStory story, RunState after) => after.Kept.Of<Book>(Name) is { } book
        ? after with { Kept = after.Kept.With(Name, book with { Wild = WildMaker.Bred(book.Wild, story.Fight.From == Name ? story.Fight.About : null) }) } : after;

    RunStep Make(RunState run, JsonElement give)
    {
        if (run.Place != "camp") return RunStep.No(run, "Finish what you are at first.");
        if (_content.Recipes.Find(Given.Text(give, "recipe")) is not { } recipe) return RunStep.No(run, "Nobody knows how to make that.");
        if (!Next(run, recipe)) return RunStep.No(run, Came(run, recipe) ? "You have one already, or something better made of it." : $"It is made of a {Before(recipe)!.Name}. Make that first.");
        var old = Owned(run, recipe) ?? (recipe.After is { } first ? Owned(run, _content.Recipes[first]) : null);
        if (old?.Base == recipe.Makes && !Betters(run, recipe, old)) return RunStep.No(run, "Yours is as good as you can make it.");
        foreach (var (good, needs) in recipe.Needs)
            if (run.Goods.GetValueOrDefault(good) is var have && have < needs) return RunStep.No(run, $"Needs {needs - have} more {_content.Goods[good].Name}.");
        var goods = run.Goods.Select(g => (g.Key, Value: g.Value - recipe.Needs.GetValueOrDefault(g.Key))).Where(g => g.Value > 0).ToDictionary(g => g.Key, g => g.Value);
        // What it takes the place of was worn or in the bag, and there it is now.
        var (made, kept) = (Made(run, recipe), run with { Goods = new SortedDictionary<string, int>(goods, StringComparer.Ordinal) });
        IReadOnlyList<Item> Anew(IReadOnlyList<Item> items) => items.Select(i => i == old ? made : i).ToArray();
        return RunStep.To(old is null ? kept with { Bag = run.Bag.Append(made).ToArray() } : kept.With(RunState.HeroId, p => p with { Worn = Anew(p.Worn) }) with { Bag = Anew(run.Bag) });
    }

    /// <summary>It is made for the hands that make it, at their level.</summary>
    Item Made(RunState run, RecipeEntry recipe) => new($"made-{recipe.Id}", recipe.Makes, Rarity.Wrought, run.Hero.Level(_content), Array.Empty<string>());

    /// <summary>Whether hands that have grown would do better now. A thing that gives only a rule is never better than it is.</summary>
    bool Betters(RunState run, RecipeEntry recipe, Item own) => own.Level < run.Hero.Level(_content) && !_pages.Item(own, run.Hero.Scores).Gifts.Select(g => g.Text).SequenceEqual(_pages.Item(Made(run, recipe), run.Hero.Scores).Gifts.Select(g => g.Text));

    /// <summary>Of a row of recipes that go on with each other, the one the player has come to.</summary>
    bool Next(RunState run, RecipeEntry r) => (r.After is null || Came(run, _content.Recipes[r.After])) && !(Came(run, r) && _content.Recipes.All.Any(n => n.After == r.Id));
    bool Came(RunState run, RecipeEntry r) => Owned(run, r) is not null || _content.Recipes.All.Any(n => n.After == r.Id && Came(run, n));

    BaseEntry? Before(RecipeEntry r) => r.After is { } first ? _content.Bases[_content.Recipes[first].Makes] : null;

    static Item? Owned(RunState run, RecipeEntry recipe) => run.Hero.Worn.Concat(run.Bag).FirstOrDefault(i => i.Base == recipe.Makes);

    CompendiumView View(RunState run)
    {
        var (c, book) = (_content, Of(run));
        var last = book.Parts is { } parts && ChroniclePart.Of(run).Read(kinds: new[] { ChroniclePart.FightKind.Id }).LastOrDefault(f => f.Words["from"] == Name) is { } f
            ? new TaleView(f.Words["result"] == "won", f.Numbers["fell"], f.Numbers["escaped"], f.Numbers["lost"], f.Numbers["dodged"], f.Numbers["walled"], f.Notable, parts) : null;
        return new(_pages.Brief(run), c.Species.All.Where(s => s.Wild is not null).Select(s => Creature(run, book, s)).ToArray(), last);
    }

    CreatureView Creature(RunState run, Book book, SpeciesEntry s)
    {
        var c = _content;
        var one = _rules.Stats(Build.Stack(c, s.Id, run.Hero.Level(c), 1, Side.Enemy));
        var parts = c.Goods.All.Where(g => g.From == s.Id).ToArray();
        return new(s.Id, s.Name, s.Text, s.Wild!.Habit,
            s.Skills.Select(id => c.Skills[id]).Select(k => new HeroSkill(k.Id, k.Name, k.Slot.ToString(), CampPages.SkillTags(one, k), k.Text, true, "", Array.Empty<NeedView>())).ToArray(),
            BattlePages.Numbers(c, one, 1), parts.Select(g => new GoodView(g.Id, g.Name, g.Text, run.Goods.GetValueOrDefault(g.Id), c.Recipes.All.Where(r => r.Needs.ContainsKey(g.Id)).Select(r => c.Bases[r.Makes].Name).ToArray())).ToArray(),
            book.Wild.Herds.Where(h => h.Species == s.Id).Select(h => Herd(run, h)).ToArray(),
            c.Recipes.All.Where(r => Next(run, r) && r.Needs.Keys.Any(n => parts.Any(g => g.Id == n))).Select(r => Recipe(run, r)).ToArray());
    }

    HerdView Herd(RunState run, Herd h)
    {
        var fight = WildMaker.Meet(_content, run, h);
        var grounds = fight.Ground.Select(g => g.Ground).Distinct().OrderBy(g => g, StringComparer.Ordinal).ToArray();
        return new(h.Id, _content.Tuning.Offers.First(o => o.Id == h.Strength).Name, h.Level, h.Bodies, h.Met, h.Full, grounds, CampPages.OpeningOf(_content.Openings[fight.Opening]), grounds.ToDictionary(g => g, g => _content.WordOf(g)!));
    }

    RecipeView Recipe(RunState run, RecipeEntry r)
    {
        var item = Made(run, r);
        var needs = r.Needs.Select(n => new RecipeNeed(n.Key, _content.Goods[n.Key].Name, n.Value, run.Goods.GetValueOrDefault(n.Key))).ToArray();
        var own = Owned(run, r);
        return new(r.Id, _pages.Item(item, run.Hero.Scores), needs, (own is null || Betters(run, r, own)) && needs.All(n => n.Have >= n.Needs), own?.Level, own is null ? Before(r)?.Name : null, _pages.Changes(run, run.With(RunState.HeroId, p => p with { Worn = p.WornWith(_content, item) })));
    }
}
