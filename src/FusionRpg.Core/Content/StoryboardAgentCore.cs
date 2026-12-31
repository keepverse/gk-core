using System.Text.Json.Nodes;

namespace FusionRpg.Core.Content;

/// <summary>
/// Pure storyboard agent selection helpers from snapshot <c>storyboard-agent-settings.ts</c>
/// (W8 T8.5-2a). Installed-agent settings projection stays host/storage shell.
/// </summary>
public static class StoryboardAgentCore
{
    static string? Str(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    public static string ResolveRoleplayStoryboardAutoGenerateMode(JsonObject meta, string fallback)
    {
        var mode = Str(meta["roleplayStoryboardAutoGenerateMode"]);
        return mode is "manual" or "illustration" or "animation" ? mode : fallback;
    }

    public static bool ShouldSuppressIllustratorForegroundForStoryboard(
        string ownerMode, bool storyboardAgentActive, bool createsAssistantMessage, JsonObject meta, string defaultAutoGenerateMode) =>
        ownerMode == "roleplay"
        && storyboardAgentActive
        && createsAssistantMessage
        && ResolveRoleplayStoryboardAutoGenerateMode(meta, defaultAutoGenerateMode) != "manual";
}
