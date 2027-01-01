using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>A run as text and back. A battle is replayed from its commands, so a save cannot hold a battle the
/// rules would not have given. When the rules have changed since, it goes on from the last command that still stands.</summary>
public static class Save
{
    static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    public static string Write(RunState run) => JsonSerializer.Serialize(run, Options);

    public static RunState Read(RpgRules rules, string json)
    {
        RunState run;
        try { run = JsonSerializer.Deserialize<RunState>(Upgraded(rules.Content, json), Options) ?? throw new JsonException("it is empty"); }
        catch (JsonException e) { throw new ContentException($"save: {e.Message}"); }
        if (run.Version != RunState.CurrentVersion) throw new ContentException($"save: version {run.Version} cannot be read, only {RunState.CurrentVersion}");
        // A save from before contracts had openings: the enemy simply came.
        Offer Opened(Offer o) => o.Opening is null ? o with { Opening = rules.Content.Openings.All[0].Id } : o;
        run = run with { Offers = run.Offers.Select(Opened).ToArray(), Battle = run.Battle is { } b ? b with { Offer = Opened(b.Offer) } : null };
        Check(rules.Content, run);
        if (run.Battle is not { } log) return run;
        var step = Battle.Start(rules, run.Meet(rules.Content, log.Offer));
        var stands = 0;
        foreach (var c in log.Commands)
        {
            var next = Battle.Apply(step.State, c);
            if (next.Refusal is not null) break;
            (step, stands) = (next, stands + 1);
        }
        return run with { Battle = log with { Commands = log.Commands.Take(stands).ToArray() }, Live = step.State };
    }

    /// <summary>A save of version 1 knew units apart from species, and a hero's people chose the stack.</summary>
    static JsonNode Upgraded(RpgContent c, string json)
    {
        var save = JsonNode.Parse(json) as JsonObject ?? throw new JsonException("it is not an object");
        if (save["version"]?.GetValue<int>() != 1) return save;
        save = (JsonObject)JsonNode.Parse(save.ToJsonString().Replace("\"unit.", "\"species.", StringComparison.Ordinal).Replace("\"unit\":", "\"species\":", StringComparison.Ordinal))!;
        var species = save["species"]?.GetValue<string>();
        var stack = c.Presets.All.FirstOrDefault(p => p.Species == species)?.Stack ?? c.Tuning.StartStacks[0];
        save["stacks"] = JsonSerializer.SerializeToNode(new[] { new Stack(stack, c.Tuning.StartBodies) }, Options);
        save["version"] = RunState.CurrentVersion;
        return save;
    }

    static void Check(RpgContent c, RunState run)
    {
        _ = c.Species[run.Species];
        foreach (var s in run.Stacks) _ = c.Species[s.Species];
        foreach (var n in run.Nodes) _ = c.Nodes[n];
        foreach (var s in run.Scores.Keys) _ = c.Attributes[s];
        var offers = run.Battle is null ? run.Offers : run.Offers.Append(run.Battle.Offer);
        foreach (var o in offers)
        {
            _ = c.Openings[o.Opening];
            foreach (var f in o.Foes.Concat(o.Late is { } late ? new[] { late.Foe } : Array.Empty<Foe>()))
            {
                _ = c.Species[f.Species];
                if (f.Trait is { } trait) _ = c.Traits[trait];
            }
            foreach (var t in o.Twists) _ = c.Twists[t];
            foreach (var g in o.Ground) _ = c.Grounds[g.Ground];
        }
        foreach (var i in run.Worn.Concat(run.Bag).Concat(offers.Select(o => o.Promised)).Concat(run.Spoils?.Items ?? Array.Empty<Item>()))
        {
            _ = c.Bases[i.Base];
            if (i.Fabled is { } f) _ = c.Fabled[f];
            foreach (var a in i.Affixes) _ = c.Affixes[a];
        }
    }
}
