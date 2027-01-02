using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>A run as text and back. A battle is replayed from its commands, so a save cannot hold a battle the
/// rules would not have given. When the save is of an older version, or a command
/// no longer stands, the fight starts again.</summary>
public static class Save
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>A list that a save does not speak of is empty, never null: it was written before anybody kept one. This holds for the
    /// run and for whatever its parts keep, so a new list needs no step between versions.</summary>
    internal static T Filled<T>(T read) where T : class
    {
        Fill(read);
        return read;
    }

    static void Fill(object? read)
    {
        switch (read)
        {
            case null or string or Kept: return;
            case System.Collections.IDictionary map: foreach (var x in map.Values) Fill(x); return;
            case System.Collections.IEnumerable list: foreach (var x in list) Fill(x); return;
        }
        if (read.GetType().IsValueType || read.GetType().Namespace?.StartsWith("Keepverse", StringComparison.Ordinal) != true) return;
        foreach (var (property, nothing) in Lists.GetOrAdd(read.GetType(), Holds))
            if (property.GetValue(read) is { } there) Fill(there);
            else if (nothing is not null) property.SetValue(read, Activator.CreateInstance(nothing));
    }

    /// <summary>What of a type may hold lists, and what stands for a list that is missing.</summary>
    static (PropertyInfo Property, Type? Nothing)[] Holds(Type type)
    {
        var nullable = new NullabilityInfoContext();
        Type? Nothing(PropertyInfo p) => p.PropertyType.IsGenericType && Empty.TryGetValue(p.PropertyType.GetGenericTypeDefinition(), out var of) && nullable.Create(p).WriteState == NullabilityState.NotNull ? of.MakeGenericType(p.PropertyType.GetGenericArguments()) : null;
        return type.GetProperties().Where(p => p.CanWrite && !p.PropertyType.IsValueType && p.PropertyType != typeof(string) && p.GetCustomAttribute<JsonIgnoreAttribute>() is null).Select(p => (p, Nothing(p))).ToArray();
    }

    static readonly ConcurrentDictionary<Type, (PropertyInfo Property, Type? Nothing)[]> Lists = new();
    static readonly IReadOnlyDictionary<Type, Type> Empty = new Dictionary<Type, Type> { [typeof(IReadOnlyList<>)] = typeof(List<>), [typeof(IReadOnlyDictionary<,>)] = typeof(Dictionary<,>) };

    public static string Write(RunState run) => JsonSerializer.Serialize(run, Options);

    public static RunState Read(RpgRules rules, string json)
    {
        RunState run;
        try { run = Filled(JsonSerializer.Deserialize<RunState>(Upgraded(rules.Content, json), Options) ?? throw new JsonException("it is empty")); }
        catch (JsonException e) { throw new ContentException($"save: {e.Message}"); }
        if (run.Version != RunState.CurrentVersion) throw new ContentException($"save: version {run.Version} cannot be read, only {RunState.CurrentVersion}");
        Check(rules.Content, run);
        if (run.Battle is not { } log) return run;
        var step = Battle.Start(rules, run.Meet(rules, log.Fight, log.Down));
        var first = step.State;
        foreach (var c in log.Commands)
        {
            step = Battle.Apply(step.State, c);
            // The rules have changed since. Half of an old fight under new rules is nobody's fight, so it starts again.
            if (step.Refusal is not null) return run with { Battle = log with { Commands = Array.Empty<BattleCommand>() }, Live = first };
        }
        return run with { Live = step.State };
    }

    static JsonNode Upgraded(RpgContent c, string json)
    {
        var save = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("it is not an object");
        int Version() => save["version"]?.GetValue<int>() ?? 0;
        var older = Version() < RunState.CurrentVersion;
        if (Version() == 1) save = WithStacks(c, save);
        if (Version() == 2) WithFights(c, save);
        if (Version() == 3) WithIds(save);
        if (Version() == 4) WithPeople(save);
        // Before version 6 nobody could put a pack down, and nothing has to be changed for it.
        if (Version() == 5) save["version"] = 6;
        WithLevels(save);
        if (Version() == 6) WithAptitudes(c, save);
        // Before version 8 nobody tired, and whoever is there begins with all they can have.
        if (Version() == 7) save["version"] = 8;
        // Before version 9 fights went by turns and without chance; nothing outside of one has to be changed for it.
        if (Version() == 8) save["version"] = 9;
        // Before version 10 nothing done in a fight cost anything.
        if (Version() == 9) save["version"] = 10;
        // Before version 11 nobody raised a guard, and nobody was helped up.
        if (Version() == 10) save["version"] = 11;
        // Orders like "auto" and "end" stand under any rules, and would quietly fight another fight than the player had.
        if (older && save["battle"] is JsonObject battle) battle["commands"] = new JsonArray();
        return save;
    }

    /// <summary>Version 1 knew units apart from species, and a hero's people chose the stack.</summary>
    static JsonObject WithStacks(RpgContent c, JsonObject old)
    {
        var save = (JsonObject)JsonNode.Parse(old.ToJsonString().Replace("\"unit.", "\"species.", StringComparison.Ordinal).Replace("\"unit\":", "\"species\":", StringComparison.Ordinal))!;
        var species = save["species"]?.GetValue<string>();
        var stack = c.Presets.All.FirstOrDefault(p => p.Species == species)?.Stack ?? c.Tuning.StartStacks[0];
        save["stacks"] = JsonSerializer.SerializeToNode(new[] { new { species = stack, bodies = 3 } }, Options); // everyone had three
        save["version"] = 2;
        return save;
    }

    static JsonNode Copy(JsonNode node) => JsonNode.Parse(node.ToJsonString())!;

    /// <summary>In version 2 a contract was the fight itself. The first saves knew no openings: the enemy simply came.</summary>
    static void WithFights(RpgContent c, JsonObject save)
    {
        void Split(JsonObject offer)
        {
            var fight = new JsonObject { ["from"] = Offer.Maker, ["radius"] = c.Tuning.Board.Radius };
            foreach (var name in new[] { "title", "level", "foes", "late", "twists", "ground", "opening" })
            {
                var value = offer[name];
                offer.Remove(name);
                if (value is not null) fight[name] = value;
            }
            fight["opening"] ??= c.Openings.All[0].Id;
            foreach (var foe in fight["foes"]!.AsArray().OfType<JsonObject>().Where(f => f["elite"]?.GetValue<bool>() == true)) foe["wears"] = Copy(offer["promised"]!);
            offer["fight"] = fight;
        }
        foreach (var offer in (save["offers"] as JsonArray ?? new JsonArray()).OfType<JsonObject>()) Split(offer);
        if (save["battle"] is JsonObject battle && battle["offer"] is JsonObject taken)
        {
            battle.Remove("offer");
            Split(taken);
            battle["fight"] = Copy(taken["fight"]!);
            save["taken"] = taken;
        }
        save["version"] = 3;
    }

    /// <summary>In version 3 nobody could tell one stack from another of its kind.</summary>
    static void WithIds(JsonObject save)
    {
        var stacks = save["stacks"]!.AsArray();
        for (var i = 0; i < stacks.Count; i++) stacks[i]!["id"] = RunState.StackId(i + 1);
        save["born"] = stacks.Count;
        save["version"] = 4;
    }

    /// <summary>In version 4 only the hero had a name, and the save was the hero's.</summary>
    static void WithPeople(JsonObject save)
    {
        var hero = new JsonObject { ["id"] = RunState.HeroId };
        foreach (var name in new[] { "name", "species", "xp", "scores", "nodes", "worn" })
        {
            var value = save[name];
            save.Remove(name);
            if (value is not null) hero[name] = value;
        }
        save["people"] = new JsonArray(hero);
        save["version"] = 5;
    }

    /// <summary>Until stacks learned by themselves they were as good as their hero.</summary>
    static void WithLevels(JsonObject save)
    {
        if (save["people"]?[0]?["xp"] is not { } hero) return;
        foreach (var stack in save["stacks"]?.AsArray().OfType<JsonObject>() ?? Array.Empty<JsonObject>()) stack["xp"] ??= Copy(hero);
    }

    /// <summary>In version 6 levels gave points, and there were other attributes to spend them on. Everybody keeps what they have learned
    /// and every node they had, and spends their points anew.</summary>
    static void WithAptitudes(RpgContent c, JsonObject save)
    {
        JsonObject Bare() => new(c.Attributes.All.Select(a => KeyValuePair.Create(a.Id, (JsonNode?)1)));
        void Again(JsonObject person)
        {
            if (person["scores"] is JsonObject old && old.Count == c.Attributes.All.Count && old.All(x => c.Attributes.Has(x.Key))) return;
            person["scores"] = Bare();
            if (person["nodes"] is { } nodes) (person["paid"], person["nodes"]) = (Copy(nodes), new JsonArray());
        }
        foreach (var list in new[] { "people", "dead" })
            foreach (var person in (save[list] as JsonArray ?? new JsonArray()).OfType<JsonObject>()) Again(person);
        void Leans(JsonNode? node)
        {
            if (node is JsonObject o)
            {
                if (o["leans"]?.GetValue<string>() is { } loved && !c.Attributes.Has(loved)) o.Remove("leans");
                foreach (var x in o.Select(x => x.Value).ToArray()) Leans(x);
            }
            else if (node is JsonArray a) foreach (var x in a.ToArray()) Leans(x);
        }
        foreach (var where in new[] { "offers", "taken", "battle" }) Leans(save[where]);
        save["version"] = 7;
    }

    static void Check(RpgContent c, RunState run)
    {
        if (run.People.Count == 0 || run.Hero.Id != RunState.HeroId) throw new ContentException("save: there is no hero in it");
        foreach (var p in run.People)
        {
            _ = c.Species[p.Species];
            foreach (var n in p.Nodes.Concat(p.Paid)) _ = c.Nodes[n];
            foreach (var s in p.Scores.Keys) _ = c.Attributes[s];
            foreach (var t in p.Traits) _ = c.Traits[t];
        }
        foreach (var s in run.Stacks) _ = c.Species[s.Species];
        foreach (var f in run.Seen) _ = c.Fabled[f];
        var offers = run.Taken is null ? run.Offers : run.Offers.Append(run.Taken);
        var fights = offers.Select(o => o.Fight).Concat(run.Battle is { } log ? new[] { log.Fight } : Array.Empty<Fight>()).ToArray();
        foreach (var f in fights)
        {
            _ = c.Openings[f.Opening];
            foreach (var foe in f.All)
            {
                _ = c.Species[foe.Species];
                if (foe.Trait is { } trait) _ = c.Traits[trait];
            }
            foreach (var t in f.Twists) _ = c.Twists[t];
            foreach (var g in f.Ground) _ = c.Grounds[g.Ground];
        }
        foreach (var i in run.People.SelectMany(p => p.Worn).Concat(run.Bag).Concat(offers.Select(o => o.Promised)).Concat(fights.SelectMany(f => f.All).Select(f => f.Wears).OfType<Item>()).Concat(run.Spoils?.Items ?? Array.Empty<Item>()))
        {
            _ = c.Bases[i.Base];
            if (i.Fabled is { } f) _ = c.Fabled[f];
            foreach (var a in i.Affixes) _ = c.Affixes[a];
        }
    }
}
