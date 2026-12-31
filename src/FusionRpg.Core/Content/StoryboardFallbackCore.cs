using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace FusionRpg.Core.Content;

public sealed record StoryboardReviewPlanEnvelopeResult(JsonNode? Plan, string? PlannerError, bool UsedFallbackPlanner);

/// <summary>
/// Pure storyboard fallback helpers from snapshot <c>storyboard-planner-fallback.ts</c>
/// plus local-inference URL detection from <c>llm/local-context-limit.ts</c> /
/// <c>middleware/ip-allowlist.ts</c> (W8 T8.5-1). The async
/// <c>completeStoryboardPlan</c> LLM/JSONish retry loop stays host shell. Golden
/// vectors from snapshot TS under Node 25.
/// </summary>
public static class StoryboardFallbackCore
{
    public const int StoryboardFallbackBeatMaxChars = 2000;
    public const int StoryboardPlannerErrorMaxChars = 1200;
    public const string StoryboardReviewPlanKindValue = "marinara-storyboard-review-plan-v1";

    static JsonNode? Clone(JsonNode? node) => node is null ? null : JsonNode.Parse(node.ToJsonString());
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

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

    static byte[]? IpToBytes(string ip)
    {
        var addr = ip.Trim();
        var zone = addr.IndexOf('%');
        if (zone != -1) addr = addr[..zone];
        if (!IPAddress.TryParse(addr, out var parsed)) return null;
        var bytes = parsed.GetAddressBytes();
        if (bytes.Length == 4)
        {
            var mapped = new byte[16];
            mapped[10] = 0xff; mapped[11] = 0xff;
            Array.Copy(bytes, 0, mapped, 12, 4);
            return mapped;
        }
        return bytes.Length == 16 ? bytes : null;
    }

    static (byte[] Bytes, int Prefix) ParseCidr(string entry)
    {
        var slash = entry.IndexOf('/');
        var ip = slash == -1 ? entry : entry[..slash];
        var bytes = IpToBytes(ip) ?? throw new InvalidOperationException("bad cidr");
        int prefix;
        if (slash == -1) prefix = 128;
        else
        {
            prefix = int.Parse(entry[(slash + 1)..], CultureInfo.InvariantCulture);
            var isV4 = ip.Contains('.') && !ip.Contains(':');
            if (isV4) prefix += 96;
        }
        return (bytes, prefix);
    }

    static bool MatchesCidr(byte[] ipBytes, (byte[] Bytes, int Prefix) cidr)
    {
        var fullBytes = cidr.Prefix / 8;
        var remainingBits = cidr.Prefix % 8;
        for (var i = 0; i < fullBytes; i++)
            if (ipBytes[i] != cidr.Bytes[i]) return false;
        if (remainingBits > 0 && fullBytes < ipBytes.Length && fullBytes < cidr.Bytes.Length)
        {
            var mask = (byte)(0xff << (8 - remainingBits));
            if ((ipBytes[fullBytes] & mask) != (cidr.Bytes[fullBytes] & mask)) return false;
        }
        return true;
    }

    static readonly (byte[] Bytes, int Prefix)[] LoopbackCidrs =
    {
        ParseCidr("127.0.0.0/8"), ParseCidr("::1"),
    };

    static readonly (byte[] Bytes, int Prefix)[] PrivateCidrs =
    {
        ParseCidr("10.0.0.0/8"), ParseCidr("172.16.0.0/12"), ParseCidr("192.168.0.0/16"), ParseCidr("169.254.0.0/16"),
        ParseCidr("fc00::/7"), ParseCidr("fe80::/10"), ParseCidr("100.64.0.0/10"),
    };

    public static bool IsLoopbackIp(string ip)
    {
        var bytes = IpToBytes(ip);
        return bytes is not null && LoopbackCidrs.Any(cidr => MatchesCidr(bytes, cidr));
    }

    public static bool IsNonRoutableNetworkIp(string ip)
    {
        var bytes = IpToBytes(ip);
        return bytes is not null && PrivateCidrs.Any(cidr => MatchesCidr(bytes, cidr));
    }

    public static bool IsLocalInferenceBaseUrl(string baseUrl)
    {
        try
        {
            if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri)) return false;
            var hostname = uri.Host.ToLowerInvariant();
            if (hostname.StartsWith('[')) hostname = hostname[1..];
            if (hostname.EndsWith(']')) hostname = hostname[..^1];
            if (hostname.EndsWith('.')) hostname = hostname[..^1];
            if (hostname == "localhost" || IsLoopbackIp(hostname)) return true;
            if (hostname.EndsWith(".local", StringComparison.Ordinal) || hostname.EndsWith(".localhost", StringComparison.Ordinal)) return true;
            if (hostname is "host.docker.internal" or "host.containers.internal") return true;
            if (!hostname.Contains('.') || hostname.EndsWith(".internal", StringComparison.Ordinal)) return true;
            return IsNonRoutableNetworkIp(hostname);
        }
        catch
        {
            return false;
        }
    }

    public static bool CanRefreshLocalContext(JsonObject? connection)
    {
        if (connection is null) return false;
        var provider = Str(connection["provider"]);
        if (provider is not ("custom" or "openai")) return false;
        var baseUrl = connection["baseUrl"];
        if (baseUrl is null || !Truthy(baseUrl)) return false;
        var treat = connection["treatAsLocalEndpoint"];
        var treatLocal = treat is JsonValue tv && ((tv.TryGetValue<bool>(out var tb) && tb)
            || (tv.TryGetValue<string>(out var ts) && ts == "true"));
        if (treatLocal) return true;
        return baseUrl is JsonValue bv && bv.TryGetValue<string>(out var baseText) && IsLocalInferenceBaseUrl(baseText);
    }

    public static bool ShouldRetryStoryboardWithoutReasoning(JsonObject connection, string? reasoningEffort)
    {
        if (reasoningEffort == "none") return false;
        if (Str(connection["provider"]) != "custom") return false;
        return CanRefreshLocalContext(connection);
    }

    static string JsTrim(string value) => value.Trim();

    public static string CompactStoryboardTextAtWordBoundary(JsonNode? value, double maxChars)
    {
        if (maxChars <= 0) return "";
        string text;
        if (value is JsonValue v && v.TryGetValue<string>(out var raw))
            text = Regex.Replace(JsTrim(raw), "\\s+", " ");
        else text = "";
        if (text.Length <= maxChars) return text;
        if (maxChars <= 3)
        {
            if (double.IsNaN(maxChars)) return "";
            var count = (int)Math.Floor(maxChars);
            return new string('.', Math.Max(0, count));
        }
        var contentLimit = maxChars - 3;
        var candidateEnd = (int)Math.Truncate(contentLimit + 1);
        candidateEnd = Math.Min(candidateEnd, text.Length);
        var candidate = text[..candidateEnd];
        var wordBoundary = candidate.LastIndexOf(' ');
        var cutoff = wordBoundary > 0 ? wordBoundary : (int)Math.Truncate(contentLimit);
        cutoff = Math.Min(cutoff, candidate.Length);
        return candidate[..cutoff].TrimEnd() + "...";
    }

    public static string CompactStoryboardFallbackBeat(JsonNode? value) =>
        CompactStoryboardTextAtWordBoundary(value, StoryboardFallbackBeatMaxChars);

    public static bool StoryboardPlanHasRenderableKeyframe(JsonNode? value)
    {
        if (value is not JsonObject record) return false;
        if (record["keyframes"] is not JsonArray keyframes) return false;
        foreach (var rawFrame in keyframes)
        {
            if (rawFrame is not JsonObject frame) continue;
            foreach (var key in new[] { "narrationBeat", "imagePrompt", "mangaPanelPrompt" })
            {
                if (frame[key] is JsonValue fv && fv.TryGetValue<string>(out var candidate) && candidate.Trim().Length > 0)
                    return true;
            }
        }
        return false;
    }

    static string EscapeRegexMeta(string value)
    {
        const string meta = ".*+?^${}()|[]\\";
        var sb = new System.Text.StringBuilder();
        foreach (var ch in value)
        {
            if (meta.Contains(ch)) sb.Append('\\');
            sb.Append(ch);
        }
        return sb.ToString();
    }

    public static string FormatStoryboardFallbackSectionText(string content, string? speaker = null)
    {
        var cleanContent = JsTrim(content);
        var cleanSpeaker = speaker is null ? "" : JsTrim(speaker);
        if (cleanSpeaker.Length == 0) return cleanContent;
        var escaped = EscapeRegexMeta(cleanSpeaker);
        var pattern = new Regex($"^{escaped}\\s*:\\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var body = cleanContent;
        while (body.Length > 0)
        {
            var match = pattern.Match(body);
            if (!match.Success) break;
            body = JsTrim(body[match.Length..]);
        }
        return body.Length > 0 ? $"{cleanSpeaker}: {body}" : $"{cleanSpeaker}:";
    }

    public static JsonObject CreateStoryboardReviewPlanEnvelope(JsonNode? plan, string? plannerError, bool usedFallbackPlanner) => new()
    {
        ["kind"] = StoryboardReviewPlanKindValue,
        ["plan"] = Clone(plan),
        ["plannerError"] = plannerError,
        ["usedFallbackPlanner"] = usedFallbackPlanner,
    };

    public static StoryboardReviewPlanEnvelopeResult ResolveStoryboardReviewPlanEnvelope(JsonNode? value)
    {
        if (value is not JsonObject record)
            return new StoryboardReviewPlanEnvelopeResult(Clone(value), null, false);
        if (Str(record["kind"]) != StoryboardReviewPlanKindValue || !record.ContainsKey("plan"))
            return new StoryboardReviewPlanEnvelopeResult(Clone(value), null, false);
        string? plannerError = null;
        if (record["plannerError"] is JsonValue pv && pv.TryGetValue<string>(out var rawError))
        {
            var trimmed = rawError.Trim();
            if (trimmed.Length > StoryboardPlannerErrorMaxChars) trimmed = trimmed[..StoryboardPlannerErrorMaxChars];
            plannerError = trimmed.Length > 0 ? trimmed : null;
        }
        var used = (record["usedFallbackPlanner"] is JsonValue uv && uv.TryGetValue<bool>(out var ub) && ub) || plannerError is not null;
        return new StoryboardReviewPlanEnvelopeResult(Clone(record["plan"]), plannerError, used);
    }
}
