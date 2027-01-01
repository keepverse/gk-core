using System.Text.Json;
using Keepverse.Actor;

namespace Keepverse.Rpg;

/// <summary>Records of one kind, in file order. File order is the order random picks use.</summary>
public sealed class Book<T> where T : Entry
{
    readonly Dictionary<string, T> _byId;

    public Book(string kind, IReadOnlyList<T> all)
    {
        (Kind, All, _byId) = (kind, all, new Dictionary<string, T>(StringComparer.Ordinal));
        foreach (var e in all)
            if (!_byId.TryAdd(e.Id, e)) throw new ContentException($"{kind}, {e.Id}: the id is used twice");
    }

    public string Kind { get; }
    public IReadOnlyList<T> All { get; }
    public bool Has(string id) => _byId.ContainsKey(id);
    public T this[string id] => _byId.TryGetValue(id, out var e) ? e : throw new ContentException($"{Kind}: no record '{id}'");
    public T? Find(string id) => _byId.GetValueOrDefault(id);
}

/// <summary>All content of one game, read once and checked whole.</summary>
public sealed class RpgContent
{
    public Tuning Tuning { get; }
    public Lexicon Words { get; }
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
    public IReadOnlyDictionary<string, TriggerRule> Rules { get; }

    /// <summary>The ground with nothing on it.</summary>
    public GroundEntry PlainGround { get; }

    readonly IReadOnlyDictionary<string, string> _files;

    public static readonly IReadOnlyList<string> Files = new[]
    {
        "tuning", "attributes", "species", "traits", "skills", "statuses", "elements", "grounds", "bases", "affixes", "fabled", "tree", "twists", "openings", "presets", "words",
    };

    /// <summary>Reads the folder's files. A missing or broken file throws; nothing falls back.</summary>
    public static RpgContent Load(string folder) => Parse(Files.ToDictionary(f => f,
        f => Path.Combine(folder, f + ".json") is var path && File.Exists(path) ? File.ReadAllText(path) : throw new ContentException($"{path}: the file is missing")));

    public static RpgContent Parse(IReadOnlyDictionary<string, string> files) => new(files);

    RpgContent(IReadOnlyDictionary<string, string> files)
    {
        _files = files;
        Attributes = Read("attributes", EntryReader.Attribute);
        Tuning = Tuning.Read(new Node(Root("tuning"), "tuning.json"), Attributes.All.Select(a => a.Id).ToArray());
        var read = new EntryReader(Tuning);
        Species = Read("species", read.Species, only: true);
        Traits = Read("traits", read.Trait, only: true);
        Skills = Read("skills", read.Skill, only: true);
        Statuses = Read("statuses", read.Status, only: true);
        Elements = Read("elements", EntryReader.Element);
        Grounds = Read("grounds", EntryReader.Ground, only: true);
        Bases = Read("bases", read.Base, only: true);
        Affixes = Read("affixes", read.Affix, only: true);
        Fabled = Read("fabled", read.Fabled, only: true);
        Nodes = Read("tree", read.Node, only: true);
        Twists = Read("twists", read.Twist, only: true);
        Openings = Read("openings", EntryReader.Opening, only: true);
        Presets = Read("presets", read.Preset);
        Rules = AllGifts().Where(g => g.Gift.Rule is not null).ToDictionary(g => g.Gift.Rule!.Key, g => g.Gift.Rule!, StringComparer.Ordinal);
        PlainGround = Grounds.All.FirstOrDefault(g => g.Plain) ?? throw new ContentException("grounds.json: no record is plain");
        Words = new Lexicon(new Node(Root("words"), "words.json"));
        ContentCheck.Links(this);
    }

    /// <summary>The name a player sees for any source of a gift or event.</summary>
    public string NameOf(string id) => WordOf(id)?.Name ?? id;

    public string TextOf(string id) => WordOf(id)?.Text ?? "";

    public Word? WordOf(string id) => Find(id) is { } e ? new Word(e.Name, e.Text) : Words.Rules.GetValueOrDefault(id);

    /// <summary>The base of the weapon among these items.</summary>
    public string? WeaponOf(IEnumerable<Item> worn) => worn.FirstOrDefault(i => Bases[i.Base].Slot == GearSlot.Weapon)?.Base;

    /// <summary>What an actor may ever do: what it was born with, then what it can learn.</summary>
    public IReadOnlyList<string> SkillsOf(Build b) => Species[b.Species].Skills.Union(b.Learns, StringComparer.Ordinal).ToArray();

    Entry? Find(string id) => new Entry?[]
    {
        Attributes.Find(id), Species.Find(id), Traits.Find(id), Skills.Find(id), Statuses.Find(id), Elements.Find(id), Grounds.Find(id),
        Bases.Find(id), Affixes.Find(id), Fabled.Find(id), Nodes.Find(id), Twists.Find(id), Openings.Find(id), Presets.Find(id),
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

    Book<T> Read<T>(string file, Func<Node, T> read, bool only = false) where T : Entry
    {
        var root = Root(file);
        if (root.ValueKind != JsonValueKind.Array) throw new ContentException($"{file}.json: expected a list of records");
        return new Book<T>($"{file}.json", root.EnumerateArray().Select((e, i) =>
        {
            var id = e.ValueKind == JsonValueKind.Object && e.TryGetProperty("id", out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : $"record {i + 1}";
            var node = new Node(e, $"{file}.json, {id}");
            var entry = read(node);
            if (only) entry.Only = node.Text("only");
            node.End();
            return entry;
        }).ToArray());
    }
}
