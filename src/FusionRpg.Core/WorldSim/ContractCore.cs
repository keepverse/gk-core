using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using FusionRpg.Core.Hashing;

namespace FusionRpg.Core.WorldSim;

public sealed record ContractOfferResult(
    bool Ok,
    JsonObject? State = null,
    JsonObject? Contract = null,
    JsonObject? Event = null,
    string? Reason = null);

public sealed record ContractChangeResult(
    JsonObject State,
    bool Changed,
    JsonObject? Contract = null,
    JsonObject? Event = null,
    string? Reason = null);

public sealed record ContractEvidenceAddResult(JsonObject State, JsonArray Added);

public sealed record SettleContractsResult(JsonObject State, JsonArray Events, JsonArray Rewards, JsonArray EvidenceUsed);

/// <summary>
/// A3 contracts core from snapshot <c>shared/features/ext/economy.ts</c> lines 464–1066
/// (W8 T8.4-3b): state normalize, machine evidence from resolved tags/action receipts,
/// fail/remap/offer/accept/cancel/add/settle, prompt text. Prose is never evidence;
/// raw JSON state preserves contract key order. Golden vectors from snapshot TS.
/// </summary>
public static class ContractCore
{
    const double ContractsPromptMax = EconomyMarketCore.ContractsPromptMax;

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static JsonObject CloneObj(JsonObject obj) => (JsonObject)JsonNode.Parse(obj.ToJsonString())!;
    static JsonArray CloneArr(JsonArray arr) => (JsonArray)JsonNode.Parse(arr.ToJsonString())!;
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
    static string NumText(double value) => JsJson.NumberToString(value);

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue<double>(out var d)) { value = d; return true; }
        if (v.TryGetValue<long>(out var l)) { value = l; return true; }
        if (v.TryGetValue<int>(out var i)) { value = i; return true; }
        return false;
    }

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

    static double JsRound(double value) => Math.Floor(value + 0.5);

    static double ToNumber(JsonNode? node)
    {
        if (node is null) return double.NaN;
        if (node is JsonValue v)
        {
            if (v.TryGetValue<double>(out var d)) return d;
            if (v.TryGetValue<long>(out var l)) return l;
            if (v.TryGetValue<int>(out var i)) return i;
            if (v.TryGetValue<bool>(out var b)) return b ? 1 : 0;
            if (v.TryGetValue<string>(out var s))
            {
                if (s.Trim().Length == 0) return 0;
                return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN;
            }
        }
        if (node is JsonArray arr && arr.Count == 0) return 0;
        return double.NaN;
    }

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

    static void CopyProperty(JsonObject target, string key, JsonNode? value)
    {
        if (value is not null) target[key] = Clone(value);
        else if (target.ContainsKey(key)) target[key] = null;
        else target[key] = null;
    }

    public static JsonObject EmptyEconomyState() => new()
    {
        ["version"] = 1,
        ["accounts"] = new JsonArray(),
        ["haggles"] = new JsonObject(),
    };

    public static JsonObject EmptyContractsState() => new()
    {
        ["version"] = 1,
        ["contracts"] = new JsonArray(),
    };

    public static JsonObject NormalizeEconomyState(JsonNode? raw)
    {
        if (raw is not JsonObject source) return EmptyEconomyState();
        var output = new JsonObject { ["version"] = 1 };
        if (source["transfers"] is JsonArray transfers) output["transfers"] = CloneArr(transfers);
        if (source["cargoDeclines"] is JsonArray declines) output["cargoDeclines"] = CloneArr(declines);
        output["accounts"] = source["accounts"] is JsonArray accounts ? CloneArr(accounts) : new JsonArray();
        output["haggles"] = source["haggles"] is JsonObject haggles ? CloneObj(haggles) : new JsonObject();
        if (source["conditions"] is JsonArray conditions) output["conditions"] = CloneArr(conditions);
        if (source["lastTickMinute"] is not null && TryNumber(source["lastTickMinute"], out var lastTick))
            output["lastTickMinute"] = lastTick;
        if (source["trades"] is JsonObject trades) output["trades"] = CloneObj(trades);
        return output;
    }

    public static JsonObject NormalizeContractsState(JsonNode? raw)
    {
        if (raw is not JsonObject source) return EmptyContractsState();
        var contracts = new JsonArray();
        if (source["contracts"] is JsonArray available)
            foreach (var item in available)
                if (item is JsonObject contract && Str(contract["id"]) is not null) contracts.Add(CloneObj(contract));
        return new JsonObject { ["version"] = 1, ["contracts"] = contracts };
    }

    public static bool ContractIsOpen(JsonObject contract)
    {
        var status = Str(contract["status"]);
        return status is "offer" or "active";
    }

    static bool IncludeAtMinute(JsonObject anchor) => anchor.ContainsKey("atMinute");

    public static JsonArray EvidenceFromResolvedTags(JsonArray tags, JsonObject anchor)
    {
        var evidence = new JsonArray();
        var messageId = Str(anchor["messageId"]) ?? "";
        var swipeIndex = anchor["swipeIndex"] is not null && TryNumber(anchor["swipeIndex"], out var sw) ? sw : 0;
        var turn = anchor["turn"] is not null && Truthy(anchor["turn"]) ? Str(anchor["turn"]) : null;
        var hasAtMinute = IncludeAtMinute(anchor);
        for (var index = 0; index < tags.Count; index++)
        {
            if (tags[index] is not JsonObject tag) continue;
            if (!Truthy(tag["ok"])) continue;
            var action = Str(tag["action"]);
            if (action is not ("give" or "add" or "use" or "remove")) continue;
            var entry = new JsonObject
            {
                ["receiptId"] = $"tag:{messageId}:{NumText(swipeIndex)}:{index}",
                ["messageId"] = messageId,
                ["swipeIndex"] = swipeIndex,
            };
            if (turn is not null) entry["turn"] = turn;
            entry["tag"] = action;
            if (tag.ContainsKey("item")) entry["item"] = tag["item"] is null ? null : Clone(tag["item"]);
            var countRaw = tag.ContainsKey("count") ? tag["count"] : null;
            var count = CountOrOne(countRaw);
            entry["count"] = count;
            var whoRaw = tag["who"];
            if (whoRaw is not null && Truthy(whoRaw) && action != "add")
                entry["sender"] = Clone(whoRaw);
            var toRaw = tag["to"];
            if (toRaw is not null && Truthy(toRaw))
                entry["recipient"] = Clone(toRaw);
            else if (action == "add" && whoRaw is not null && Truthy(whoRaw))
                entry["recipient"] = Clone(whoRaw);
            if (hasAtMinute) entry["atMinute"] = anchor["atMinute"] is null ? null : Clone(anchor["atMinute"]);
            evidence.Add(entry);
        }
        return evidence;
    }

    static double CountOrOne(JsonNode? count)
    {
        if (count is null) return 1;
        if (!Truthy(count)) return 1;
        return TryNumber(count, out var value) ? Math.Max(1, value) : 1;
    }

    public static JsonArray EvidenceFromActionReceipt(JsonNode? raw, JsonObject? anchor = null)
    {
        if (raw is not JsonObject receipt) return new JsonArray();
        var outcomeCode = Str(receipt["outcomeCode"]);
        var outcomeText = Str(receipt["outcome"]);
        var outcome = outcomeCode is not null ? outcomeCode : outcomeText ?? "success";
        if (outcome is "failure" or "critical_failure" or "refused") return new JsonArray();
        if (receipt["paid"] is JsonValue pv && pv.TryGetValue<bool>(out bool paid) && !paid) return new JsonArray();
        string receiptId = "";
        var rid = Str(receipt["receiptId"]);
        var f1id = Str(receipt["f1ReceiptId"]);
        var token = Str(receipt["token"]);
        var quoteHash = Str(receipt["quoteHash"]);
        if (rid is not null && rid.Trim().Length > 0) receiptId = rid.Trim();
        else if (f1id is not null && f1id.Trim().Length > 0) receiptId = f1id.Trim();
        else if (token is not null && token.Trim().Length > 0) receiptId = "a1:" + token.Trim();
        else if (quoteHash is not null && quoteHash.Trim().Length > 0) receiptId = "a1:" + quoteHash.Trim();
        if (receiptId.Length == 0) return new JsonArray();
        var action = receipt["action"] as JsonObject ?? new JsonObject();
        string? messageId = anchor is null ? null : Str(anchor["messageId"]);
        double swipeIndex = 0;
        if (anchor is not null && anchor["swipeIndex"] is not null && TryNumber(anchor["swipeIndex"], out var anchorSwipe))
            swipeIndex = Math.Max(0, Math.Truncate(anchorSwipe));
        string? turn = Str(receipt["turn"]);
        if (string.IsNullOrEmpty(messageId) && !string.IsNullOrEmpty(turn))
        {
            var at = turn!.LastIndexOf(':');
            if (at > 0)
            {
                var parsedSwipe = ToNumber(JsonValue.Create(turn[(at + 1)..]));
                messageId = turn[..at];
                if (double.IsFinite(parsedSwipe) && parsedSwipe >= 0) swipeIndex = Math.Truncate(parsedSwipe);
            }
            else
            {
                messageId = turn;
            }
        }
        else if (string.IsNullOrEmpty(messageId) && receipt.ContainsKey("messageId"))
        {
            var receiptMessage = Str(receipt["messageId"]);
            if (!string.IsNullOrEmpty(receiptMessage)) messageId = receiptMessage;
        }
        if (string.IsNullOrEmpty(turn) && !string.IsNullOrEmpty(messageId))
            turn = $"{messageId}:{NumText(swipeIndex)}";
        var actionIdStr = Str(action["id"]);
        var actionId = actionIdStr ?? Str(receipt["actionId"]);
        var actionLabel = Str(action["label"]) ?? Str(receipt["actionLabel"]);
        var targetIds = new List<string>();
        if (receipt["targetIds"] is JsonArray targetArray)
            foreach (var item in targetArray)
                if (item is JsonValue tv && tv.TryGetValue<string>(out var target)) targetIds.Add(target);
        var parts = new List<string>();
        if (!string.IsNullOrEmpty(actionLabel)) parts.Add(actionLabel!);
        parts.AddRange(targetIds.Where(t => t.Length > 0));
        var label = string.Join(" ", parts);
        if (label.Length > 160) label = label.Substring(0, 160);
        double? atMinute = null;
        if (action["atMinute"] is not null && TryNumber(action["atMinute"], out var actionMinute) && double.IsFinite(actionMinute))
            atMinute = Math.Truncate(actionMinute);
        var countValue = 1.0;
        if (action.ContainsKey("count"))
        {
            var numeric = ToNumber(action["count"]);
            if (double.IsFinite(numeric)) countValue = Math.Max(1, Math.Truncate(numeric));
        }
        var entry = new JsonObject
        {
            ["receiptId"] = receiptId,
        };
        if (!string.IsNullOrEmpty(messageId)) entry["messageId"] = messageId;
        entry["swipeIndex"] = swipeIndex;
        if (!string.IsNullOrEmpty(turn)) entry["turn"] = turn;
        entry["tag"] = "action";
        if (!string.IsNullOrEmpty(label)) entry["item"] = label;
        if (!string.IsNullOrEmpty(actionId)) entry["itemId"] = actionId;
        entry["count"] = countValue;
        if (atMinute.HasValue) entry["atMinute"] = atMinute.Value;
        return new JsonArray(entry);
    }

    public static ContractChangeResult FailContract(JsonObject state, string id, JsonObject input)
    {
        var receiptText = (Str(input["receiptId"]) ?? "").Trim();
        if (receiptText.Length == 0)
            return new ContractChangeResult(CloneObj(state), false, Reason: "missing-receipt");
        var changed = false;
        JsonObject? contract = null;
        JsonObject? eventObj = null;
        var contracts = new JsonArray();
        var source = state["contracts"] as JsonArray ?? new JsonArray();
        var hasAtMinute = input.ContainsKey("atMinute");
        var reasonText = input["reason"] is not null && Truthy(input["reason"]) ? Str(input["reason"]) : null;
        foreach (var item in source)
        {
            if (item is not JsonObject entry) continue;
            if (Str(entry["id"]) != id || Str(entry["status"]) != "active")
            {
                contracts.Add(CloneObj(entry));
                continue;
            }
            changed = true;
            var evidence = entry["evidence"] as JsonArray ?? new JsonArray();
            var already = evidence.Any(e => e is JsonObject ev && Str(ev["receiptId"]) == receiptText);
            var newEvidence = new JsonArray();
            if (already)
            {
                newEvidence = CloneArr(evidence);
            }
            else
            {
                newEvidence = CloneArr(evidence);
                var added = new JsonObject { ["receiptId"] = receiptText, ["tag"] = "fail" };
                if (hasAtMinute) added["atMinute"] = input["atMinute"] is null ? null : Clone(input["atMinute"]);
                newEvidence.Add(added);
            }
            contract = CloneObj(entry);
            contract["status"] = "failed";
            contract["evidence"] = newEvidence;
            var data = new JsonObject { ["contractId"] = entry["id"] is null ? null : Clone(entry["id"]) };
            if (reasonText is not null) data["reason"] = reasonText;
            data["receiptId"] = receiptText;
            eventObj = new JsonObject { ["kind"] = "contract.failed", ["owner"] = "A3" };
            if (hasAtMinute) eventObj["atMinute"] = input["atMinute"] is null ? null : Clone(input["atMinute"]);
            eventObj["data"] = data;
            contracts.Add(CloneObj(contract));
        }
        if (!changed)
        {
            var exists = source.Any(e => e is JsonObject entry && Str(entry["id"]) == id);
            return new ContractChangeResult(CloneObj(state), false, Reason: exists ? "not-active" : "unknown-contract");
        }
        return new ContractChangeResult(new JsonObject { ["version"] = 1, ["contracts"] = contracts }, true, contract, eventObj);
    }

    public static JsonObject RemapContractsForBranch(JsonNode? raw, JsonObject maps)
    {
        var state = NormalizeContractsState(raw);
        var changed = false;
        var messageIdMap = maps["messageIdMap"] as JsonObject ?? new JsonObject();
        var swipeIndexMap = maps["swipeIndexMap"] as JsonObject;
        var hasMap = messageIdMap.Count > 0;
        (string? MessageId, double SwipeIndex, bool Keep) RemapAnchor(string messageId, double swipeIndex)
        {
            if (!hasMap) return (messageId, swipeIndex, true);
            var nextNode = messageIdMap.TryGetPropertyValue(messageId, out var mapped) ? mapped : null;
            var nextText = Str(nextNode);
            if (string.IsNullOrEmpty(nextText)) return (null, 0, false);
            var key = $"{messageId}:{NumText(swipeIndex)}";
            double resolvedSwipe = swipeIndex;
            if (swipeIndexMap is not null && swipeIndexMap.TryGetPropertyValue(key, out var mappedSwipe)
                && mappedSwipe is not null && TryNumber(mappedSwipe, out var ms))
                resolvedSwipe = ms;
            changed = true;
            return (nextText, resolvedSwipe, true);
        }
        var contracts = new JsonArray();
        foreach (var item in state["contracts"] as JsonArray ?? new JsonArray())
        {
            var contract = (JsonObject)item!;
            var next = CloneObj(contract);
            var sourceRef = contract["sourceRef"] as JsonObject;
            if (sourceRef is not null && !string.IsNullOrEmpty(Str(sourceRef["messageId"])))
            {
                var origMessage = Str(sourceRef["messageId"])!;
                var origSwipe = sourceRef["swipeIndex"] is not null && TryNumber(sourceRef["swipeIndex"], out var sw) ? sw : 0;
                var mapped = RemapAnchor(origMessage, origSwipe);
                if (!mapped.Keep)
                {
                    changed = true;
                    continue;
                }
                if (mapped.MessageId != origMessage || mapped.SwipeIndex != origSwipe)
                {
                    next["sourceRef"] = new JsonObject
                    {
                        ["messageId"] = mapped.MessageId,
                        ["swipeIndex"] = mapped.SwipeIndex,
                    };
                }
            }
            var evidenceSource = next["evidence"] as JsonArray ?? new JsonArray();
            var evidence = new JsonArray();
            var evidenceChanged = false;
            foreach (var entry in evidenceSource)
            {
                if (entry is not JsonObject ev)
                {
                    evidence.Add(entry is null ? null : Clone(entry));
                    continue;
                }
                var itemMessage = Str(ev["messageId"]);
                if (!string.IsNullOrEmpty(itemMessage))
                {
                    var itemSwipe = ev["swipeIndex"] is not null && TryNumber(ev["swipeIndex"], out var es) ? es : 0;
                    var mapped = RemapAnchor(itemMessage!, itemSwipe);
                    if (!mapped.Keep)
                    {
                        changed = true;
                        evidenceChanged = true;
                        continue;
                    }
                    if (mapped.MessageId != itemMessage || mapped.SwipeIndex != itemSwipe)
                    {
                        var updated = CloneObj(ev);
                        updated["messageId"] = mapped.MessageId;
                        updated["swipeIndex"] = mapped.SwipeIndex;
                        evidence.Add(updated);
                        changed = true;
                        evidenceChanged = true;
                    }
                    else
                    {
                        evidence.Add(CloneObj(ev));
                    }
                }
                else
                {
                    evidence.Add(CloneObj(ev));
                }
            }
            if (evidenceChanged || evidence.Count != evidenceSource.Count)
                next["evidence"] = evidence;
            contracts.Add(next);
        }
        return changed ? new JsonObject { ["version"] = 1, ["contracts"] = contracts } : state;
    }

    static bool IsValidContractId(string? id)
    {
        if (string.IsNullOrEmpty(id) || id.Length > 64) return false;
        if (!((id[0] >= 'a' && id[0] <= 'z') || (id[0] >= '0' && id[0] <= '9'))) return false;
        foreach (var ch in id.Skip(1))
            if (!((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9') || ch == '_' || ch == '-')) return false;
        return true;
    }

    static bool IsInteger(double value) => double.IsFinite(value) && Math.Truncate(value) == value;

    public static ContractOfferResult OfferContract(JsonObject state, JsonObject input)
    {
        var id = Str(input["id"]);
        if (!IsValidContractId(id)) return new ContractOfferResult(false, Reason: "invalid-id");
        var contracts = state["contracts"] as JsonArray ?? new JsonArray();
        if (contracts.Any(e => e is JsonObject entry && Str(entry["id"]) == id))
            return new ContractOfferResult(false, Reason: "duplicate-id");
        if (!TryNumber(input["rewardMinor"], out var rewardMinor) || !IsInteger(rewardMinor) || rewardMinor < 0)
            return new ContractOfferResult(false, Reason: "invalid-reward");
        if (!TryNumber(input["dueDay"], out var dueDay) || !IsInteger(dueDay) || dueDay < 0)
            return new ContractOfferResult(false, Reason: "invalid-due-day");
        var contract = new JsonObject { ["id"] = id };
        if (input["title"] is not null && Truthy(input["title"])) contract["title"] = Clone(input["title"]);
        var giver = Str(input["giverId"]);
        var taker = Str(input["takerId"]);
        contract["giverId"] = !string.IsNullOrEmpty(giver) ? giver : "npc:unknown";
        contract["takerId"] = !string.IsNullOrEmpty(taker) ? taker : "party";
        contract["kind"] = input.ContainsKey("kind") && input["kind"] is not null ? Clone(input["kind"]) : "delivery";
        if (input["itemId"] is not null && Truthy(input["itemId"])) contract["itemId"] = Clone(input["itemId"]);
        if (input["itemName"] is not null && Truthy(input["itemName"])) contract["itemName"] = Clone(input["itemName"]);
        if (input.ContainsKey("count"))
        {
            var countValue = input["count"] is null ? 0 : ToNumber(input["count"]);
            contract["count"] = Math.Max(1, JsRound(countValue));
        }
        if (input["fromPlaceId"] is not null && Truthy(input["fromPlaceId"])) contract["fromPlaceId"] = Clone(input["fromPlaceId"]);
        if (input["toPlaceId"] is not null && Truthy(input["toPlaceId"])) contract["toPlaceId"] = Clone(input["toPlaceId"]);
        contract["rewardMinor"] = rewardMinor;
        if (input["currency"] is not null && Truthy(input["currency"])) contract["currency"] = Clone(input["currency"]);
        contract["dueDay"] = dueDay;
        contract["status"] = "offer";
        if (input["obligationId"] is not null && Truthy(input["obligationId"])) contract["obligationId"] = Clone(input["obligationId"]);
        contract["evidence"] = new JsonArray();
        if (input["sourceRef"] is not null && Truthy(input["sourceRef"])) contract["sourceRef"] = Clone(input["sourceRef"]);
        if (input.ContainsKey("atMinute")) contract["createdAtMinute"] = input["atMinute"] is null ? null : Clone(input["atMinute"]);
        var newContracts = CloneArr(contracts);
        newContracts.Add(CloneObj(contract));
        var eventObj = new JsonObject
        {
            ["kind"] = "contract.offered",
            ["owner"] = "A3",
            ["data"] = new JsonObject
            {
                ["contractId"] = id,
                ["dueDay"] = dueDay,
                ["rewardMinor"] = rewardMinor,
            },
        };
        return new ContractOfferResult(true, new JsonObject { ["version"] = 1, ["contracts"] = newContracts }, contract, eventObj);
    }

    public static ContractChangeResult AcceptContract(JsonObject state, string id, string? obligationId = null)
    {
        var changed = false;
        JsonObject? target = null;
        var contracts = new JsonArray();
        foreach (var item in state["contracts"] as JsonArray ?? new JsonArray())
        {
            var contract = (JsonObject)item!;
            if (Str(contract["id"]) != id || Str(contract["status"]) != "offer")
            {
                contracts.Add(CloneObj(contract));
                continue;
            }
            changed = true;
            target = CloneObj(contract);
            target["status"] = "active";
            if (!string.IsNullOrEmpty(obligationId)) target["obligationId"] = obligationId;
            contracts.Add(CloneObj(target));
        }
        if (!changed) return new ContractChangeResult(CloneObj(state), false);
        var eventObj = new JsonObject
        {
            ["kind"] = "contract.accepted",
            ["owner"] = "A3",
        };
        var data = new JsonObject { ["contractId"] = target!["id"] is null ? null : Clone(target["id"]) };
        if (target["obligationId"] is not null && Truthy(target["obligationId"]))
            data["obligationId"] = Clone(target["obligationId"]);
        eventObj["data"] = data;
        return new ContractChangeResult(new JsonObject { ["version"] = 1, ["contracts"] = contracts }, true, target, eventObj);
    }

    public static ContractChangeResult CancelContract(JsonObject state, string id)
    {
        var changed = false;
        JsonObject? target = null;
        var contracts = new JsonArray();
        foreach (var item in state["contracts"] as JsonArray ?? new JsonArray())
        {
            var contract = (JsonObject)item!;
            if (Str(contract["id"]) != id || !ContractIsOpen(contract))
            {
                contracts.Add(CloneObj(contract));
                continue;
            }
            changed = true;
            target = CloneObj(contract);
            target["status"] = "cancelled";
            contracts.Add(CloneObj(target));
        }
        if (!changed) return new ContractChangeResult(CloneObj(state), false);
        var eventObj = new JsonObject
        {
            ["kind"] = "contract.cancelled",
            ["owner"] = "A3",
            ["data"] = new JsonObject { ["contractId"] = target!["id"] is null ? null : Clone(target["id"]) },
        };
        return new ContractChangeResult(new JsonObject { ["version"] = 1, ["contracts"] = contracts }, true, target, eventObj);
    }

    public static string EvidenceKey(JsonObject evidence)
    {
        var receipt = evidence["receiptId"] is not null && Truthy(evidence["receiptId"]) ? Str(evidence["receiptId"]) : null;
        if (!string.IsNullOrEmpty(receipt)) return receipt!;
        var messageId = Str(evidence["messageId"]) ?? "";
        var swipe = evidence["swipeIndex"] is null ? "0" : (TryNumber(evidence["swipeIndex"], out var sw) ? NumText(sw) : "null");
        var tag = Str(evidence["tag"]) ?? "";
        var item = Str(evidence["item"]) ?? "";
        return $"{messageId}:{swipe}:{tag}:{item}";
    }

    public static ContractEvidenceAddResult AddContractEvidence(JsonObject state, string id, JsonArray input)
    {
        var added = new JsonArray();
        var changed = false;
        var contracts = new JsonArray();
        foreach (var item in state["contracts"] as JsonArray ?? new JsonArray())
        {
            var contract = (JsonObject)item!;
            if (Str(contract["id"]) != id)
            {
                contracts.Add(CloneObj(contract));
                continue;
            }
            var existing = contract["evidence"] as JsonArray ?? new JsonArray();
            var seen = new HashSet<string>(existing.OfType<JsonObject>().Select(EvidenceKey), StringComparer.Ordinal);
            var fresh = new List<JsonObject>();
            foreach (var entry in input)
            {
                if (entry is not JsonObject evidence) continue;
                var receiptId = Str(evidence["receiptId"]);
                if (receiptId is null || receiptId.Trim().Length == 0) continue;
                var key = EvidenceKey(evidence);
                if (seen.Contains(key)) continue;
                seen.Add(key);
                fresh.Add(CloneObj(evidence));
            }
            if (fresh.Count == 0)
            {
                contracts.Add(CloneObj(contract));
                continue;
            }
            changed = true;
            foreach (var entry in fresh) added.Add(CloneObj(entry));
            var next = CloneObj(contract);
            var evidenceArray = CloneArr(existing);
            foreach (var entry in fresh) evidenceArray.Add(CloneObj(entry));
            next["evidence"] = evidenceArray;
            contracts.Add(next);
        }
        return new ContractEvidenceAddResult(
            changed ? new JsonObject { ["version"] = 1, ["contracts"] = contracts } : CloneObj(state), added);
    }

    static string FoldDiacritics(string value) =>
        new string(value.Normalize(NormalizationForm.FormD).Where(ch =>
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(ch);
            return cat is not (UnicodeCategory.NonSpacingMark or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark);
        }).ToArray()).Normalize(NormalizationForm.FormC);

    static string HolderKey(string? value)
    {
        var normalized = FoldDiacritics(value ?? "");
        normalized = normalized.Trim().ToLowerInvariant();
        if (normalized.StartsWith("npc:", StringComparison.Ordinal)) normalized = normalized.Substring(4);
        var collapsed = new StringBuilder();
        var inSpace = false;
        foreach (var ch in normalized)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!inSpace) { collapsed.Append(' '); inSpace = true; }
            }
            else { collapsed.Append(ch); inSpace = false; }
        }
        return collapsed.ToString();
    }

    static bool OptionEqual(JsonObject obj, string key, JsonNode? value)
    {
        var hasKey = obj.ContainsKey(key) && obj[key] is not null;
        if (!hasKey) return value is null;
        var raw = obj[key];
        if (value is null) return false;
        if (raw is JsonValue rv && value is JsonValue vv)
        {
            if (rv.TryGetValue<string>(out var rs) && vv.TryGetValue<string>(out var vs)) return rs == vs;
            if (TryNumber(raw, out var rn) && TryNumber(value, out var vn)) return rn == vn;
        }
        return false;
    }

    static bool HasDescriptor(JsonObject contract) =>
        (contract.ContainsKey("itemId") && contract["itemId"] is not null) || (contract.ContainsKey("itemName") && contract["itemName"] is not null);

    public static SettleContractsResult SettleContracts(JsonObject stateInput, JsonObject input)
    {
        var nowNumber = input.ContainsKey("nowDay") ? ToNumber(input["nowDay"]) : double.NaN;
        var nowDay = Math.Max(0, JsRound(double.IsNaN(nowNumber) || nowNumber == 0 ? 0 : nowNumber));
        var events = new JsonArray();
        var rewards = new JsonArray();
        var evidenceUsed = new JsonArray();
        var derived = new List<JsonObject>();
        if (input["evidence"] is JsonArray inputEvidence)
            foreach (var item in inputEvidence)
                if (item is JsonObject evidence) derived.Add(evidence);
        if (input.ContainsKey("resolvedTags") && input["resolvedTags"] is JsonArray resolvedTags
            && input.ContainsKey("anchor") && input["anchor"] is JsonObject anchorInput)
        {
            var anchor = new JsonObject();
            foreach (var pair in anchorInput)
                if (pair.Key != "atMinute") anchor[pair.Key] = pair.Value is null ? null : Clone(pair.Value);
            if (input.ContainsKey("atMinute")) anchor["atMinute"] = input["atMinute"] is null ? null : Clone(input["atMinute"]);
            foreach (var item in EvidenceFromResolvedTags(resolvedTags, anchor))
                if (item is JsonObject evidence) derived.Add(evidence);
        }
        var hasAtMinute = input.ContainsKey("atMinute");
        JsonNode? InputAtMinute() => input["atMinute"] is null ? null : Clone(input["atMinute"]);
        void AttachAtMinute(JsonObject target)
        {
            if (hasAtMinute) target["atMinute"] = InputAtMinute();
        }
        var contracts = new JsonArray();
        foreach (var item in stateInput["contracts"] as JsonArray ?? new JsonArray())
        {
            var contract = (JsonObject)item!;
            if (!ContractIsOpen(contract))
            {
                contracts.Add(CloneObj(contract));
                continue;
            }
            var next = CloneObj(contract);
            var nextEvidence = contract["evidence"] is JsonArray ev ? CloneArr(ev) : new JsonArray();
            next["evidence"] = nextEvidence;
            if (Str(next["status"]) == "active" && TryNumber(next["dueDay"], out var dueDay) && dueDay < nowDay)
            {
                var expired = CloneObj(next);
                expired["status"] = "expired";
                var expiredEvent = new JsonObject { ["kind"] = "contract.expired", ["owner"] = "A3" };
                AttachAtMinute(expiredEvent);
                expiredEvent["data"] = new JsonObject
                {
                    ["contractId"] = next["id"] is null ? null : Clone(next["id"]),
                    ["dueDay"] = next["dueDay"] is null ? null : Clone(next["dueDay"]),
                };
                events.Add(expiredEvent);
                contracts.Add(expired);
                continue;
            }
            if (Str(next["status"]) != "active")
            {
                contracts.Add(next);
                continue;
            }
            var kind = Str(next["kind"]);
            if (kind is not ("delivery" or "service" or "bounty"))
            {
                contracts.Add(next);
                continue;
            }
            var seen = new HashSet<string>(nextEvidence.OfType<JsonObject>().Select(EvidenceKey), StringComparer.Ordinal);
            var fresh = new List<JsonObject>();
            foreach (var derivedItem in derived)
            {
                var receipt = derivedItem["receiptId"] is not null && Truthy(derivedItem["receiptId"])
                    ? Str(derivedItem["receiptId"]) : null;
                if (string.IsNullOrEmpty(receipt)) continue;
                if (seen.Contains(EvidenceKey(derivedItem))) continue;
                var tag = Str(derivedItem["tag"]) ?? "";
                var matches = false;
                if (kind == "delivery")
                {
                    var itemMatches = (next.ContainsKey("itemId") && next["itemId"] is not null
                            && OptionEqual(derivedItem, "itemId", next["itemId"]))
                        || (next.ContainsKey("itemName") && next["itemName"] is not null
                            && derivedItem.ContainsKey("item") && derivedItem["item"] is not null
                            && Str(derivedItem["item"]) is not null
                            && Str(derivedItem["item"])!.Trim().ToLowerInvariant() == (Str(next["itemName"]) ?? "").Trim().ToLowerInvariant());
                    if (!itemMatches) continue;
                    if (tag.Length == 0) matches = true;
                    else if (tag != "give") matches = false;
                    else
                    {
                        var giver = HolderKey(Str(next["giverId"]));
                        var recipient = HolderKey(derivedItem.ContainsKey("recipient") ? Str(derivedItem["recipient"]) : null);
                        matches = giver.Length > 0 && recipient.Length > 0 && giver == recipient;
                    }
                }
                else if (kind == "service")
                {
                    var hasDescriptor = HasDescriptor(next);
                    var contractMatch = tag.StartsWith($"contract:{Str(next["id"])}", StringComparison.Ordinal)
                        || Str(derivedItem["tag"]) == "service"
                        || OptionEqual(next, "itemName", derivedItem.ContainsKey("item") ? derivedItem["item"] : null)
                        || OptionEqual(next, "itemId", derivedItem.ContainsKey("itemId") ? derivedItem["itemId"] : null);
                    var actionMatch = !hasDescriptor
                        || (Str(derivedItem["tag"]) == "action"
                            && (OptionEqual(next, "itemId", derivedItem.ContainsKey("itemId") ? derivedItem["itemId"] : null)
                                || OptionEqual(next, "itemName", derivedItem.ContainsKey("item") ? derivedItem["item"] : null)
                                || (derivedItem["item"] is JsonValue iv && iv.TryGetValue<string>(out var itemText)
                                    && next["itemName"] is JsonValue nv && nv.TryGetValue<string>(out var nameText)
                                    && itemText.ToLowerInvariant().Contains(nameText.ToLowerInvariant()))));
                    var effectiveTag = tag.Length == 0 ? "give" : tag;
                    matches = (contractMatch || (Str(derivedItem["tag"]) == "action" && actionMatch))
                        && effectiveTag is "give" or "use" or "service" or "action";
                }
                else
                {
                    bool descriptorMatch;
                    if (!HasDescriptor(next))
                        descriptorMatch = Str(derivedItem["tag"]) == "action";
                    else
                        descriptorMatch = (Str(derivedItem["tag"]) == "action"
                            && (OptionEqual(derivedItem, "itemId", next.ContainsKey("itemId") ? next["itemId"] : null)
                                || OptionEqual(derivedItem, "item", next.ContainsKey("itemName") ? next["itemName"] : null)))
                            || tag.StartsWith($"contract:{Str(next["id"])}", StringComparison.Ordinal)
                            || OptionEqual(next, "itemId", derivedItem.ContainsKey("itemId") ? derivedItem["itemId"] : null);
                    matches = descriptorMatch;
                }
                if (matches) fresh.Add(derivedItem);
            }
            if (fresh.Count > 0)
            {
                foreach (var entry in fresh)
                {
                    nextEvidence.Add(CloneObj(entry));
                    seen.Add(EvidenceKey(entry));
                    evidenceUsed.Add(CloneObj(entry));
                }
            }
            if (kind == "delivery")
            {
                var countNode = next["count"] is not null && TryNumber(next["count"], out var cVal) ? cVal : 1;
                var required = Math.Max(1, countNode);
                double delivered = 0;
                foreach (var evEntry in nextEvidence)
                {
                    if (evEntry is not JsonObject itemEv) continue;
                    if (HasDescriptor(next))
                    {
                        var matches = (next.ContainsKey("itemId") && next["itemId"] is not null
                                && OptionEqual(itemEv, "itemId", next["itemId"]))
                            || (next.ContainsKey("itemName") && next["itemName"] is not null
                                && itemEv["item"] is JsonValue eiv && eiv.TryGetValue<string>(out var ei)
                                && ei.Trim().ToLowerInvariant() == (Str(next["itemName"]) ?? "").Trim().ToLowerInvariant());
                        if (!matches) continue;
                    }
                    var itemCount = itemEv["count"] is not null && TryNumber(itemEv["count"], out var ic) ? ic : 1;
                    delivered += Math.Max(1, itemCount);
                }
                if (delivered >= required)
                {
                    next["status"] = "fulfilled";
                    AddFulfilled(next, events, rewards, input, hasAtMinute, InputAtMinute);
                }
            }
            else if (kind is "service" or "bounty")
            {
                if (nextEvidence.Count > 0)
                {
                    next["status"] = "fulfilled";
                    AddFulfilled(next, events, rewards, input, hasAtMinute, InputAtMinute);
                }
            }
            contracts.Add(next);
        }
        return new SettleContractsResult(new JsonObject { ["version"] = 1, ["contracts"] = contracts }, events, rewards, evidenceUsed);
    }

    static void AddFulfilled(JsonObject next, JsonArray events, JsonArray rewards, JsonObject input,
        bool hasAtMinute, Func<JsonNode?> inputAtMinute)
    {
        var evidenceIds = new JsonArray();
        if (next["evidence"] is JsonArray evidence)
            foreach (var ev in evidence)
            {
                if (ev is JsonObject obj && obj.ContainsKey("receiptId")) evidenceIds.Add(obj["receiptId"] is null ? null : Clone(obj["receiptId"]));
                else evidenceIds.Add(null);
            }
        var eventObj = new JsonObject { ["kind"] = "contract.fulfilled", ["owner"] = "A3" };
        if (hasAtMinute) eventObj["atMinute"] = inputAtMinute();
        eventObj["data"] = new JsonObject
        {
            ["contractId"] = next["id"] is null ? null : Clone(next["id"]),
            ["rewardMinor"] = next["rewardMinor"] is null ? null : Clone(next["rewardMinor"]),
            ["evidence"] = evidenceIds,
        };
        events.Add(eventObj);
        var reward = new JsonObject
        {
            ["contractId"] = next["id"] is null ? null : Clone(next["id"]),
            ["rewardMinor"] = next["rewardMinor"] is null ? null : Clone(next["rewardMinor"]),
        };
        if (next["currency"] is not null && Truthy(next["currency"])) reward["currency"] = Clone(next["currency"]);
        reward["takerId"] = next["takerId"] is null ? null : Clone(next["takerId"]);
        rewards.Add(reward);
    }

    sealed class ContractComparer : IComparer<JsonObject>
    {
        public int Compare(JsonObject? x, JsonObject? y)
        {
            var xDue = TryNumber(x?["dueDay"], out var xd) ? xd : double.NaN;
            var yDue = TryNumber(y?["dueDay"], out var yd) ? yd : double.NaN;
            var diff = xDue - yDue;
            if (diff != 0 && !double.IsNaN(diff)) return diff < 0 ? -1 : 1;
            var xId = Str(x?["id"]) ?? "";
            var yId = Str(y?["id"]) ?? "";
            return string.CompareOrdinal(xId, yId);
        }
    }

    public static string ContractsPromptText(JsonNode? state, double maxChars = ContractsPromptMax)
    {
        if (state is not JsonObject stateObj || stateObj["contracts"] is not JsonArray contracts || contracts.Count == 0 || maxChars <= 0)
            return "";
        var rows = contracts
            .OfType<JsonObject>()
            .Where(ContractIsOpen)
            .ToList();
        rows.Sort(new ContractComparer());
        var rowTexts = rows.Select(contract =>
        {
            var kind = Str(contract["kind"]);
            string what;
            if (kind == "delivery")
            {
                var count = contract["count"] is null ? "1" : JsText(contract["count"]);
                var itemName = contract["itemName"] is not null ? Str(contract["itemName"]) : null;
                var itemId = contract["itemId"] is not null ? Str(contract["itemId"]) : null;
                var goods = itemName ?? itemId ?? "goods";
                what = $"{count}×{goods}";
            }
            else what = kind ?? "";
            var rewardNum = JsText(contract["rewardMinor"]);
            var currency = contract["currency"] is not null && Truthy(contract["currency"]) ? Str(contract["currency"]) : null;
            var reward = currency is not null ? $"{rewardNum} {currency}" : rewardNum;
            var due = JsText(contract["dueDay"]);
            return $"{Str(contract["id"]) ?? ""} {what} reward {reward} due day {due}";
        }).ToList();
        if (rowTexts.Count == 0) return "";
        const string prefix = "CONTRACTS (engine): ";
        var text = prefix;
        foreach (var row in rowTexts)
        {
            var next = (text == prefix ? "" : "; ") + row;
            if ((text + next).Length > maxChars) break;
            text += next;
        }
        if (text == prefix) return "";
        if (text.Length <= maxChars) return text;
        if (double.IsNaN(maxChars)) return "";
        var limit = (int)Math.Truncate(maxChars);
        if (limit <= 0) return "";
        return limit >= text.Length ? text : text.Substring(0, limit);
    }
}
