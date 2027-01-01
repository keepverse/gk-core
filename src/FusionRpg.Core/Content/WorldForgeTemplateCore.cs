using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

/// <summary>
/// W11 T11.2c WFE T1 deterministic template builder from srcs/rpg/wfe/template.mjs:
/// normalize brief, canon snapshot selection (given normalized rows/readSnapshot
/// host shell), seeded invented names, skeleton generation and recipe digest.
/// </summary>
public static class WorldForgeTemplateCore
{
    public const string GeneratorVersion = "wfe-template-1";
    static readonly HashSet<string> PlaceKinds = new(StringComparer.Ordinal)
        { "địa danh", "địa điểm", "location", "place", "địa giới", "quốc gia", "country", "thế giới", "hiểm địa", "cửa ải", "di tích" };
    static readonly HashSet<string> FactionKinds = new(StringComparer.Ordinal)
        { "môn phái", "tổ chức", "tông phái", "gia tộc", "org", "organization", "sect", "group", "thế lực", "tông môn", "quốc gia", "country", "tộc", "bộ tộc", "triều đình", "giáo phái", "thành trì", "thế gia" };

    static readonly string[] NamePlaces = { "Cảng Sương", "Đèn Cũ", "Chợ Muối", "Bến Gãy", "Đồi Thông", "Hang Rỗng", "Tháp Lệch", "Đầm Lặng" };
    static readonly string[] NameActors = { "Lâm Vũ", "Bà Tư", "Thằng Cò", "Sư Phong", "Mai Hạ", "Ông Địa", "Cô Liễu", "Hàn Sương" };
    static readonly string[] NameFactions = { "Hội Giữ Đèn", "Thương Đoàn Muối", "Tuần Duyên", "Phường Chài", "Nhà Hạ" };

    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string Str0(JsonNode? node) => Str(node) ?? "";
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
    static JsonArray CloneArr(JsonArray a) => (JsonArray)JsonNode.Parse(a.ToJsonString())!;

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
        if (node is JsonArray arr) return string.Join(",", arr.Select(JsString));
        return "[object Object]";
    }

    static string TrimmedOrEmpty(JsonNode? node) => Str(node)?.Trim() ?? "";
    static string TextField(JsonObject brief, string key, string fallback)
    {
        var value = Str(brief.ContainsKey(key) ? brief[key] : null);
        return !string.IsNullOrEmpty(value) && value.Trim().Length > 0 ? value.Trim() : fallback;
    }

    static JsonObject NormalizeBrief(JsonNode? raw)
    {
        var brief = raw as JsonObject ?? new JsonObject();
        JsonArray places;
        if (brief["places"] is JsonArray placesArr)
            places = new JsonArray(placesArr.Where(Truthy).Select(n => (JsonNode?)JsString(n)).ToArray());
        else
            places = new JsonArray(JsString(brief.ContainsKey("places") && brief["places"] is not null ? brief["places"] : null)
                .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None)
                .Select(s => s.Trim()).Where(s => s.Length > 0).Select(s => (JsonNode?)s).ToArray());
        JsonArray cast;
        if (brief["cast"] is JsonArray castArr) cast = CloneArr(castArr);
        else
        {
            cast = new JsonArray();
            foreach (var line in JsString(brief.ContainsKey("cast") && brief["cast"] is not null ? brief["cast"] : null)
                .Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None))
            {
                var trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                var parts = trimmed.Split('|');
                var name = parts.Length > 0 ? parts[0].Trim() : "";
                var desc = parts.Length > 1 ? parts[1].Trim() : "";
                cast.Add(new JsonObject { ["name"] = name, ["description"] = desc });
            }
        }
        return new JsonObject
        {
            ["name"] = TextField(brief, "name", "Ván chưa đặt tên"),
            ["player"] = TextField(brief, "player", "Nhân vật chính"),
            ["description"] = TextField(brief, "description", ""),
            ["genre"] = TextField(brief, "genre", "Kỳ ảo"),
            ["world"] = TextField(brief, "world", ""),
            ["places"] = places,
            ["cast"] = cast,
            ["tension"] = TextField(brief, "tension", ""),
            ["opening"] = TextField(brief, "opening", ""),
        };
    }

    static JsonArray Seeded(string seed, string[] list, int count)
    {
        var outList = new List<string>();
        uint state = 2166136261;
        unchecked
        {
            foreach (var ch in seed)
                state = (uint)((long)(state ^ (uint)ch) * 16777619) & 0xffffffff;
            state &= 0xffffffff;
            for (var i = 0; i < count; i++)
            {
                state = (uint)((long)(state ^ (state >> 13)) * 1274126177) & 0xffffffff;
                var pick = list[(int)(state % (uint)list.Length)];
                if (!outList.Contains(pick)) outList.Add(pick);
            }
        }
        return new JsonArray(outList.Select(x => (JsonNode?)x).ToArray());
    }

    static double ChapterSort(JsonObject row)
    {
        var chapter = Num(row.ContainsKey("chapter") ? row["chapter"] : null);
        return chapter ?? 1e9;
    }

    static List<JsonObject> Pick(List<JsonObject> rows, Func<JsonObject, bool> predicate, int cap)
    {
        return rows.Where(predicate)
            .OrderBy(ChapterSort)
            .ThenBy(row => Str0(row["id"]), StringComparer.Ordinal)
            .Take(cap).ToList();
    }

    static readonly Regex SentenceSplit = new(@"(?<=[.!?])\s+", RegexOptions.CultureInvariant);
    static readonly Regex ChapterHeading = new(@"^\s*(Chương|Chapter)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex RevealWord = new(@"tiết lộ|kể lại|tóm tắt|người đọc", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    static string Prose(string text)
    {
        var sentences = SentenceSplit.Split(text ?? "");
        var kept = sentences.Where(sentence => !(ChapterHeading.IsMatch(sentence) && RevealWord.IsMatch(sentence)));
        return string.Join(" ", kept);
    }

    static string Slice(string value, int max) => value.Length <= max ? value : value[..max];

    static JsonObject? RawOf(JsonObject row) => row["raw"] as JsonObject;

    public static JsonObject BuildTemplate(JsonObject? inputNode = null, JsonArray? snapshotRecords = null, string? snapshotSourceDigest = null)
    {
        var input = inputNode ?? new JsonObject();
        var brief = NormalizeBrief(input["brief"]);
        var seed = input.ContainsKey("seed") && input["seed"] is not null ? JsString(input["seed"]) : "wfe-default-seed";
        var kit = input.ContainsKey("kit") && input["kit"] is not null ? JsString(input["kit"]) : "invent";
        long? horizonValue = null;
        if (input.ContainsKey("horizon") && input["horizon"] is JsonValue hv && hv.TryGetValue<double>(out var hd)
            && double.IsFinite(hd) && Math.Floor(hd) == hd && hd >= long.MinValue && hd <= long.MaxValue)
            horizonValue = (long)hd;
        JsonNode? horizonNode = horizonValue.HasValue ? JsonValue.Create(horizonValue.Value) : null;
        var rows = snapshotRecords is not null ? snapshotRecords.OfType<JsonObject>().ToList() : new List<JsonObject>();
        var hasCanon = snapshotRecords is not null;
        var sourceDigest = hasCanon ? snapshotSourceDigest : null;
        JsonObject? canonDigest = null;
        if (hasCanon)
            canonDigest = new JsonObject
            {
                ["kind"] = "novel-knowledge", ["digest"] = sourceDigest, ["horizonChapter"] = Clone(horizonNode),
            };
        var caps = input["caps"] as JsonObject ?? new JsonObject();
        int IntCap(string key, int fallback)
        {
            var n = Num(caps.ContainsKey(key) ? caps[key] : null);
            return n.HasValue ? (int)Math.Truncate(n.Value) : fallback;
        }
        var placeCap = IntCap("places", 20);
        var actorCap = IntCap("actors", 24);
        var factionCap = IntCap("factions", 12);
        var historyCap = IntCap("history", 30);

        JsonArray places, actors, factions, historySkeleton;
        string overview;
        if (rows.Count > 0)
        {
            places = new JsonArray();
            foreach (var row in Pick(rows.Where(r => Str(r["domain"]) == "glossary").ToList(),
                r => r["raw"] is JsonObject raw && PlaceKinds.Contains(Str0(raw["kind"])), placeCap))
            {
                var raw = RawOf(row);
                var kind = raw is not null && raw.ContainsKey("kind") && raw["kind"] is not null ? JsString(raw["kind"]) : "place";
                places.Add(new JsonObject
                {
                    ["id"] = Clone(row["id"]), ["name"] = Clone(row["subject"]), ["kind"] = kind,
                    ["source"] = "canon", ["chapter"] = Clone(row.ContainsKey("chapter") ? row["chapter"] : null),
                });
            }
            actors = new JsonArray();
            foreach (var row in Pick(rows.Where(r => Str(r["domain"]) == "characters").ToList(), _ => true, actorCap))
            {
                var raw = RawOf(row);
                var note = Slice(raw is not null && raw.ContainsKey("note") && raw["note"] is not null ? JsString(raw["note"]) : "", 160);
                actors.Add(new JsonObject
                {
                    ["id"] = Clone(row["id"]), ["name"] = Clone(row["subject"]),
                    ["role"] = raw is not null && raw.ContainsKey("role") && raw["role"] is not null ? JsString(raw["role"]) : "",
                    ["note"] = note, ["source"] = "canon",
                    ["chapter"] = Clone(row.ContainsKey("chapter") ? row["chapter"] : null),
                });
            }
            factions = new JsonArray();
            foreach (var row in Pick(rows.Where(r => Str(r["domain"]) == "glossary").ToList(),
                r => r["raw"] is JsonObject raw && FactionKinds.Contains(Str0(raw["kind"])), factionCap))
            {
                var raw = RawOf(row);
                var kind = raw is not null && raw.ContainsKey("kind") && raw["kind"] is not null ? JsString(raw["kind"]) : "faction";
                factions.Add(new JsonObject
                {
                    ["id"] = Clone(row["id"]), ["name"] = Clone(row["subject"]), ["kind"] = kind,
                    ["source"] = "canon", ["chapter"] = Clone(row.ContainsKey("chapter") ? row["chapter"] : null),
                });
            }
            historySkeleton = new JsonArray();
            foreach (var row in Pick(rows.Where(r => Str(r["domain"]) == "timeline").ToList(), _ => true, historyCap))
            {
                var raw = RawOf(row);
                var rawTarget = raw is not null && raw.ContainsKey("target") && raw["target"] is not null ? Clone(raw["target"]) : null;
                var h = new JsonObject
                {
                    ["id"] = Clone(row["id"]),
                    ["atChapter"] = Clone(row.ContainsKey("chapter") ? row["chapter"] : null),
                    ["subjectId"] = rawTarget,
                    ["key"] = Clone(row.ContainsKey("key") ? row["key"] : null),
                    ["outcome"] = Clone(row.ContainsKey("text") ? row["text"] : null),
                    ["storyTime"] = Clone(row.ContainsKey("storyTime") ? row["storyTime"] : null),
                    ["fixed"] = true, ["source"] = "canon",
                };
                var visibility = Str(row["visibility"]);
                if (!string.IsNullOrEmpty(visibility) && visibility != "public")
                {
                    h["secret"] = true;
                    h["visibility"] = visibility;
                }
                if (row.ContainsKey("holders") && Truthy(row["holders"])) h["known"] = Clone(row["holders"]);
                historySkeleton.Add(h);
            }
            var summaries = rows.Where(r =>
            {
                if (Str(r["domain"]) != "summaries") return false;
                var vis = r.ContainsKey("visibility") && r["visibility"] is not null ? Str(r["visibility"]) : "public";
                return (vis ?? "public") == "public";
            }).ToList();
            var capHorizon = Math.Min(horizonValue ?? 5, 5);
            var early = summaries.Where(r =>
            {
                var ch = Num(r.ContainsKey("chapter") ? r["chapter"] : null) ?? 0;
                return ch <= capHorizon;
            }).ToList();
            var chosen = (early.Count > 0 ? early : summaries).Take(2);
            overview = Slice(string.Join(" ", chosen.Select(r => Prose(Str0(r["text"])))), 500);
        }
        else
        {
            var briefPlayer = Str0(brief["player"]);
            places = new JsonArray(Seeded(seed, NamePlaces, 3).Select((node, idx) => (JsonNode?)new JsonObject
            {
                ["id"] = "place_" + idx, ["name"] = Clone(node), ["kind"] = "place", ["source"] = "worldgen",
            }).ToArray());
            actors = new JsonArray();
            var actorNames = Seeded(seed, NameActors.Where(name => name != briefPlayer).ToArray(), 3);
            for (var i = 0; i < actorNames.Count; i++)
                actors.Add(new JsonObject
                {
                    ["id"] = "actor_" + i, ["name"] = Clone(actorNames[i]), ["role"] = "người trong vùng", ["source"] = "worldgen",
                });
            factions = new JsonArray();
            var factionNames = Seeded(seed, NameFactions, 3);
            for (var i = 0; i < factionNames.Count; i++)
                factions.Add(new JsonObject
                {
                    ["id"] = "faction_" + i, ["name"] = Clone(factionNames[i]), ["kind"] = "faction", ["source"] = "worldgen",
                });
            historySkeleton = new JsonArray
            {
                new JsonObject
                {
                    ["id"] = "wh_0", ["atChapter"] = 1, ["key"] = "thành lập",
                    ["outcome"] = "Những người đầu tiên dựng " + (places.Count > 0 ? Str0(places[0]!["name"]) : "nơi này") + ".",
                    ["fixed"] = false, ["source"] = "worldgen",
                },
                new JsonObject
                {
                    ["id"] = "wh_1", ["atChapter"] = 2, ["key"] = "chia rẽ",
                    ["outcome"] = (factions.Count > 0 ? Str0(factions[0]!["name"]) : "Một nhóm") + " tách khỏi "
                        + (factions.Count > 1 ? Str0(factions[1]!["name"]) : "nhóm cũ") + ".",
                    ["fixed"] = false, ["source"] = "worldgen",
                },
                new JsonObject
                {
                    ["id"] = "wh_2", ["atChapter"] = 3, ["key"] = "tai ương",
                    ["outcome"] = "Một trận bão lớn đổi chủ " + (places.Count > 1 ? Str0(places[1]!["name"]) : "bến") + ".",
                    ["fixed"] = false, ["source"] = "worldgen",
                },
            };
            overview = Str0(brief["world"]);
        }

        if (rows.Count == 0 && ((brief["places"] as JsonArray)?.Count ?? 0) > 0)
        {
            var additions = new JsonArray();
            var bp = (JsonArray)brief["places"]!;
            for (var i = 0; i < bp.Count; i++)
                additions.Add(new JsonObject { ["id"] = "brief_place_" + i, ["name"] = Clone(bp[i]), ["kind"] = "place", ["source"] = "brief" });
            var combined = new JsonArray();
            foreach (var node in additions) combined.Add(Clone(node));
            foreach (var node in places) combined.Add(Clone(node));
            places = new JsonArray(combined.Take(placeCap).Select(n => Clone(n)).ToArray());
        }
        if (rows.Count == 0 && ((brief["cast"] as JsonArray)?.Count ?? 0) > 0)
        {
            var additions = new JsonArray();
            var bc = (JsonArray)brief["cast"]!;
            for (var i = 0; i < bc.Count; i++)
            {
                var entry = bc[i];
                JsonNode? nameNode = entry is JsonObject eo && eo.ContainsKey("name") && eo["name"] is not null ? eo["name"] : entry;
                JsonNode? descNode = entry is JsonObject eo2 && eo2.ContainsKey("description") && eo2["description"] is not null
                    ? eo2["description"] : JsonValue.Create("người quanh bạn");
                additions.Add(new JsonObject
                {
                    ["id"] = "brief_actor_" + i,
                    ["name"] = Clone(nameNode),
                    ["role"] = Clone(descNode),
                    ["source"] = "brief",
                });
            }
            var combined = new JsonArray();
            foreach (var node in additions) combined.Add(Clone(node));
            foreach (var node in actors) combined.Add(Clone(node));
            actors = new JsonArray(combined.Take(actorCap).Select(n => Clone(n)).ToArray());
        }

        var briefView = CloneObj(brief);
        if (rows.Count > 0)
        {
            briefView["world"] = "";
            briefView["places"] = new JsonArray();
            briefView["cast"] = new JsonArray();
            briefView["tension"] = "";
            briefView["opening"] = "";
        }
        var seenActors = new HashSet<string>(StringComparer.Ordinal) { Str0(brief["player"]).ToLowerInvariant() };
        var actorsFiltered = new JsonArray();
        foreach (var node in actors)
        {
            if (node is not JsonObject actor) continue;
            var key = JsString(actor["name"]).ToLowerInvariant();
            if (key.Length == 0 || seenActors.Contains(key)) continue;
            seenActors.Add(key);
            actorsFiltered.Add(CloneObj(actor));
        }
        actors = actorsFiltered;
        var seenPlaces = new HashSet<string>(StringComparer.Ordinal);
        var placesFiltered = new JsonArray();
        foreach (var node in places)
        {
            if (node is not JsonObject place) continue;
            var key = JsString(place["name"]).ToLowerInvariant();
            if (key.Length == 0 || seenPlaces.Contains(key)) continue;
            seenPlaces.Add(key);
            placesFiltered.Add(CloneObj(place));
        }
        places = placesFiltered;

        var history = historySkeleton;
        var needs = new JsonArray();
        for (var i = 0; i < Math.Min(8, actors.Count); i++)
        {
            var actor = (JsonObject)actors[i]!;
            var work = new JsonObject { ["stepId"] = "work_" + i, ["op"] = "work" };
            if (places.Count > 0)
            {
                var place = (JsonObject)places[i % places.Count]!;
                work["placeId"] = Clone(place["id"]);
            }
            work["dueDay"] = 3 + i;
            work["causeRef"] = i < history.Count && history[i] is JsonObject h
                ? "history:" + Str0(h["id"]) : "actor:" + Str0(actor["id"]);
            needs.Add(new JsonObject
            {
                ["personId"] = Clone(actor["id"]), ["eat"] = 80, ["rest"] = 70,
                ["workQueue"] = new JsonArray(work),
            });
        }

        var localEnv = new JsonObject
        {
            ["weather"] = "mưa phùn",
            ["cells"] = new JsonArray
            {
                new JsonObject { ["x"] = 0, ["y"] = 0, ["material"] = "gỗ", ["burnable"] = true, ["fire"] = 1 },
                new JsonObject { ["x"] = 1, ["y"] = 0, ["material"] = "gỗ", ["burnable"] = true },
                new JsonObject { ["x"] = 2, ["y"] = 0, ["material"] = "đá", ["burnable"] = false },
                new JsonObject { ["x"] = 0, ["y"] = 1, ["material"] = "nước", ["water"] = 1 },
            },
        };
        string[] kitGoods = kit == "tu-tien" ? new[] { "linh thạch", "đan dược", "phù lục" }
            : kit == "coastal-mystery" ? new[] { "cá khô", "muối", "dầu đèn" }
            : new[] { "thực phẩm", "vật liệu", "đồ dùng" };
        var production = new JsonArray();
        for (var i = 0; i < Math.Min(3, places.Count); i++)
        {
            var place = (JsonObject)places[i]!;
            var prod = new JsonObject
            {
                ["id"] = "prod_" + i, ["placeId"] = Clone(place["id"]), ["good"] = kitGoods[i % 3],
                ["perDay"] = 2, ["store"] = 10, ["cap"] = 100,
            };
            if (i == 0 && places.Count > 1)
            {
                var next = (JsonObject)places[1]!;
                prod["route"] = new JsonObject
                {
                    ["id"] = "caravan_0", ["toPlaceId"] = Clone(next["id"]), ["good"] = "cá khô",
                    ["amount"] = 5, ["days"] = 2, ["progress"] = 0, ["transferId"] = "transfer_0",
                    ["authorityRef"] = history.Count > 0 && history[0] is JsonObject h0 ? "history:" + Str0(h0["id"]) : "place:" + Str0(place["id"]),
                    ["status"] = "running",
                };
            }
            production.Add(prod);
        }

        var slots = new JsonObject
        {
            ["grievances"] = new JsonObject { ["cap"] = 6, ["required"] = Arr("byId", "againstId", "motive", "issue", "causeRef", "demand", "severity") },
            ["warCauses"] = new JsonObject { ["cap"] = 3, ["required"] = Arr("grievanceRefs", "aggressorId", "defenderId", "aim", "declaredByRef", "sustainDays") },
            ["authorities"] = new JsonObject { ["cap"] = 6, ["required"] = Arr("factionId", "scope", "grantedByRef", "causeRef", "enforcerRef") },
            ["enforcers"] = new JsonObject { ["cap"] = 6, ["required"] = Arr("id", "kind", "capacity", "loyalty") },
            ["norms"] = new JsonObject { ["cap"] = 5, ["required"] = Arr("id", "scope", "rule", "causeRef") },
            ["bottlenecks"] = new JsonObject { ["cap"] = 5, ["required"] = Arr("id", "placeId", "good", "demand", "supply") },
            ["seeds"] = new JsonObject { ["cap"] = 5, ["required"] = Arr("id", "kind", "plantedAtDay", "dueAtDay", "payoffRef", "audience") },
            ["causalLinks"] = new JsonObject { ["cap"] = 8, ["required"] = Arr("from", "to", "why") },
        };

        var overviewText = rows.Count > 0 ? (overview ?? "") : (Str0(brief["world"]).Length > 0 ? Str0(brief["world"]) : overview ?? "");
        var world = new JsonObject
        {
            ["name"] = Clone(brief["name"]), ["genre"] = Clone(brief["genre"]), ["overview"] = overviewText,
            ["places"] = places, ["actors"] = actors, ["factions"] = factions,
        };
        var template = new JsonObject
        {
            ["templateVersion"] = 3,
            ["generatorVersion"] = GeneratorVersion,
            ["kit"] = kit,
            ["seed"] = seed,
            ["sourceMode"] = rows.Count > 0 ? "canon" : "invent",
            ["horizon"] = horizonNode,
            ["canonDigest"] = canonDigest,
            ["brief"] = briefView,
            ["world"] = world,
            ["historySkeleton"] = history,
            ["needsSkeleton"] = needs,
            ["localEnvSkeleton"] = localEnv,
            ["productionSkeleton"] = production,
            ["slots"] = slots,
        };
        template["recipeDigest"] = WorldForgeStableCore.TemplateDigest(template);
        return template;
    }

    static JsonArray Arr(params string[] items) => new(items.Select(x => (JsonNode?)x).ToArray());
}
