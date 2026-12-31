using System.Globalization;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record AdvanceLeg(string Key, double Minutes);

public sealed class Proposal
{
    public string Id { get; set; } = "";
    public string Owner { get; set; } = "";
    public double? TagIndex { get; set; }
    public JsonObject? Payload { get; set; }
}

public sealed class AdvanceInput
{
    public string? RequestId { get; set; }
    public string? IntentHash { get; set; }
    public string? ActorId { get; set; }
    public string? TurnKey { get; set; }
    public string? ExpectedHead { get; set; }
    public double Seed { get; set; }
    public string ActionKey { get; set; } = "";
    public double? ExpectedRevision { get; set; }
    public string Cause { get; set; } = "";
    public double Minutes { get; set; }
    public IReadOnlyList<AdvanceLeg>? Legs { get; set; }
    public IReadOnlyList<Proposal>? Proposals { get; set; }
}

public sealed class RawEngineEvent
{
    public string? EventId { get; set; }
    public string Kind { get; set; } = "";
    public string? Owner { get; set; }
    public EngineSourceRef? SourceRef { get; set; }
    public double? AtMinute { get; set; }
    public JsonObject? Data { get; set; }
}

public sealed record TickContext(
    string RequestId,
    string Cause,
    double Seed,
    double Serial,
    EngineSourceRef SourceRef,
    string? TurnKey,
    double AtMinute);

public sealed record ProposalContext(
    string RequestId,
    string Cause,
    double Seed,
    double Serial,
    EngineSourceRef SourceRef,
    string? TurnKey,
    double ProposalSerial,
    double AtMinute);

public sealed class TickResult
{
    public JsonObject? State { get; set; }
    public IReadOnlyList<RawEngineEvent>? Events { get; set; }
    public IReadOnlyList<JsonObject>? Rolls { get; set; }
}

public sealed class ProposalResolution
{
    public bool Ok { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
    public JsonObject? State { get; set; }
    public IReadOnlyList<RawEngineEvent>? Events { get; set; }
    public IReadOnlyList<JsonObject>? Rolls { get; set; }

    public static ProposalResolution Refuse(string code, string? message = null) => new() { Ok = false, Code = code, Message = message };
    public static ProposalResolution Accept(JsonObject? state = null, IReadOnlyList<RawEngineEvent>? events = null, IReadOnlyList<JsonObject>? rolls = null)
        => new() { Ok = true, State = state, Events = events, Rolls = rolls };
}

public interface ITickProvider
{
    string Id { get; }
    double Order { get; }
    double? NextBoundary(JsonObject state, double fromMinute, double toMinute);
    TickResult Tick(JsonObject state, double atMinute, TickContext ctx);
}

public sealed class AdvanceSimOptions
{
    public Func<Proposal, JsonObject, ProposalContext, ProposalResolution>? ResolveProposal { get; set; }
    public double? MaxBoundarySteps { get; set; }
    public double? MaxCatchupMinutes { get; set; }
    public bool Sim2 { get; set; }
    public double? TickBudget { get; set; }
}

public sealed record ProposalRefusal(string ProposalId, string Owner, string Code);

public sealed class AdvanceSimResult
{
    public bool Ok { get; set; }
    public string? Code { get; set; }
    public string? Message { get; set; }
    public double? CurrentRevision { get; set; }
    public double? SuggestedMinutes { get; set; }
    public JsonObject? Sim { get; set; }
    public JsonObject? State { get; set; }
    public JsonObject? Receipt { get; set; }
    public List<JsonObject> Receipts { get; set; } = new();
    public JsonNode? Events { get; set; }
    public JsonNode? Rolls { get; set; }
    public bool Replayed { get; set; }
    public bool Capped { get; set; }
    public List<ProposalRefusal> Refusals { get; set; } = new();
}

/// <summary>
/// Pure time commit from snapshot <c>shared/features/ext/sim.ts advanceSim</c>
/// (W8 T8.3-3b-2, U3). One time gate, serial/revision, idempotent replay, proposals,
/// boundary tick providers, receipts and SIM2 digest. Golden vectors from Node 25.
/// </summary>
public static class AdvanceSim
{
    const double MaxSafeInteger = 9007199254740991;

    static double JsRound(double value) => Math.Floor(value + 0.5);

    static bool IsSafeInteger(double value) =>
        double.IsFinite(value) && Math.Floor(value) == value && Math.Abs(value) <= MaxSafeInteger;

    static string JsNum(double value) =>
        Math.Floor(value) == value && Math.Abs(value) < 1e15
            ? ((long)value).ToString(CultureInfo.InvariantCulture)
            : value.ToString("R", CultureInfo.InvariantCulture);

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());

    static JsonObject CloneObj(JsonObject? obj) => obj is null ? new JsonObject() : JsonNode.Parse(obj.ToJsonString())!.AsObject();

    static double GetNum(JsonObject obj, string key, double fallback = 0)
    {
        if (obj.TryGetPropertyValue(key, out var node) && node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
        }
        return fallback;
    }

    static bool Truthy(JsonNode? node) => node switch
    {
        null => false,
        JsonValue v when v.TryGetValue<bool>(out var b) => b,
        JsonValue v when v.TryGetValue<string>(out var s) => s.Length > 0,
        JsonValue v when v.TryGetValue<double>(out var d) => d != 0 && !double.IsNaN(d),
        _ => true,
    };

    static void Assign(JsonObject target, JsonObject patch)
    {
        foreach (var pair in patch)
            target[pair.Key] = Clone(pair.Value);
    }

    static JsonObject SourceRefToJson(EngineSourceRef sourceRef)
    {
        var obj = new JsonObject { ["owner"] = sourceRef.Owner };
        if (sourceRef.EffectId is not null) obj["effectId"] = sourceRef.EffectId;
        obj["revision"] = sourceRef.Revision;
        if (sourceRef.TurnKey is not null) obj["turnKey"] = sourceRef.TurnKey;
        if (sourceRef.Anchor is not null)
            obj["anchor"] = new JsonObject { ["messageId"] = sourceRef.Anchor.MessageId, ["swipeIndex"] = sourceRef.Anchor.SwipeIndex };
        return obj;
    }

    static JsonObject RefJson(JsonNode? raw)
    {
        var owner = raw is JsonObject o && o["owner"] is JsonValue ov && ov.TryGetValue<string>(out var os) ? os : "";
        var revision = raw is JsonObject o2 && o2.TryGetPropertyValue("revision", out var rv) ? (rv is JsonValue rvv && rvv.TryGetValue<double>(out var rd) ? rd : GetNum(o2, "revision")) : 0;
        var obj = new JsonObject { ["owner"] = owner, ["revision"] = revision };
        if (raw is JsonObject o3)
        {
            if (o3.TryGetPropertyValue("effectId", out var ei) && ei is not null) obj["effectId"] = Clone(ei);
            if (o3.TryGetPropertyValue("turnKey", out var tk) && tk is not null) obj["turnKey"] = Clone(tk);
            if (o3.TryGetPropertyValue("anchor", out var anchor) && anchor is not null) obj["anchor"] = Clone(anchor);
        }
        return obj;
    }

    static JsonObject MakeEvent(RawEngineEvent partial, double serial, int index, JsonObject sourceRef, double atMinute)
    {
        var owner = !string.IsNullOrEmpty(partial.Owner) ? partial.Owner! : sourceRef["owner"]!.GetValue<string>();
        var sourceRefOut = partial.SourceRef is not null ? SourceRefToJson(partial.SourceRef) : CloneObj(sourceRef);
        var obj = new JsonObject
        {
            ["eventId"] = !string.IsNullOrEmpty(partial.EventId)
                ? partial.EventId!
                : $"ev:{JsNum(serial)}:{owner}:{partial.Kind}:{index}",
            ["kind"] = partial.Kind,
            ["owner"] = owner,
            ["sourceRef"] = sourceRefOut,
            ["atMinute"] = partial.AtMinute ?? atMinute,
        };
        if (partial.Data is not null) obj["data"] = CloneObj(partial.Data);
        return obj;
    }

    static JsonObject? FindReplay(JsonObject sim, string requestId, string intentHash, string? actorId, out string status)
    {
        status = "none";
        var requests = sim["recentRequests"] as JsonArray;
        JsonObject? previous = null;
        JsonObject? sameId = null;
        var branchLife = sim.TryGetPropertyValue("branchLife", out var bl) && bl is not null ? GetNum(sim, "branchLife") : 0;
        if (requests is not null)
        {
            foreach (var item in requests)
            {
                if (item is not JsonObject entry) continue;
                var rid = entry["requestId"] is JsonValue rv && rv.TryGetValue<string>(out var rs) ? rs : null;
                if (rid != requestId) continue;
                sameId ??= entry;
                var entryActor = entry["actorId"] is JsonValue av && av.TryGetValue<string>(out var astr) ? astr : "";
                if (entryActor != (actorId ?? "")) continue;
                var entryBranch = entry.TryGetPropertyValue("branchLife", out var eb) && eb is not null ? GetNum(entry, "branchLife") : 0;
                if (entryBranch != branchLife) continue;
                previous = entry;
                break;
            }
        }
        if (previous is null)
        {
            status = sameId is not null ? "conflict" : "none";
            return null;
        }
        var previousIntent = previous["intentHash"] is JsonValue pv && pv.TryGetValue<string>(out var pi) ? pi : null;
        if (previousIntent != intentHash) { status = "conflict"; return null; }
        var previousReceiptId = previous["receiptId"] is JsonValue prv && prv.TryGetValue<string>(out var pri) ? pri : null;
        JsonObject? receipt = null;
        if (sim["recentReceipts"] is JsonArray receipts)
        {
            foreach (var item in receipts)
            {
                if (item is not JsonObject r) continue;
                if (r["receiptId"] is JsonValue rv && rv.TryGetValue<string>(out var rid) && rid == previousReceiptId)
                {
                    receipt = r;
                    break;
                }
            }
        }
        if (receipt is null && sim["lastReceipt"] is JsonObject last
            && last["receiptId"] is JsonValue lv && lv.TryGetValue<string>(out var lid) && lid == previousReceiptId)
            receipt = last;
        var receiptRequest = receipt?["requestId"] is JsonValue rqv && rqv.TryGetValue<string>(out var rq) ? rq : null;
        var receiptIntent = receipt?["intentHash"] is JsonValue riv && riv.TryGetValue<string>(out var ri) ? ri : null;
        status = receipt is not null && receiptRequest == requestId && receiptIntent == intentHash ? "ok" : "conflict";
        return status == "ok" ? receipt : null;
    }

    static AdvanceSimResult Fail(string code, string? message = null, double? currentRevision = null, double? suggestedMinutes = null) => new()
    {
        Ok = false, Code = code, Message = message, CurrentRevision = currentRevision, SuggestedMinutes = suggestedMinutes,
    };

    public static AdvanceSimResult Run(JsonObject inputState, AdvanceInput input, IReadOnlyList<ITickProvider>? providers = null,
        AdvanceSimOptions? options = null)
    {
        providers ??= Array.Empty<ITickProvider>();
        options ??= new AdvanceSimOptions();
        var state = CloneObj(inputState);
        var sim = state["sim"] as JsonObject ?? new JsonObject();

        var requestId = (input.RequestId ?? "").Trim();
        var intentHash = (input.IntentHash ?? "").Trim();
        if (requestId.Length == 0 || intentHash.Length == 0)
            return Fail("bad_proposal", "requestId/intentHash required");
        if (!double.IsFinite(input.Minutes) || input.Minutes < 0)
            return Fail("bad_proposal", "minutes must be >= 0");
        if (!SimCore.AdvanceCauses.Contains(input.Cause))
            return Fail("bad_proposal", "invalid cause");

        var prior = FindReplay(sim, requestId, intentHash, input.ActorId, out var replayStatus);
        if (replayStatus == "conflict")
            return Fail("conflict", "requestId reused with different intent");
        if (prior is not null)
        {
            if (prior.TryGetPropertyValue("stateDigest", out _)
                && (prior["events"] is not JsonArray priorEvents || prior["rolls"] is not JsonArray priorRolls
                    || SimCore.ReceiptDigestJson(prior) != (prior["digest"] is JsonValue dv && dv.TryGetValue<string>(out var ds) ? ds : null)))
            {
                return Fail("conflict", "Invalid simulation receipt");
            }
            return new AdvanceSimResult
            {
                Ok = true,
                Sim = CloneObj(sim),
                State = CloneObj(inputState),
                Receipt = CloneObj(prior),
                Receipts = new List<JsonObject> { CloneObj(prior) },
                Events = prior["events"] is JsonArray pe ? Clone(pe) : new JsonArray(),
                Rolls = prior["rolls"] is JsonArray pr ? Clone(pr) : new JsonArray(),
                Replayed = true,
                Capped = false,
            };
        }

        var simRevision = GetNum(sim, "revision");
        if (input.ExpectedHead is not null && sim.TryGetPropertyValue("head", out var simHeadNode))
        {
            var simHead = simHeadNode is JsonValue hv && hv.TryGetValue<string>(out var hs) ? hs : null;
            if (input.ExpectedHead != simHead)
                return Fail("stale_head", "quote head is stale", simRevision);
        }
        if (input.ExpectedRevision is not double expectedRevision || !double.IsFinite(expectedRevision) || expectedRevision != simRevision)
            return Fail("stale_revision", null, simRevision);

        var requestedMinutes = JsRound(input.Minutes);
        var sim2 = options.Sim2;
        if (sim2 && (!IsSafeInteger(input.Minutes) || !IsSafeInteger(GetNum(sim, "appliedMinute") + requestedMinutes)
            || (input.Legs is not null && input.Legs.Count > 0
                && (input.Legs.Any(leg => string.IsNullOrEmpty(leg.Key) || !IsSafeInteger(leg.Minutes) || leg.Minutes < 0)
                    || input.Legs.Sum(leg => leg.Minutes) != requestedMinutes))))
        {
            return Fail("bad_proposal", "Travel legs must sum to the requested whole minutes");
        }
        var maxCatchup = options.MaxCatchupMinutes ?? SimCore.MaxCatchupMinutes;
        if (requestedMinutes > maxCatchup)
            return Fail("catchup_capped", $"minutes {JsNum(requestedMinutes)} exceeds {JsNum(maxCatchup)}", suggestedMinutes: maxCatchup);

        var fromMinute = GetNum(sim, "appliedMinute");
        var toMinute = fromMinute + requestedMinutes;
        var serial = GetNum(sim, "serial") + 1;
        var sourceRef = new JsonObject { ["owner"] = "F1", ["revision"] = simRevision + 1 };
        var sourceRefTyped = new EngineSourceRef { Owner = "F1", Revision = simRevision + 1 };
        if (!string.IsNullOrEmpty(input.TurnKey))
        {
            sourceRef["turnKey"] = input.TurnKey;
            sourceRefTyped.TurnKey = input.TurnKey;
            if (input.TurnKey!.Contains(':'))
            {
                var cut = input.TurnKey.LastIndexOf(':');
                var messageId = input.TurnKey[..cut];
                var tail = JsJson.ParseJsNumber(input.TurnKey[(cut + 1)..]);
                var swipe = double.IsFinite(tail) && tail != 0 ? tail : 0;
                sourceRef["anchor"] = new JsonObject { ["messageId"] = messageId, ["swipeIndex"] = swipe };
                sourceRefTyped.Anchor = new SimAnchor(messageId, swipe);
            }
        }
        var seed = GetNum(sim, "seed");
        var events = new JsonArray();
        var rolls = new JsonArray();
        var refusals = new List<ProposalRefusal>();
        double proposalSerial = 0;

        void RunProposal(Proposal proposal, double atMinute)
        {
            if (options.ResolveProposal is null) return;
            var ctx = new ProposalContext(requestId, input.Cause, seed, serial, sourceRefTyped, input.TurnKey, ++proposalSerial, atMinute);
            var resolution = options.ResolveProposal(proposal, state, ctx);
            if (!resolution.Ok)
            {
                refusals.Add(new ProposalRefusal(proposal.Id, proposal.Owner, resolution.Code ?? ""));
                return;
            }
            if (resolution.State is not null) Assign(state, resolution.State);
            foreach (var raw in resolution.Events ?? Array.Empty<RawEngineEvent>())
            {
                var made = MakeEvent(raw, serial, events.Count, sourceRef, atMinute);
                var madeAt = GetNum(made, "atMinute");
                if (madeAt > atMinute) made["atMinute"] = atMinute;
                events.Add(made);
            }
            if (resolution.Rolls is not null)
                foreach (var roll in resolution.Rolls) rolls.Add(Clone(roll));
        }

        bool IsAfter(Proposal p) => p.Payload is not null && p.Payload["phase"] is JsonValue pv && pv.TryGetValue<string>(out var s) && s == "after";

        var proposals = input.Proposals ?? Array.Empty<Proposal>();
        var immediate = proposals.Where(p => !IsAfter(p))
            .OrderBy(p => p.Owner, StringComparer.InvariantCulture)
            .ThenBy(p => p.TagIndex ?? 0)
            .ThenBy(p => p.Id, StringComparer.InvariantCulture)
            .ToList();
        foreach (var proposal in immediate) RunProposal(proposal, fromMinute);

        var orderedProviders = providers.OrderBy(p => p.Order).ThenBy(p => p.Id, StringComparer.InvariantCulture).ToList();
        var maxSteps = Math.Max(1, options.TickBudget ?? options.MaxBoundarySteps ?? (sim2 ? SimCore.MaxSim2TickBudget : SimCore.MaxBoundarySteps));
        var lastTick = new Dictionary<string, double>(StringComparer.Ordinal);
        var cursor = fromMinute;
        var completedGroup = false;
        double steps = 0;
        var capped = false;

        double? NextFor(ITickProvider provider)
        {
            double? last = lastTick.TryGetValue(provider.Id, out var lastValue) ? lastValue : null;
            var lower = last ?? fromMinute;
            var candidate = provider.NextBoundary(state, lower, toMinute);
            if (candidate is null || !double.IsFinite(candidate.Value)) return null;
            var due = JsRound(candidate.Value);
            if (due < lower || (!sim2 && last is not null && due == last.Value) || due > toMinute) return null;
            var effective = Math.Max(due, cursor + (completedGroup ? 1 : 0));
            return effective <= toMinute ? effective : null;
        }

        AdvanceSimResult OverBudget(double minute) => Fail(
            "catchup_capped",
            $"tick budget {JsNum(maxSteps)} would be exceeded at minute {JsNum(minute)} (requested {JsNum(toMinute)})",
            simRevision,
            Math.Max(0, minute - fromMinute - 1));

        while (cursor < toMinute)
        {
            double? bestMinute = null;
            var dueProviders = new List<ITickProvider>();
            foreach (var provider in orderedProviders)
            {
                var minute = NextFor(provider);
                if (minute is null) continue;
                if (bestMinute is null || minute.Value < bestMinute.Value)
                {
                    bestMinute = minute;
                    dueProviders.Clear();
                }
                if (minute == bestMinute) dueProviders.Add(provider);
            }
            if (bestMinute is null) break;
            if (steps + dueProviders.Count > maxSteps)
            {
                capped = true;
                if (sim2) return OverBudget(bestMinute.Value);
                events.Add(new JsonObject
                {
                    ["eventId"] = $"ev:{JsNum(serial)}:F1:sim.catchup_capped:{events.Count}",
                    ["kind"] = "sim.catchup_capped",
                    ["owner"] = "F1",
                    ["sourceRef"] = CloneObj(sourceRef),
                    ["atMinute"] = cursor,
                    ["data"] = new JsonObject
                    {
                        ["fromMinute"] = cursor,
                        ["requestedToMinute"] = toMinute,
                        ["refusedAtMinute"] = bestMinute.Value,
                        ["steps"] = maxSteps,
                    },
                });
                break;
            }
            foreach (var provider in sim2 ? orderedProviders : dueProviders)
            {
                if (sim2 && NextFor(provider) != bestMinute) continue;
                if (steps >= maxSteps) return OverBudget(bestMinute.Value);
                steps += 1;
                var ctx = new TickContext(requestId, input.Cause, seed, serial, sourceRefTyped, input.TurnKey, bestMinute.Value);
                var result = provider.Tick(state, bestMinute.Value, ctx);
                if (result.State is not null) Assign(state, result.State);
                foreach (var raw in result.Events ?? Array.Empty<RawEngineEvent>())
                {
                    var made = MakeEvent(raw, serial, events.Count, sourceRef, bestMinute.Value);
                    if (GetNum(made, "atMinute") > bestMinute.Value) made["atMinute"] = bestMinute.Value;
                    events.Add(made);
                }
                if (result.Rolls is not null)
                    foreach (var roll in result.Rolls) rolls.Add(Clone(roll));
                if (sim2)
                {
                    var following = provider.NextBoundary(state, bestMinute.Value, toMinute);
                    if (following is not null && JsRound(following.Value) <= bestMinute.Value)
                        return Fail("bad_proposal", $"{provider.Id} did not advance past {JsNum(bestMinute.Value)}");
                }
                lastTick[provider.Id] = bestMinute.Value;
            }
            cursor = bestMinute.Value;
            completedGroup = true;
        }
        var appliedMinute = capped ? cursor : toMinute;

        var after = proposals.Where(IsAfter)
            .OrderBy(p => p.Owner, StringComparer.InvariantCulture)
            .ThenBy(p => p.TagIndex ?? 0)
            .ThenBy(p => p.Id, StringComparer.InvariantCulture)
            .ToList();
        foreach (var proposal in after) RunProposal(proposal, appliedMinute);

        // Commit
        sim["serial"] = serial;
        sim["revision"] = simRevision + 1;
        sim["appliedMinute"] = appliedMinute;
        var parentReceiptId = $"rc:F1:{JsNum(serial)}";
        var childReceipts = new JsonArray();
        var legs = input.Legs ?? Array.Empty<AdvanceLeg>();
        for (var index = 0; index < legs.Count; index++)
        {
            var leg = legs[index];
            childReceipts.Add(new JsonObject
            {
                ["receiptId"] = $"{parentReceiptId}:leg:{index}:{leg.Key}",
                ["key"] = leg.Key,
                ["minutes"] = Math.Max(0, JsRound(leg.Minutes)),
                ["parentReceiptId"] = parentReceiptId,
            });
        }
        var baseReceipt = new JsonObject
        {
            ["receiptId"] = parentReceiptId,
            ["owner"] = "F1",
            ["requestId"] = requestId,
            ["intentHash"] = intentHash,
            ["actionKey"] = input.ActionKey,
            ["serial"] = serial,
            ["stateRevision"] = simRevision + 1,
            ["accepted"] = true,
            ["cause"] = input.Cause,
            ["fromMinute"] = fromMinute,
            ["toMinute"] = appliedMinute,
            ["appliedMinute"] = appliedMinute,
            ["events"] = SimCore.PlayerClockEventsJson(events),
            ["rolls"] = Clone(rolls),
        };
        if (sim2)
        {
            baseReceipt["stateDigest"] = SimCore.SimStateDigest(state);
            if (sim.TryGetPropertyValue("seedVersion", out var seedVersionNode) && seedVersionNode is not null
                && seedVersionNode is JsonValue svv && svv.TryGetValue<double>(out var seedVersionValue))
                baseReceipt["seedVersion"] = seedVersionValue;
            else
                baseReceipt["seedVersion"] = 2;
            if (sim["rulesVersion"] is JsonValue rv && rv.TryGetValue<string>(out var rulesVersion) && rulesVersion.Length > 0)
                baseReceipt["rulesVersion"] = rulesVersion;
            if (sim["packDigest"] is JsonValue pv && pv.TryGetValue<string>(out var packDigest) && packDigest.Length > 0)
                baseReceipt["packDigest"] = packDigest;
        }
        if (childReceipts.Count > 0) baseReceipt["children"] = childReceipts;
        var receipt = CloneObj(baseReceipt);
        receipt["digest"] = SimCore.ReceiptDigestJson(baseReceipt);

        var recentRequests = new JsonArray();
        var keptRequests = new List<JsonObject>();
        if (sim["recentRequests"] is JsonArray existingRequests)
        {
            foreach (var item in existingRequests)
            {
                if (item is not JsonObject r) continue;
                if (r["requestId"] is JsonValue idv && idv.TryGetValue<string>(out var existingId) && existingId == requestId) continue;
                keptRequests.Add(CloneObj(r));
            }
        }
        var newRequest = new JsonObject
        {
            ["requestId"] = requestId,
            ["intentHash"] = intentHash,
            ["receiptId"] = receipt["receiptId"]!.GetValue<string>(),
            ["serial"] = serial,
        };
        if (sim2) newRequest["expectedRevision"] = input.ExpectedRevision ?? 0;
        if (!string.IsNullOrEmpty(input.TurnKey)) newRequest["turnKey"] = input.TurnKey;
        if (!string.IsNullOrEmpty(input.ActorId)) newRequest["actorId"] = input.ActorId;
        if (sim.TryGetPropertyValue("branchLife", out var blNode)) newRequest["branchLife"] = Clone(blNode);
        keptRequests.Add(newRequest);
        var trimmedReq = keptRequests.Count > SimCore.MaxRecentRequests ? keptRequests.Skip(keptRequests.Count - SimCore.MaxRecentRequests).ToList() : keptRequests;
        foreach (var r in trimmedReq) recentRequests.Add(r);
        sim["recentRequests"] = recentRequests;

        var recentReceiptsList = new List<JsonObject>();
        if (sim["recentReceipts"] is JsonArray existingReceipts)
        {
            foreach (var item in existingReceipts)
                if (item is JsonObject r) recentReceiptsList.Add(CloneObj(r));
        }
        recentReceiptsList.Add(CloneObj(receipt));
        var trimmedReceipts = recentReceiptsList.Count > SimCore.MaxRecentRequests
            ? recentReceiptsList.Skip(recentReceiptsList.Count - SimCore.MaxRecentRequests).ToList()
            : recentReceiptsList;
        var recentReceipts = new JsonArray();
        foreach (var r in trimmedReceipts) recentReceipts.Add(r);
        sim["recentReceipts"] = recentReceipts;
        sim["lastReceipt"] = CloneObj(receipt);
        state["sim"] = sim;

        return new AdvanceSimResult
        {
            Ok = true,
            Sim = sim,
            State = state,
            Receipt = receipt,
            Receipts = new List<JsonObject> { CloneObj(receipt) },
            Events = Clone(events) ?? new JsonArray(),
            Rolls = Clone(rolls) ?? new JsonArray(),
            Replayed = false,
            Capped = capped,
            Refusals = refusals,
        };
    }
}
