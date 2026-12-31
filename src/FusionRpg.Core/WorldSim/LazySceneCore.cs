using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Actions;
using FusionRpg.Core.Hashing;
using FusionRpg.Core.Time;

namespace FusionRpg.Core.WorldSim;

public sealed record OpenSceneResult(bool Ok, bool Replayed = false, string? Code = null, JsonArray? Scenes = null);

public sealed record ScenePresenceResult(IReadOnlyList<string> PresentPeople, IReadOnlyList<string> CapturedPeople, double NowMinute);

public sealed record ResolveSceneResult(
    JsonArray Scenes,
    bool Found,
    bool ResolvedNow = false,
    bool CanResume = false,
    string? Outcome = null,
    string? Reason = null);

/// <summary>
/// Pure unfinished-scene/due-scene helpers from snapshot <c>ext/lazy.service.ts</c>
/// (W8 T8.3-3b-2b-2b): strict scene proposal validation (zod sceneProposal parity),
/// scene presence lookup, one-shot resolution, settle, and checkMeeting. DB operations
/// (readDueIndex readers, injectShockHeld persistence, readChatLazySources) stay
/// host/Data adapters; the pure scene rules and lazy-world core carry the behaviour.
/// </summary>
public static class LazySceneCore
{
    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        JsonValue v when v.TryGetValue<long>(out var l) => l != 0,
        JsonValue v when v.TryGetValue<int>(out var i) => i != 0,
        _ => true,
    };

    static string? StrOf(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    static string JsText(JsonNode? node)
    {
        if (node is null) return "undefined";
        if (node is JsonValue v)
        {
            if (v.TryGetValue<string>(out var s)) return s;
            if (v.TryGetValue<bool>(out var b)) return b ? "true" : "false";
            if (v.TryGetValue<double>(out var d)) return JsJson.NumberToString(d);
            if (v.TryGetValue<long>(out var l)) return l.ToString(CultureInfo.InvariantCulture);
            if (v.TryGetValue<int>(out var i)) return i.ToString(CultureInfo.InvariantCulture);
        }
        return node.ToJsonString();
    }

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Truncate(value) == value && Math.Abs(value) <= 9007199254740991.0;

    static bool IsNonNegativeSafeInteger(JsonNode? node) => TryNumber(node, out var value) && IsSafeInteger(value) && value >= 0;

    static bool IsSafeNonNegativeInteger(JsonNode? node) =>
        TryNumber(node, out var value) && IsSafeInteger(value) && value >= 0;

    static bool IsSafePositiveIntegerNode(JsonNode? node) => TryNumber(node, out var value) && IsSafeInteger(value) && value > 0;

    static string? TrimName(JsonNode? node, int maxChars = 160, bool isName = true)
    {
        var raw = StrOf(node);
        if (raw is null) return null;
        var value = raw.Trim();
        if (value.Length == 0 || value.Length > maxChars) return null;
        if (isName && value.Any(ch => ch == '[' || ch == ']' || ch == '{' || ch == '}' || char.IsControl(ch))) return null;
        return value;
    }

    static string? TrimChoice(JsonNode? node)
    {
        var raw = StrOf(node);
        if (raw is null) return null;
        var value = raw.Trim();
        return value.Length == 0 || value.Length > 2048 ? null : value;
    }

    public static JsonArray UnfinishedScenes(JsonObject meta)
    {
        var output = new JsonArray();
        if (meta["gameUnfinishedScenes"] is not JsonArray array) return output;
        foreach (var item in array)
        {
            if (item is JsonObject scene && StrOf(scene["id"]) is not null)
                output.Add(CloneObj(scene));
        }
        return output;
    }

    static double EffectiveSceneCap(JsonObject meta)
    {
        if (meta["gameExtensions"] is JsonObject extensions
            && extensions["SIM2"] is JsonObject flag
            && flag["config"] is JsonObject config)
        {
            var cap = config["openSceneCap"];
            if (cap is not null && Truthy(cap) && TryNumber(cap, out var value) && IsSafeInteger(value) && value > 0)
                return value;
        }
        return 6;
    }

    static readonly HashSet<string> SceneKeys = new(StringComparer.Ordinal)
    {
        "id", "people", "placeId", "pendingChoice", "openedAtMinute", "deadlineMinute", "onExpire",
    };
    static readonly HashSet<string> OnExpireValues = new(StringComparer.Ordinal) { "expired", "rejected", "walked-away" };

    public static OpenSceneResult OpenUnfinishedScene(JsonObject meta, JsonNode? input)
    {
        if (input is not JsonObject raw) return new OpenSceneResult(false, Code: "bad_proposal");
        foreach (var pair in raw)
            if (!SceneKeys.Contains(pair.Key)) return new OpenSceneResult(false, Code: "bad_proposal");
        var id = TrimName(raw["id"]);
        var placeId = TrimName(raw["placeId"]);
        var pendingChoice = TrimChoice(raw["pendingChoice"]);
        if (id is null || placeId is null || pendingChoice is null) return new OpenSceneResult(false, Code: "bad_proposal");
        if (raw["people"] is not JsonArray peopleArray || peopleArray.Count < 1 || peopleArray.Count > 64)
            return new OpenSceneResult(false, Code: "bad_proposal");
        var people = new List<string>();
        foreach (var personNode in peopleArray)
        {
            var person = TrimName(personNode);
            if (person is null) return new OpenSceneResult(false, Code: "bad_proposal");
            people.Add(person);
        }
        if (!IsSafeNonNegativeInteger(raw["deadlineMinute"])) return new OpenSceneResult(false, Code: "bad_proposal");
        TryNumber(raw["deadlineMinute"], out var deadlineMinute);
        var onExpire = StrOf(raw["onExpire"]);
        if (onExpire is null || !OnExpireValues.Contains(onExpire)) return new OpenSceneResult(false, Code: "bad_proposal");
        double? openedAtMinute = null;
        if (raw.ContainsKey("openedAtMinute"))
        {
            if (!IsSafeNonNegativeInteger(raw["openedAtMinute"])) return new OpenSceneResult(false, Code: "bad_proposal");
            TryNumber(raw["openedAtMinute"], out var openedValue);
            openedAtMinute = openedValue;
        }
        var now = GameClock.WorldMinute(meta);
        var opened = openedAtMinute ?? now;
        if (deadlineMinute <= opened || opened > now) return new OpenSceneResult(false, Code: "bad_proposal");

        var deduped = new JsonArray();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var person in people)
            if (seen.Add(person)) deduped.Add(person);

        var scene = new JsonObject
        {
            ["id"] = id,
            ["people"] = JsonNode.Parse(deduped.ToJsonString()),
            ["placeId"] = placeId,
            ["pendingChoice"] = pendingChoice,
        };
        if (openedAtMinute.HasValue)
        {
            scene["openedAtMinute"] = openedAtMinute.Value;
            scene["deadlineMinute"] = deadlineMinute;
            scene["onExpire"] = onExpire;
        }
        else
        {
            scene["deadlineMinute"] = deadlineMinute;
            scene["onExpire"] = onExpire;
            scene["openedAtMinute"] = opened;
        }

        var scenes = UnfinishedScenes(meta);
        JsonObject? prior = null;
        foreach (var item in scenes)
            if (item is JsonObject obj && StrOf(obj["id"]) == id) { prior = obj; break; }
        if (prior is not null)
        {
            var priorPlace = StrOf(prior["placeId"]);
            var priorChoice = StrOf(prior["pendingChoice"]);
            var priorOnExpire = StrOf(prior["onExpire"]);
            var priorDeadline = TryNumber(prior["deadlineMinute"], out var pd) ? pd : double.NaN;
            var samePeople = prior["people"] is not null && scene["people"] is not null
                && JsJson.Stringify(prior["people"]) == JsJson.Stringify(scene["people"]);
            if (priorPlace == placeId && priorChoice == pendingChoice && priorDeadline == deadlineMinute
                && priorOnExpire == onExpire && samePeople)
                return new OpenSceneResult(true, Replayed: true, Scenes: scenes);
            return new OpenSceneResult(false, Code: "conflict");
        }
        var openCount = scenes.Count(item => item is JsonObject obj && !Truthy(obj["resolved"]));
        if (openCount >= EffectiveSceneCap(meta))
            return new OpenSceneResult(false, Code: "too_many_open_scenes");
        scenes.Add(scene);
        return new OpenSceneResult(true, Replayed: false, Scenes: scenes);
    }

    public static ScenePresenceResult ScenePresence(JsonObject meta, JsonObject scene, double nowMinute)
    {
        var presentPeople = new List<string>();
        var capturedPeople = new List<string>();
        var scenePlace = StrOf(scene["placeId"]);
        var npcArray = meta["gameNpcs"] as JsonArray;
        if (scene["people"] is JsonArray people)
        {
            foreach (var personNode in people)
            {
                var person = StrOf(personNode);
                if (person is null) continue;
                if (person == "pc" || person == "party") { presentPeople.Add(person); continue; }
                JsonObject? npc = null;
                if (npcArray is not null)
                {
                    foreach (var candidate in npcArray)
                    {
                        if (candidate is not JsonObject obj) continue;
                        var idVal = obj["id"];
                        var worldIdVal = obj["worldId"];
                        var matchId = idVal is JsonValue iv && iv.TryGetValue<string>(out var ids) && ids == person;
                        var matchWorld = worldIdVal is JsonValue wv && wv.TryGetValue<string>(out var wids) && wids == person;
                        var matchNpcPrefix = "npc:" + JsText(idVal) == person;
                        if (matchId || matchWorld || matchNpcPrefix) { npc = obj; break; }
                    }
                }
                if (npc is not null)
                {
                    if (Truthy(npc["captured"]) || Truthy(npc["captive"]) || StrOf(npc["status"]) == "captured")
                        capturedPeople.Add(person);
                    var placeVal = npc["placeId"] is not null ? npc["placeId"] : npc["location"];
                    var placeId = StrOf(placeVal);
                    if (!Truthy(npc["dead"]) && placeId is not null && scenePlace is not null && placeId == scenePlace)
                        presentPeople.Add(person);
                }
            }
        }
        return new ScenePresenceResult(presentPeople, capturedPeople, nowMinute);
    }

    public static ResolveSceneResult ResolveUnfinishedScene(JsonObject meta, string id, string? decision = null)
    {
        var scenes = UnfinishedScenes(meta);
        var index = -1;
        for (var i = 0; i < scenes.Count; i++)
            if (scenes[i] is JsonObject obj && StrOf(obj["id"]) == id) { index = i; break; }
        if (index < 0) return new ResolveSceneResult(scenes, false);
        var scene = (JsonObject)scenes[index]!;
        var now = GameClock.WorldMinute(meta);
        var presence = ScenePresence(meta, scene, now);
        var result = LazyWorldCore.ResolveUnfinishedOnce(scene, now, presence.PresentPeople, presence.CapturedPeople);
        var scenePlace = StrOf(scene["placeId"]);
        if (result.Outcome is null && (Places.HerePlaceId(meta) != scenePlace || Truthy(meta["gameTransitStop"])))
            return new ResolveSceneResult(scenes, true, false, false, null, "away");
        var next = new JsonArray();
        for (var i = 0; i < scenes.Count; i++) next.Add(Clone(scenes[i]));
        if (result.Outcome is null && !string.IsNullOrEmpty(decision))
        {
            var updated = CloneObj(scene);
            updated["resolved"] = decision;
            updated["resolvedAtMinute"] = now;
            next[index] = updated;
            return new ResolveSceneResult(next, true, true, false, decision);
        }
        next[index] = CloneObj(result.Scene);
        return new ResolveSceneResult(next, true, result.ResolvedNow, result.Outcome is null, result.Outcome, result.Reason);
    }

    public static JsonObject SettleUnfinished(JsonObject meta, double now)
    {
        var scenes = UnfinishedScenes(meta);
        var hasOpen = scenes.Any(item => item is JsonObject obj && !Truthy(obj["resolved"]));
        if (!hasOpen) return new JsonObject();
        var changed = false;
        var next = new JsonArray();
        foreach (var item in scenes)
        {
            var scene = (JsonObject)item!;
            if (Truthy(scene["resolved"])) { next.Add(CloneObj(scene)); continue; }
            var presence = ScenePresence(meta, scene, now);
            var result = LazyWorldCore.ResolveUnfinishedOnce(scene, now, presence.PresentPeople, presence.CapturedPeople);
            changed |= result.ResolvedNow;
            next.Add(CloneObj(result.Scene));
        }
        return changed ? new JsonObject { ["gameUnfinishedScenes"] = next } : new JsonObject();
    }

    public static MeetingOutcome CheckMeeting(LazyRefPresence a, LazyRefPresence b, DayWindow window, double? epochDay = null) =>
        LazyWorldCore.FirstIntersection(a, b, window, epochDay);
}
