using System.Text.Json;
using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>All content of one game, read once and checked whole.</summary>
public sealed class RpgContent
{
    /// <summary>Every system that shapes actors here.</summary>
    public IReadOnlyList<IActorPart> Parts { get; }
    public Vocabulary Vocabulary { get; }
    public Tuning Tuning { get; }
    public Lexicon Words { get; }
    public Book<PoolEntry> Pools { get; }
    public Book<AttributeEntry> Attributes { get; }
    public Book<SpeciesEntry> Species { get; }
    public Book<TraitEntry> Traits { get; }
    public Book<SkillEntry> Skills { get; }
    public Book<StatusEntry> Statuses { get; }
    public Book<ElementEntry> Elements { get; }
    public Book<GroundEntry> Grounds { get; }
    public Book<BaseEntry> Bases { get; }
    public Book<AffixEntry> Affixes { get; }
    public Book<FabledEntry> Fabled { get; }
    public Book<NodeEntry> Nodes { get; }
    public Book<TwistEntry> Twists { get; }
    public Book<OpeningEntry> Openings { get; }
    public Book<PresetEntry> Presets { get; }
    public Book<GoodEntry> Goods { get; }
    public Book<RecipeEntry> Recipes { get; }
    public BlowRules Blows { get; }
    public IReadOnlyDictionary<string, TriggerRule> Rules { get; }

    /// <summary>The ground with nothing on it.</summary>
    public GroundEntry PlainGround { get; }

    readonly IReadOnlyDictionary<string, string> _files;

    public static readonly IReadOnlyList<string> Files = new[]
    {
        "tuning", "pools", "attributes", "species", "traits", "skills", "statuses", "elements", "grounds", "bases", "affixes", "fabled", "tree", "twists", "openings", "presets", "goods", "recipes", "blow", "words",
    };

    /// <summary>Reads the folder's files. A missing or broken file throws; nothing falls back.</summary>
    /// <param name="more">Systems beside those every game has.</param>
    public static RpgContent Load(string folder, params IActorPart[] more) => Parse(Files.Concat(more.SelectMany(p => p.Files)).ToDictionary(f => f,
        f => Path.Combine(folder, f + ".json") is var path && File.Exists(path) ? File.ReadAllText(path) : throw new ContentException($"{path}: the file is missing")), more);

    public static RpgContent Parse(IReadOnlyDictionary<string, string> files, params IActorPart[] more) => new(files, more);

    RpgContent(IReadOnlyDictionary<string, string> files, IReadOnlyList<IActorPart> more)
    {
        _files = files;
        Parts = ActorParts.Core.Concat(more).ToArray();
        Vocabulary = Vocabulary.Join(Parts);
        Elements = Read("elements", EntryReader.Element);
        Vocabulary = Vocabulary.With(Elements.All);
        Pools = Read("pools", n => EntryReader.Pool(n, Vocabulary), only: true);
        Vocabulary = Vocabulary.With(Pools.All);
        Attributes = Read("attributes", n => EntryReader.Attribute(n, Vocabulary));
        Vocabulary = Vocabulary.With(Attributes.All);
        Tuning = Tuning.Read(new Node(Root("tuning"), "tuning.json"), Attributes.All.Select(a => a.Id).ToArray(), Vocabulary);
        var read = new EntryReader(Tuning);
        Species = Read("species", read.Species, only: true);
        Traits = Read("traits", read.Trait, only: true);
        Skills = Read("skills", read.Skill, only: true);
        Statuses = Read("statuses", read.Status, only: true);
        Grounds = Read("grounds", read.Ground, only: true);
        Bases = Read("bases", read.Base, only: true);
        Affixes = Read("affixes", read.Affix, only: true);
        Fabled = Read("fabled", read.Fabled, only: true);
        Nodes = Read("tree", read.Node, only: true);
        Twists = Read("twists", read.Twist, only: true);
        Openings = Read("openings", EntryReader.Opening, only: true);
        Presets = Read("presets", read.Preset);
        Goods = Read("goods", read.Good, only: true);
        Recipes = Read("recipes", EntryReader.Recipe, only: true);
        Rules = AllGifts().Where(g => g.Gift.Rule is not null).ToDictionary(g => g.Gift.Rule!.Key, g => g.Gift.Rule!, StringComparer.Ordinal);
        PlainGround = Grounds.All.FirstOrDefault(g => g.Plain) ?? throw new ContentException("grounds.json: no record is plain");
        Blows = BlowRules.Read(new Node(Root("blow"), "blow.json"), Vocabulary.Steps);
        Words = new Lexicon(new Node(Root("words"), "words.json"), Vocabulary);
        ContentCheck.Links(this);
        foreach (var part in Parts)
            foreach (var file in part.Files) part.Read(file, new Node(Root(file), $"{file}.json"), this);
        ContentCheck.Pools(this);
    }

    /// <summary>It is an element and not plain steel.</summary>
    public bool IsElement(string tag) => Elements.Find(tag) is { Plain: false };

    readonly System.Collections.Concurrent.ConcurrentDictionary<TagSet, IReadOnlyList<BlowPart>> _blowParts = new();

    /// <summary>What a blow is made of: one part for each element in it, and a mixed one in the roots it is mixed of. Each part carries its root
    /// and the name of its element, and none of the others, so it is met by what stands against either.</summary>
    public IReadOnlyList<BlowPart> PartsOf(TagSet tags) => _blowParts.GetOrAdd(tags, t =>
    {
        var mine = t.Tags.Where(IsElement).ToArray();
        if (mine.Length == 0) return new[] { new BlowPart(t, null, 1) };
        var rest = t.Tags.Except(mine).ToArray();
        return mine.SelectMany(e => RootsOf(e).Select(r => new BlowPart(TagSet.From(rest.Append(e).Append(r.Root).Distinct()), r.Root, r.Part / mine.Length))).ToArray();
    });

    /// <summary>The roots of an element, in parts of 1. A root is its own.</summary>
    public IReadOnlyList<(string Root, decimal Part)> RootsOf(string element) => Elements[element] is { Parts.Count: > 0 } e ? e.Parts.Select(p => (p.Key, p.Value / e.Parts.Values.Sum())).ToArray() : new[] { (element, 1m) };

    /// <summary>The name a player sees for any source of a gift or event.</summary>
    public string NameOf(string id) => WordOf(id)?.Name ?? id;

    public string TextOf(string id) => WordOf(id)?.Text ?? "";

    public Word? WordOf(string id) => Find(id) is { } e ? new Word(e.Name, e.Text) : Words.Rules.GetValueOrDefault(id) ?? Blows.WordOf(id) ?? Parts.Select(p => p.WordOf(id)).FirstOrDefault(w => w is not null);

    /// <summary>The base of the weapon among these items.</summary>
    public string? WeaponOf(IEnumerable<Item> worn) => worn.FirstOrDefault(i => Bases[i.Base].Slot == GearSlot.Weapon)?.Base;

    /// <summary>How many of this stack march with a new hero of this species.</summary>
    public int StartBodies(string hero, string stack) => Math.Max(1, (int)((Tuning.StartWorth - Species[hero].Cost) / Species[stack].Cost));

    /// <summary>What an actor may ever do: what it was born with, what it can learn, what its gear teaches, and what everybody can.</summary>
    public IReadOnlyList<string> SkillsOf(Build b) => Species[b.Species].Skills.Union(b.Learns, StringComparer.Ordinal).Union(b.Gear.SelectMany(i => Bases[i.Base].Gifts).Select(g => g.Teaches).OfType<string>(), StringComparer.Ordinal).Union(Parts.SelectMany(p => p.Teaches(b)), StringComparer.Ordinal).Union(Everybody, StringComparer.Ordinal).ToArray();

    /// <summary>The skills nobody has to be born with or learn.</summary>
    public IEnumerable<string> Everybody => Skills.All.Where(s => s.Everybody).Select(s => s.Id);

    Entry? Find(string id) => new Entry?[]
    {
        Attributes.Find(id), Pools.Find(id), Species.Find(id), Traits.Find(id), Skills.Find(id), Statuses.Find(id), Elements.Find(id), Grounds.Find(id),
        Bases.Find(id), Affixes.Find(id), Fabled.Find(id), Nodes.Find(id), Twists.Find(id), Openings.Find(id), Presets.Find(id), Goods.Find(id), Recipes.Find(id),
    }.FirstOrDefault(e => e is not null);

    internal IEnumerable<(string Where, GiftSpec Gift)> AllGifts()
    {
        IEnumerable<(string, GiftSpec)> Of(string where, IReadOnlyList<GiftSpec> gifts) => gifts.Select(g => (where, g));
        return Species.All.SelectMany(e => Of($"species.json, {e.Id}", e.Gifts))
            .Concat(Traits.All.SelectMany(e => Of($"traits.json, {e.Id}", e.Gifts))).Concat(Statuses.All.SelectMany(e => Of($"statuses.json, {e.Id}", e.Gifts)))
            .Concat(Bases.All.SelectMany(e => Of($"bases.json, {e.Id}", e.Gifts)))
            .Concat(Affixes.All.SelectMany(e => Of($"affixes.json, {e.Id}", e.Gifts))).Concat(Fabled.All.SelectMany(e => Of($"fabled.json, {e.Id}", e.Gifts)))
            .Concat(Nodes.All.SelectMany(e => Of($"tree.json, {e.Id}", e.Gifts))).Concat(Twists.All.SelectMany(e => Of($"twists.json, {e.Id}", e.Gifts)));
    }

    JsonElement Root(string file)
    {
        if (!_files.TryGetValue(file, out var text)) throw new ContentException($"{file}.json: the file is missing");
        try { return JsonDocument.Parse(text).RootElement; }
        catch (JsonException e) { throw new ContentException($"{file}.json: {e.Message}"); }
    }

    Book<T> Read<T>(string file, Func<Node, T> read, bool only = false) where T : Entry => Book<T>.Read($"{file}.json", Root(file), read, only);
}
