using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.WorldSim;

namespace FusionRpg.Core.Content;

public sealed class WorldForgeValidationException : Exception
{
    public WorldForgeValidationException(string message) : base(message) { }
}

/// <summary>
/// W11 T11.2j pure Studio world.mjs functions: publicFacts signature/validation,
/// npcCard, forge request validation/carried aggregation/books/persona/npcs/rules
/// and wfeWorldBooks. Host run callback/template content IO and RO6 gameSetup stay
/// Studio shell. Error messages preserve snapshot parity.
/// </summary>
public static class WorldForgeWorldCore
{
    public const string CardSpec = "chara_card_v3";
    public const string CardSpecVersion = "3.0";
    const int MaxInventoryOps = 40;
    static readonly Regex OpeningBad = new(@"\{\{|\}\}|[\u0000-\u0008\u000b\u000c\u000e-\u001f\u007f]", RegexOptions.CultureInvariant);
    static readonly Regex Whitespace = new(@"\s+", RegexOptions.CultureInvariant);

    static void Check(bool condition, string message)
    {
        if (!condition) throw new WorldForgeValidationException(message);
    }
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string JsString(JsonNode? node)
    {
        if (node is null) return "undefined";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<long>(out var l)) return l.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        if (node is JsonArray arr) return string.Join(",", arr.Select(n => n is null ? "" : JsString(n)));
        return "[object Object]";
    }
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject o) => (JsonObject)JsonNode.Parse(o.ToJsonString())!;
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
    static double? Num(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        if (v.TryGetValue<int>(out var i)) return i;
        if (v.TryGetValue<long>(out var l)) return l;
        return null;
    }
    static bool TryInt(JsonNode? node, out long value)
    {
        value = 0;
        var n = Num(node);
        if (n is null || !double.IsFinite(n.Value) || Math.Floor(n.Value) != n.Value || n.Value < long.MinValue || n.Value > long.MaxValue) return false;
        value = (long)n.Value;
        return true;
    }
    static string Signature(JsonNode value)
    {
        var text = JsJson.Stringify(value);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }
    static string Field(JsonNode? value, string label, int max = 8000)
    {
        var text = Str(value) ?? "";
        Check(text.Length > 0 && text.Trim().Length > 0 && text.Length <= max, $"Kiểm tra {label} (tối đa {max} ký tự).");
        return text.Trim().Normalize(NormalizationForm.FormC);
    }
    static List<string> Lines(string text) =>
        Regex.Split(text, @"\r?\n").Select(s => s.Trim()).Where(s => s.Length > 0).ToList();

    public static JsonArray PublicFacts(Func<JsonObject, JsonObject?> run, JsonObject request)
    {
        var chapterNode = request.ContainsKey("chapter") ? request["chapter"] : null;
        if (!Truthy(chapterNode)) return new JsonArray();
        Check(TryInt(chapterNode, out var chapter) && chapter > 0, "Mốc chương không hợp lệ.");
        var qNode = request.ContainsKey("q") ? request["q"] : null;
        var q = qNode is null ? "" : JsString(qNode);
        var runRequest = new JsonObject
        {
            ["project"] = Clone(request.ContainsKey("project") ? request["project"] : null),
            ["action"] = "context",
            ["at"] = chapter,
            ["as"] = "reader",
            ["q"] = q,
            ["limit"] = 30,
            ["budget"] = 48000,
        };
        var result = run(runRequest);
        var items = result?["items"] as JsonArray ?? new JsonArray();
        var output = new JsonArray();
        foreach (var node in items)
        {
            if (node is not JsonObject item) continue;
            var copy = CloneObj(item);
            copy["signature"] = Signature(node);
            output.Add(copy);
        }
        return output;
    }

    public static JsonObject NpcCard(JsonObject c)
    {
        var data = CloneObj(c);
        data["personality"] = "";
        data["scenario"] = c.ContainsKey("scenario") && c["scenario"] is not null ? Clone(c["scenario"]) : "";
        data["first_mes"] = "";
        data["mes_example"] = "";
        data["creator_notes"] = "";
        data["system_prompt"] = "";
        data["post_history_instructions"] = "";
        data["alternate_greetings"] = new JsonArray();
        data["tags"] = new JsonArray();
        data["creator"] = "Dynamic Story Studio";
        data["character_version"] = "1.0";
        data["extensions"] = new JsonObject();
        return new JsonObject
        {
            ["spec"] = CardSpec,
            ["spec_version"] = CardSpecVersion,
            ["data"] = data,
        };
    }

    public static JsonObject Forge(Func<JsonObject, JsonObject?> run, JsonObject request, JsonObject loreTemplate)
    {
        var seed = request["seed"];
        var factsNode = request.ContainsKey("facts") ? request["facts"] : new JsonArray();
        Check(Truthy(seed) && factsNode is JsonArray, "Thiếu hồ sơ thế giới.");
        var seedObj = seed as JsonObject ?? new JsonObject();
        var facts = (JsonArray)factsNode!;
        if (seedObj.ContainsKey("rating") && seedObj["rating"] is not null)
        {
            var ratingCheck = Str(seedObj["rating"]);
            Check(ratingCheck is "sfw" or "nsfw", "Mức nội dung không hợp lệ.");
        }
        var project = request.ContainsKey("project") ? request["project"] : null;
        var chapterNode = request.ContainsKey("chapter") ? request["chapter"] : null;
        var selected = new List<JsonObject>();
        foreach (var node in facts)
        {
            var reference = node as JsonObject;
            var id = reference is not null ? Str(reference["id"]) : null;
            Check(!string.IsNullOrEmpty(id), "Thiếu mã dữ kiện.");
            var found = PublicFacts(run, new JsonObject
            {
                ["project"] = Clone(project), ["chapter"] = Clone(chapterNode), ["q"] = id,
            }).OfType<JsonObject>().FirstOrDefault(row => Str(row["id"]) == id);
            Check(found is not null && Str(found["signature"]) == (reference!.ContainsKey("signature") ? Str(reference["signature"]) : null),
                "Dữ kiện đã thay đổi hoặc chưa được tiết lộ tại mốc này. Chọn lại dữ kiện.");
            selected.Add(found!);
        }
        Check(new HashSet<string>(selected.Select(f => Str(f["id"]) ?? "")).Count == selected.Count, "Dữ kiện bị chọn hai lần.");
        var name = Field(seedObj.ContainsKey("name") ? seedObj["name"] : null, "tên ván", 128);
        var player = Field(seedObj.ContainsKey("player") ? seedObj["player"] : null, "tên nhân vật", 100);
        var description = Field(seedObj.ContainsKey("description") ? seedObj["description"] : null, "thân thế");
        var itemsNode = seedObj.ContainsKey("carried") && seedObj["carried"] is not null ? seedObj["carried"] : JsonValue.Create("");
        Check(itemsNode is JsonValue iv && iv.TryGetValue<string>(out var itemsText) && itemsText.Length <= 8000,
            "Kiểm tra danh sách vật mang theo.");
        var items = Str(itemsNode)!;
        var counts = new Dictionary<string, (string Name, int Count)>(StringComparer.Ordinal);
        var carried = new List<string>();
        foreach (var rawLine in Lines(items))
        {
            var line = Whitespace.Replace(rawLine, " ");
            var itemName = Field(line, "tên vật mang theo", InventoryCore.GameInventoryNameMaxLength);
            var key = InventoryCore.GameInventoryNameKey(itemName);
            counts.TryGetValue(key, out var row);
            var nextName = row.Name is null ? itemName : row.Name;
            var nextCount = (row.Name is null ? 0 : row.Count) + 1;
            Check(nextCount <= InventoryCore.GameInventoryMaxQuantity, "Quá nhiều vật mang theo cùng tên.");
            counts[key] = (nextName, nextCount);
            carried.Add(nextName);
        }
        Check(counts.Count <= MaxInventoryOps, "Tối đa 40 loại vật mang theo.");
        var background = Field(seedObj.ContainsKey("world") ? seedObj["world"] : null, "thế giới");
        var genre = Field(seedObj.ContainsKey("genre") ? seedObj["genre"] : null, "thể loại", 200);
        var opening = Field(seedObj.ContainsKey("opening") ? seedObj["opening"] : null, "cảnh mở đầu");
        Check(!OpeningBad.IsMatch(opening), "Cảnh mở đầu cần là văn bản thuần.");
        var tension = Field(seedObj.ContainsKey("tension") ? seedObj["tension"] : null, "biến cố");
        var placesRaw = Field(seedObj.ContainsKey("places") ? seedObj["places"] : null, "địa điểm");
        var places = Lines(placesRaw).Select(s => Field(s, "tên địa điểm", 160)).ToList();
        var castRaw = Field(seedObj.ContainsKey("cast") ? seedObj["cast"] : null, "nhân vật xung quanh");
        var cast = new List<(string Name, string Description)>();
        foreach (var line in Lines(castRaw))
        {
            var at = line.IndexOf('|');
            Check(at > 0, "Mỗi người một dòng theo mẫu Tên | Điều người ấy đang làm hoặc muốn.");
            cast.Add((Field(line[..at], "tên vai", 100), Field(line[(at + 1)..], "động cơ")));
        }
        var names = new HashSet<string>(StringComparer.Ordinal) { player.ToLowerInvariant() };
        foreach (var c in cast) names.Add(c.Name.ToLowerInvariant());
        Check(names.Count == cast.Count + 1, "Tên nhân vật chính và từng người xung quanh phải khác nhau.");
        Check(new HashSet<string>(places, StringComparer.Ordinal).Count == places.Count, "Địa điểm bị lặp.");

        var loreEntry = (JsonObject)loreTemplate["entries"]!["0"]!;
        JsonObject Book(string title, List<(string Comment, string Content, JsonArray Key)> rows)
        {
            var entries = new JsonObject();
            for (var uid = 0; uid < rows.Count; uid++)
            {
                var row = rows[uid];
                var entry = CloneObj(loreEntry);
                entry["uid"] = uid;
                entry["displayIndex"] = uid;
                entry["comment"] = row.Comment;
                entry["content"] = row.Content;
                entry["key"] = Clone(row.Key);
                entry["constant"] = row.Key.Count == 0;
                entries[uid.ToString(System.Globalization.CultureInfo.InvariantCulture)] = entry;
            }
            var book = CloneObj(loreTemplate);
            book["name"] = name + " · " + title;
            book["description"] = title;
            book["entries"] = entries;
            return book;
        }
        var persona = new JsonObject { ["name"] = player, ["description"] = description };
        var npcs = new JsonArray();
        foreach (var c in cast)
            npcs.Add(NpcCard(new JsonObject { ["name"] = c.Name, ["description"] = c.Description, ["scenario"] = opening }));
        var worldRows = new List<(string, string, JsonArray)>
        {
            ("Bối cảnh", background, new JsonArray()),
            ("Địa danh", string.Join(" · ", places), new JsonArray()),
        };
        foreach (var f in selected)
        {
            var subject = f.ContainsKey("subject") && f["subject"] is not null ? Str(f["subject"]) ?? JsString(f["subject"]) : "null";
            var key = f.ContainsKey("key") && f["key"] is not null ? Str(f["key"]) ?? JsString(f["key"]) : "null";
            var text = f.ContainsKey("text") && f["text"] is not null ? Str(f["text"]) ?? JsString(f["text"]) : "null";
            worldRows.Add((
                f.ContainsKey("id") && f["id"] is not null ? JsString(f["id"]) : "undefined",
                subject + " · " + key + " — " + text,
                new JsonArray(subject)));
        }
        var charRows = new List<(string, string, JsonArray)> { (player, description, new JsonArray(player)) };
        foreach (var c in cast) charRows.Add((c.Name, c.Description, new JsonArray(c.Name)));
        var startRows = new List<(string, string, JsonArray)>
        {
            ("Điểm xuất phát", opening, new JsonArray(places.Count > 0 ? places[0] : null)),
            ("Biến cố", tension, new JsonArray()),
        };
        var books = new JsonArray
        {
            Book("Thế giới", worldRows), Book("Nhân vật", charRows), Book("Tình thế ban đầu", startRows),
        };
        JsonNode? rules = null;
        if (request.ContainsKey("rules") && request["rules"] is not null)
        {
            var rulesNode = request["rules"];
            if (rulesNode is JsonObject rulesObj) rules = RulesCompilerCore.CompileRules(rulesObj, null);
            else throw new WorldForgeValidationException("Phiếu tùy chỉnh của Studio cần từ 1 đến 20 thuộc tính.");
        }
        var ratingValue = seedObj.ContainsKey("rating") && seedObj["rating"] is not null ? Str(seedObj["rating"]) : null;
        var output = new JsonObject();
        if (request.ContainsKey("project")) output["project"] = Clone(project);
        output["chapter"] = Truthy(chapterNode) ? Clone(chapterNode) : null;
        output["name"] = name;
        output["genre"] = genre;
        output["persona"] = persona;
        output["npcs"] = npcs;
        output["books"] = books;
        output["places"] = new JsonArray(places.Select(p => (JsonNode?)p).ToArray());
        output["opening"] = opening;
        output["tension"] = tension;
        if (carried.Count > 0) output["carried"] = new JsonArray(carried.Select(c => (JsonNode?)c).ToArray());
        if (ratingValue == "nsfw")
        {
            output["rating"] = ratingValue;
            if (seedObj.ContainsKey("pinIntimacyGm") && seedObj["pinIntimacyGm"] is JsonValue pv && pv.TryGetValue<bool>(out var pin) && pin)
                output["pinIntimacyGm"] = true;
        }
        if (rules is not null) output["rules"] = rules;
        var sources = new JsonArray();
        foreach (var f in selected)
            sources.Add(new JsonObject
            {
                ["id"] = Clone(f["id"]), ["signature"] = Clone(f["signature"]),
            });
        output["sources"] = sources;
        return output;
    }

    public static JsonArray WfeWorldBooks(JsonNode? booksNode, JsonObject loreTemplate)
    {
        if (booksNode is not JsonArray books) return new JsonArray();
        var loreEntry = (JsonObject)loreTemplate["entries"]!["0"]!;
        var output = new JsonArray();
        foreach (var node in books)
        {
            if (node is not JsonObject source) continue;
            var book = CloneObj(loreTemplate);
            book["name"] = "WFE · " + (source.ContainsKey("name") && source["name"] is not null ? JsString(source["name"]) : "undefined");
            book["description"] = source.ContainsKey("name") && source["name"] is not null ? Clone(source["name"]) : null;
            var entries = new JsonObject();
            if (source["entries"] is JsonArray sourceEntries)
                for (var uid = 0; uid < sourceEntries.Count; uid++)
                {
                    if (sourceEntries[uid] is not JsonObject entrySource) continue;
                    var entry = CloneObj(loreEntry);
                    entry["uid"] = uid;
                    entry["displayIndex"] = uid;
                    entry["comment"] = Clone(entrySource.ContainsKey("comment") ? entrySource["comment"] : null);
                    entry["content"] = Clone(entrySource.ContainsKey("content") ? entrySource["content"] : null);
                    JsonNode key;
                    if (entrySource.ContainsKey("key") && entrySource["key"] is JsonArray karr) key = Clone(karr)!;
                    else if (entrySource.ContainsKey("key") && entrySource["key"] is not null) key = Clone(entrySource["key"])!;
                    else key = new JsonArray();
                    entry["key"] = key;
                    entry["constant"] = !(key is JsonArray ka && ka.Count > 0);
                    entries[uid.ToString(System.Globalization.CultureInfo.InvariantCulture)] = entry;
                }
            book["entries"] = entries;
            output.Add(book);
        }
        return output;
    }
}
