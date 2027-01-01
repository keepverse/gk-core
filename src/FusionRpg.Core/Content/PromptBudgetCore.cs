using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 prompt-budget pure core from snapshot shared features/ext/prompt-budget.ts
/// (part of world-bridge/prompt handling): normalize/clamp metadata, block caps,
/// truncate, apply GM-delta/actor/writer budgets with cut order and protected
/// blocks, patch/merge. Pure over JSON text blocks; no logging side effects.
/// </summary>
public static class PromptBudgetCore
{
    public static readonly IReadOnlyDictionary<string, (string Scope, int MaxChars)> BlockDefinitions =
        new Dictionary<string, (string, int)>(StringComparer.Ordinal)
        {
            ["TIME_WINDOW"] = ("gm", 60), ["REFUSAL"] = ("gm", 120), ["ANSWER"] = ("gm", 120),
            ["ENGINE_APPLIED"] = ("gm", 500), ["WEATHER"] = ("gm", 120), ["SURVIVAL"] = ("gm", 700),
            ["FIELD"] = ("gm", 250), ["CLUE_BOARD"] = ("gm", 300), ["RELATIONSHIPS"] = ("actor", 250),
            ["AVAILABLE_ACTIONS"] = ("gm", 300), ["CONTRACTS"] = ("gm", 200), ["PROGRESSION"] = ("gm", 200),
            ["AGENDA_HOOKS"] = ("gm", 250), ["DIRECTOR_BRIEF"] = ("gm", 250), ["BODY_STATUS"] = ("gm", 250),
            ["LEGAL_BODY_TARGETS"] = ("gm", 150), ["ITEM_CONDITION"] = ("gm", 200), ["HARVEST"] = ("gm", 200),
            ["ECOLOGY_CONTEXT"] = ("gm", 250), ["OPEN_CHECK"] = ("gm", 200), ["SOCIAL_TERMS"] = ("gm", 200),
            ["KNOWLEDGE"] = ("actor", 300), ["STORY_SCRIPT"] = ("gm", 0), ["MARKET"] = ("gm", 0),
            ["PACK_CONTEXT"] = ("gm", 0), ["SCENE_LEDGER"] = ("writer", 4000), ["WORLD_HERE"] = ("gm", 640),
            ["WORLD_PAST"] = ("gm", 640), ["FACTIONS"] = ("gm", 200), ["WFE_SEEDS"] = ("gm", 150),
            ["LOCAL_ENV"] = ("gm", 120), ["NPC_NEEDS"] = ("gm", 120), ["PRODUCTION"] = ("gm", 150),
            ["AFFECT"] = ("gm", 900), ["ENGINE_SUGGESTIONS"] = ("ui-only", 0),
        };

    public static readonly string[] CutOrder =
    {
        "PROGRESSION", "DIRECTOR_BRIEF", "AFFECT", "CONTRACTS", "AGENDA_HOOKS", "CLUE_BOARD",
        "WFE_SEEDS", "PRODUCTION", "NPC_NEEDS", "FACTIONS", "WORLD_PAST", "WORLD_HERE",
    };
    static readonly HashSet<string> ProtectedIds = new(StringComparer.Ordinal)
        { "TIME_WINDOW", "REFUSAL", "ANSWER", "AVAILABLE_ACTIONS" };

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool Truthy(JsonNode? node)
    {
        if (node is null) return false;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<bool>(out var b)) return b;
            if (v.TryGetValue<string>(out var s)) return s.Length > 0;
            if (v.TryGetValue<double>(out var d)) return d != 0 && !double.IsNaN(d);
            if (v.TryGetValue<int>(out var i)) return i != 0;
            if (v.TryGetValue<long>(out var l)) return l != 0;
            return true;
        }
        return true;
    }
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;

    static double JsRound(double value) => Math.Floor(value + 0.5);
    static double ClampInt(double value, double min, double max, double fallback) =>
        !double.IsFinite(value) ? fallback : Math.Max(min, Math.Min(max, JsRound(value)));
    static double? NumberOrUndefined(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<double>(out var d) && double.IsFinite(d) ? d : null;

    static string JsString(JsonNode? node)
    {
        if (node is null) return "null";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    public static JsonObject NormalizePromptBudget(JsonNode? raw, JsonObject? fallback = null)
    {
        var source = raw as JsonObject ?? new JsonObject();
        var fb = fallback ?? new JsonObject();
        var warnings = new JsonArray();
        var baseObj = new JsonObject
        {
            ["version"] = 1,
            ["gmDeltaMaxChars"] = fb.ContainsKey("gmDeltaMaxChars") && fb["gmDeltaMaxChars"] is not null ? Clone(fb["gmDeltaMaxChars"]) : 3200,
            ["actorMaxChars"] = fb.ContainsKey("actorMaxChars") && fb["actorMaxChars"] is not null ? Clone(fb["actorMaxChars"]) : 400,
            ["writerMaxChars"] = fb.ContainsKey("writerMaxChars") && fb["writerMaxChars"] is not null ? Clone(fb["writerMaxChars"]) : 4000,
        };
        if (fb["perBlockMaxChars"] is JsonObject fbPerBlock) baseObj["perBlockMaxChars"] = CloneObj(fbPerBlock);
        if (fb.ContainsKey("updatedAtRevision") && fb["updatedAtRevision"] is not null) baseObj["updatedAtRevision"] = Clone(fb["updatedAtRevision"]);
        if (fb.ContainsKey("updatedBy") && Truthy(fb["updatedBy"])) baseObj["updatedBy"] = Clone(fb["updatedBy"]);
        if (source.ContainsKey("version") && !(source["version"] is JsonValue vv && vv.TryGetValue<double>(out var vd) && vd == 1))
            warnings.Add($"prompt_budget_version_unknown:{JsString(source["version"])}");
        double baseGm = Num(baseObj["gmDeltaMaxChars"]) ?? 3200;
        double baseActor = Num(baseObj["actorMaxChars"]) ?? 400;
        double baseWriter = Num(baseObj["writerMaxChars"]) ?? 4000;
        var gm = NumberOrUndefined(source.ContainsKey("gmDeltaMaxChars") ? source["gmDeltaMaxChars"] : null);
        if (gm.HasValue) baseObj["gmDeltaMaxChars"] = ClampInt(gm.Value, 800, 12000, baseGm);
        var actor = NumberOrUndefined(source.ContainsKey("actorMaxChars") ? source["actorMaxChars"] : null);
        if (actor.HasValue) baseObj["actorMaxChars"] = ClampInt(actor.Value, 200, 2000, baseActor);
        var writer = NumberOrUndefined(source.ContainsKey("writerMaxChars") ? source["writerMaxChars"] : null);
        if (writer.HasValue) baseObj["writerMaxChars"] = ClampInt(writer.Value, 1000, 12000, baseWriter);
        if (source["perBlockMaxChars"] is JsonObject sourcePerBlock)
        {
            var next = baseObj["perBlockMaxChars"] is JsonObject existingPer ? CloneObj(existingPer) : new JsonObject();
            foreach (var pair in sourcePerBlock)
            {
                if (!BlockDefinitions.TryGetValue(pair.Key, out var def))
                {
                    warnings.Add($"prompt_budget_unknown_block:{pair.Key}");
                    continue;
                }
                if (pair.Value is not JsonValue numValue || !numValue.TryGetValue<double>(out var num) || !double.IsFinite(num))
                {
                    warnings.Add($"prompt_budget_invalid_block:{pair.Key}");
                    continue;
                }
                next[pair.Key] = ClampInt(num, 0, 8000, def.MaxChars);
            }
            if (next.Count > 0) baseObj["perBlockMaxChars"] = next;
        }
        var sourceUpdatedBy = Str(source.ContainsKey("updatedBy") ? source["updatedBy"] : null);
        if (sourceUpdatedBy is "player" or "god" or "profile") baseObj["updatedBy"] = sourceUpdatedBy;
        var sourceRev = source.ContainsKey("updatedAtRevision") ? NumberOrUndefined(source["updatedAtRevision"]) : null;
        if (sourceRev.HasValue) baseObj["updatedAtRevision"] = Math.Max(0, JsRound(sourceRev.Value));
        return new JsonObject { ["budget"] = baseObj, ["warnings"] = warnings };
    }

    public static JsonObject EffectivePromptBudget(JsonNode? raw) =>
        (JsonObject)NormalizePromptBudget(raw)["budget"]!;

    public static double BlockCap(JsonObject? budget, string blockId)
    {
        if (budget?["perBlockMaxChars"] is JsonObject per && per.ContainsKey(blockId) && per[blockId] is not null)
            return Num(per[blockId]) ?? 0;
        return BlockDefinitions.TryGetValue(blockId, out var def) ? def.MaxChars : 0;
    }

    public static string TruncatePromptText(string text, int maxChars)
    {
        if (maxChars <= 0) return "";
        if (text.Length <= maxChars) return text;
        if (maxChars == 1) return text[..1];
        return text[..(maxChars - 1)].TrimEnd() + "…";
    }

    static string ResolvedScope(JsonObject block)
    {
        if (block.ContainsKey("scope") && block["scope"] is not null && Truthy(block["scope"]))
            return JsString(block["scope"]);
        var id = Str(block["id"]) ?? "";
        return BlockDefinitions.TryGetValue(id, out var def) ? def.Scope : "";
    }

    public static JsonObject ApplyPromptBudget(JsonNode? rawBudget, JsonArray inputs)
    {
        var normalized = NormalizePromptBudget(rawBudget);
        var budget = (JsonObject)normalized["budget"]!;
        var warnings = (JsonArray)normalized["warnings"]!;
        var dropped = new List<string>();
        var blocks = new JsonArray();
        foreach (var node in inputs)
        {
            if (node is not JsonObject input) continue;
            var id = Str(input["id"]) ?? "";
            var def = BlockDefinitions.TryGetValue(id, out var d) ? d : default;
            var scope = input.ContainsKey("scope") && input["scope"] is not null && Truthy(input["scope"]) ? JsString(input["scope"]) : def.Scope ?? "";
            if (scope == "ui-only") { dropped.Add(id); continue; }
            var cap = BlockCap(budget, id);
            var originalText = Str(input["text"]) ?? "";
            var text = originalText;
            var cut = false;
            var reused = Truthy(input.ContainsKey("reused") ? input["reused"] : null);
            if (!reused && cap > 0)
            {
                text = TruncatePromptText(text, (int)cap);
                cut = text.Length < originalText.Length;
            }
            var block = CloneObj(input);
            block["text"] = text;
            block["cap"] = cap;
            block["originalChars"] = originalText.Length;
            block["cut"] = cut;
            blocks.Add(block);
        }
        var gmBlocks = blocks.OfType<JsonObject>()
            .Where(b => ResolvedScope(b) == "gm" && !Truthy(b.ContainsKey("reused") ? b["reused"] : null)).ToList();
        double gmTotal = gmBlocks.Sum(b => (Str(b["text"]) ?? "").Length);
        var gmLimit = Num(budget["gmDeltaMaxChars"]) ?? 3200;
        if (gmTotal > gmLimit)
        {
            double overflow = gmTotal - gmLimit;
            foreach (var id in CutOrder)
            {
                if (overflow <= 0) break;
                if (ProtectedIds.Contains(id)) continue;
                foreach (var block in gmBlocks)
                {
                    if (Str(block["id"]) != id) continue;
                    var text = Str(block["text"]) ?? "";
                    if (text.Length == 0) continue;
                    var take = Math.Min(text.Length, overflow);
                    block["text"] = TruncatePromptText(text, (int)Math.Max(0, text.Length - take));
                    if (((Str(block["text"]) ?? "").Length) == 0) dropped.Add(id);
                    block["cut"] = true;
                    overflow -= take;
                    if (overflow <= 0) break;
                }
            }
            for (var index = gmBlocks.Count - 1; index >= 0 && overflow > 0; index--)
            {
                var block = gmBlocks[index];
                var text = Str(block["text"]) ?? "";
                if (text.Length == 0 || ProtectedIds.Contains(Str(block["id"]) ?? "")) continue;
                var cutAmount = Math.Min(text.Length, overflow);
                block["text"] = TruncatePromptText(text, (int)Math.Max(0, text.Length - cutAmount));
                if (((Str(block["text"]) ?? "").Length) == 0 && !dropped.Contains(Str(block["id"]) ?? "")) dropped.Add(Str(block["id"]) ?? "");
                block["cut"] = true;
                overflow -= cutAmount;
            }
            if (overflow > 0)
            {
                foreach (var block in gmBlocks)
                {
                    if (overflow <= 0) break;
                    var id = Str(block["id"]) ?? "";
                    var text = Str(block["text"]) ?? "";
                    if (!ProtectedIds.Contains(id) || text.Length == 0) continue;
                    var cutAmount = Math.Min(text.Length, overflow);
                    block["text"] = TruncatePromptText(text, (int)Math.Max(0, text.Length - cutAmount));
                    if (((Str(block["text"]) ?? "").Length) == 0 && !dropped.Contains(id)) dropped.Add(id);
                    block["cut"] = true;
                    overflow -= cutAmount;
                }
            }
        }
        gmTotal = gmBlocks.Sum(b => (Str(b["text"]) ?? "").Length);

        var actorCharsByRole = new JsonObject();
        foreach (var block in blocks.OfType<JsonObject>())
        {
            if (ResolvedScope(block) != "actor") continue;
            var roleKey = block.ContainsKey("roleKey") && block["roleKey"] is not null ? Str(block["roleKey"]) ?? JsString(block["roleKey"]) : "default";
            var used = Num(actorCharsByRole[roleKey]) ?? 0;
            var remaining = Math.Max(0, (Num(budget["actorMaxChars"]) ?? 400) - used);
            var text = Str(block["text"]) ?? "";
            if (text.Length > remaining)
            {
                block["text"] = TruncatePromptText(text, (int)remaining);
                block["cut"] = true;
                if (((Str(block["text"]) ?? "").Length) == 0 && !dropped.Contains(Str(block["id"]) ?? "")) dropped.Add(Str(block["id"]) ?? "");
            }
            actorCharsByRole[roleKey] = used + ((Str(block["text"]) ?? "").Length);
        }
        var writerBlocks = blocks.OfType<JsonObject>().Where(b => ResolvedScope(b) == "writer").ToList();
        double writerChars = 0;
        foreach (var block in writerBlocks)
        {
            var remaining = Math.Max(0, (Num(budget["writerMaxChars"]) ?? 4000) - writerChars);
            var text = Str(block["text"]) ?? "";
            if (text.Length > remaining)
            {
                block["text"] = TruncatePromptText(text, (int)remaining);
                block["cut"] = true;
            }
            writerChars += (Str(block["text"]) ?? "").Length;
        }
        var capped = blocks.OfType<JsonObject>().Any(b => b["cut"] is JsonValue cv && cv.TryGetValue<bool>(out var cb) && cb) || dropped.Count > 0;
        var result = new JsonObject
        {
            ["blocks"] = blocks,
            ["budget"] = CloneObj(budget),
            ["warnings"] = Clone(warnings),
            ["capped"] = capped,
            ["dropped"] = new JsonArray(dropped.Select(x => (JsonNode?)x).ToArray()),
            ["totalGmDeltaChars"] = gmTotal,
            ["totalActorCharsByRole"] = CloneObj(actorCharsByRole),
            ["writerChars"] = writerChars,
        };
        if (capped)
        {
            var logObj = new JsonObject
            {
                ["gmDeltaMaxChars"] = Clone(budget["gmDeltaMaxChars"]),
                ["actorMaxChars"] = Clone(budget["actorMaxChars"]),
                ["writerMaxChars"] = Clone(budget["writerMaxChars"]),
                ["perBlockMaxChars"] = budget.ContainsKey("perBlockMaxChars") ? Clone(budget["perBlockMaxChars"]) : null,
                ["totalGmDeltaChars"] = gmTotal,
                ["dropped"] = new JsonArray(dropped.Select(x => (JsonNode?)x).ToArray()),
            };
            result["log"] = "prompt_budget_capped " + JsJson.Stringify(logObj);
        }
        return result;
    }

    public static JsonObject PatchPromptBudget(JsonNode? existing, JsonObject input, string? updatedBy = null, double? updatedAtRevision = null)
    {
        var previous = EffectivePromptBudget(existing);
        var merged = new JsonObject
        {
            ["gmDeltaMaxChars"] = input.ContainsKey("gmDeltaMaxChars") && input["gmDeltaMaxChars"] is not null ? Clone(input["gmDeltaMaxChars"]) : Clone(previous["gmDeltaMaxChars"]),
            ["actorMaxChars"] = input.ContainsKey("actorMaxChars") && input["actorMaxChars"] is not null ? Clone(input["actorMaxChars"]) : Clone(previous["actorMaxChars"]),
            ["writerMaxChars"] = input.ContainsKey("writerMaxChars") && input["writerMaxChars"] is not null ? Clone(input["writerMaxChars"]) : Clone(previous["writerMaxChars"]),
            ["updatedBy"] = input.ContainsKey("updatedBy") && input["updatedBy"] is not null ? Clone(input["updatedBy"])
                : updatedBy is not null ? JsonValue.Create(updatedBy)
                : previous["updatedBy"] is not null ? Clone(previous["updatedBy"]) : JsonValue.Create("player"),
        };
        if (input.ContainsKey("perBlockMaxChars") && input["perBlockMaxChars"] is not null) merged["perBlockMaxChars"] = Clone(input["perBlockMaxChars"]);
        else if (previous["perBlockMaxChars"] is not null && Truthy(previous["perBlockMaxChars"])) merged["perBlockMaxChars"] = Clone(previous["perBlockMaxChars"]);
        double? rev = updatedAtRevision ?? (input.ContainsKey("updatedAtRevision") ? Num(input["updatedAtRevision"]) : null);
        if (rev.HasValue) merged["updatedAtRevision"] = rev.Value;
        else if (previous.ContainsKey("updatedAtRevision") && previous["updatedAtRevision"] is not null) merged["updatedAtRevision"] = Clone(previous["updatedAtRevision"]);
        return NormalizePromptBudget(merged);
    }
}
