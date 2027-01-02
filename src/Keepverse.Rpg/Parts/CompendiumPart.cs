using System.Text.Json;
using Keepverse.World;

namespace Keepverse.Rpg;

/// <param name="Uses">The names of what it goes into, also of what nobody can make yet.</param>
public sealed record GoodView(string Id, string Name, string Text, int Have, IReadOnlyList<string> Uses);

/// <summary>Where a legion of them is, as far as anybody knows.</summary>
/// <param name="Ago">Days since it was seen there.</param>
/// <param name="Hearsay">Nobody has seen it; somebody told.</param>
public sealed record WhereView(string Id, string Place, Hex At, int Bodies, int Level, int Ago, bool Hearsay);

/// <param name="Owned">The level of the one the player has.</param>
/// <param name="From">The name of the thing the player has that is used up in it.</param>
public sealed record RecipeView(string Id, ItemView Makes, IReadOnlyList<RecipeNeed> Needs, bool Ready, int? Owned, string? From, IReadOnlyList<ChangeView> Changes);
public sealed record RecipeNeed(string Good, string Name, int Needs, int Have);

/// <summary>What the player knows of a wild creature, where its legions are, and what its parts make.</summary>
/// <param name="Habit">How they spend their days; null until they have been watched on enough of them.</param>
/// <param name="Watched">On how many days somebody has seen them, and how many it takes.</param>
public sealed record CreatureView(string Kind, string Name, string Text, string? Habit, Watched Watched, IReadOnlyList<HeroSkill> Skills, IReadOnlyList<Fact> Facts, IReadOnlyList<GoodView> Parts, IReadOnlyList<WhereView> Where, IReadOnlyList<RecipeView> Recipes);
public sealed record Watched(int Days, int Of);

/// <param name="Unknown">How many kinds there are that nobody has seen or heard of.</param>
public sealed record CompendiumView(HeroBrief Hero, IReadOnlyList<CreatureView> Creatures, int Unknown);

/// <summary>The book of wild creatures. It is written by going out: it holds who was seen or heard of, where they are now as far
/// as anybody knows, how they live once they have been watched, and what their parts make.</summary>
internal sealed class CompendiumPart : IGamePart
{
    public const string Name = "compendium";

    static readonly FactKind MadeKind = new("made", new[] { "level" }, new[] { "made" });

    readonly RpgRules _rules;
    readonly RpgContent _content;
    readonly CampPages _pages;

    public CompendiumPart(RpgRules rules, CampPages pages) => (_rules, _content, _pages) = (rules, rules.Content, pages);

    public string Id => Name;

    public IEnumerable<Page> Pages => new Page[] { new(Name, run => new(View(run))) };

    public IEnumerable<Command> Commands => new[] { new Command("good.make", Make) { Gives = step => View(step.Run) } };

    public RunState Opened(RunState run)
    {
        foreach (var g in run.Goods.Keys) _ = _content.Goods[g];
        return run;
    }

    public string? Named(string id) => _content.Species.Find(id)?.Name ?? _content.Goods.Find(id)?.Name ?? _content.Traits.Find(id)?.Name ?? _content.Grounds.Find(id)?.Name ?? _content.Bases.Find(id)?.Name ?? _content.Openings.Find(id)?.Name;

    /// <summary>Before there was a land, the book led to fights of its own. A save may still stand in one.</summary>
    public RunStep Settle(RunState run) => RunStep.To(WildMaker.Paid(_content, run, FightStory.Of(_rules, run)).Run) with { Goes = Name };

    RunStep Make(RunState run, JsonElement give)
    {
        if (run.Battle is not null || run.Spoils is not null) return RunStep.No(run, "Finish what you are at first.");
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
        var after = old is null ? kept with { Bag = run.Bag.Append(made).ToArray() } : kept.With(RunState.HeroId, p => p with { Worn = Anew(p.Worn) }) with { Bag = Anew(run.Bag) };
        var (w, told) = (run.Kept.Of<LandPart.Kept>(LandPart.Name)?.World, ChroniclePart.Of(run));
        return RunStep.To(after with { Kept = after.Kept.With(ChroniclePart.Name, told.Write(MadeKind, $"made/{made.Id}/{told.Facts.Count}", w?.Day ?? run.Contract, w?.Page.ZoneAt(w.Page.Camp).Name ?? "", new[] { RunState.HeroId },
            new Dictionary<string, int> { ["level"] = made.Level }, new Dictionary<string, string> { ["made"] = made.Base }, new[] { Chronicle.Everyone })) });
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
        var w = run.Kept.Of<LandPart.Kept>(LandPart.Name)?.World;
        var all = _content.Species.All.Where(s => s.Wild is not null).ToArray();
        // Whoever has a part of one knows that there is such a creature.
        var known = all.Where(s => LandPart.Watched(run, s.Id) > 0 || w is not null && w.Memory.Pieces.Any(p => p.Piece.What == s.Id) || _content.Goods.All.Any(g => g.From == s.Id && run.Goods.ContainsKey(g.Id))).ToArray();
        return new(_pages.Brief(run), known.Select(s => Creature(run, w, s, LandPart.Watched(run, s.Id))).ToArray(), all.Length - known.Length);
    }

    CreatureView Creature(RunState run, World.World? w, SpeciesEntry s, int days)
    {
        var c = _content;
        var one = _rules.Stats(Build.Stack(c, s.Id, run.Hero.Level(c), 1, Side.Enemy));
        var parts = c.Goods.All.Where(g => g.From == s.Id).ToArray();
        return new(s.Id, s.Name, s.Text, days >= c.Tuning.Watch ? s.Wild!.Habit : null, new(Math.Min(days, c.Tuning.Watch), c.Tuning.Watch),
            s.Skills.Select(id => c.Skills[id]).Select(k => new HeroSkill(k.Id, k.Name, k.Slot.ToString(), CampPages.SkillTags(one, k), k.Text, true, "", Array.Empty<NeedView>())).ToArray(),
            BattlePages.Numbers(c, one, 1), parts.Select(g => new GoodView(g.Id, g.Name, g.Text, run.Goods.GetValueOrDefault(g.Id), c.Recipes.All.Where(r => r.Needs.ContainsKey(g.Id)).Select(r => c.Bases[r.Makes].Name).ToArray())).ToArray(),
            w is null ? Array.Empty<WhereView>() : w.Memory.Pieces.Where(x => x.Piece.What == s.Id && x.Piece.Kind == Kinds.Wild)
                .Select(x => new WhereView(x.Piece.Id, w.Page.ZoneAt(x.Piece.At).Name, w.Page.Grid.Hexes[x.Piece.At], x.Piece[Marching.Bodies], x.Piece[Herds.Level], w.Day - x.Day, x.Hearsay)).OrderBy(x => x.Ago).ToArray(),
            c.Recipes.All.Where(r => Next(run, r) && r.Needs.Keys.Any(n => parts.Any(g => g.Id == n))).Select(r => Recipe(run, r)).ToArray());
    }

    RecipeView Recipe(RunState run, RecipeEntry r)
    {
        var item = Made(run, r);
        var needs = r.Needs.Select(n => new RecipeNeed(n.Key, _content.Goods[n.Key].Name, n.Value, run.Goods.GetValueOrDefault(n.Key))).ToArray();
        var own = Owned(run, r);
        return new(r.Id, _pages.Item(item, run.Hero.Scores), needs, (own is null || Betters(run, r, own)) && needs.All(n => n.Have >= n.Needs), own?.Level, own is null ? Before(r)?.Name : null, _pages.Changes(run, run.With(RunState.HeroId, p => p with { Worn = p.WornWith(_content, item) })));
    }
}
