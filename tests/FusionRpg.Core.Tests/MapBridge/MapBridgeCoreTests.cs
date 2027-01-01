using System.Text.Json.Nodes;
using FusionRpg.Contracts;
using FusionRpg.Core.MapBridge;
using Xunit;

namespace FusionRpg.Core.Tests.MapBridge;

public class MapBridgeCoreTests
{
    static readonly string[] PatchCases = new[]
    {
        "{\"campaignId\":\" camp-1 \",\"mapInstanceId\":\" map-1 \",\"patchId\":\" patch-1 \",\"baseDigest\":\" sha256:base \",\"ignored\":1,\"operations\":[{\"op\":\" setTile \",\"x\":1,\"y\":2,\"terrain\":\" grass \",\"extra\":\"drop\"},{\"op\":\"setObject\",\"x\":3,\"y\":4,\"kind\":\" chest \",\"id\":\" obj-1 \"},{\"op\":\"setObject\",\"x\":0,\"y\":0,\"kind\":\"tree\"},{\"op\":\"removeObject\",\"x\":5,\"y\":6,\"id\":\" obj-2 \"},{\"op\":\"setHeroPosition\",\"heroId\":\" hero-1 \",\"x\":7,\"y\":8},{\"op\":\"setProperty\",\"key\":\" name \",\"value\":\" New Name \"},{\"op\":\"setProperty\",\"key\":\"difficulty\",\"value\":3.5},{\"op\":\"setProperty\",\"key\":\"flag\",\"value\":true}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"water\"}]}",
        "null",
        "5",
        "[]",
        "{\"campaignId\":\"\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"water\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"bad[\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"water\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"baseDigest\":5,\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"water\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":\"bad\"}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"},{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[5]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"explode\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":-1,\"y\":0,\"terrain\":\"w\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":1.5,\"y\":0,\"terrain\":\"w\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":\"1\",\"y\":0,\"terrain\":\"w\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"bad[x]\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setObject\",\"x\":0,\"y\":0,\"kind\":\"\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setObject\",\"x\":0,\"y\":0,\"kind\":\"k\",\"id\":\"bad]id\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"removeObject\",\"x\":0,\"y\":0}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setHeroPosition\",\"x\":0,\"y\":0}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setProperty\",\"key\":\"k\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setProperty\",\"key\":\"k\",\"value\":null}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setProperty\",\"key\":\"k\",\"value\":[\"x\"]}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setProperty\",\"key\":\"k\",\"value\":\"xxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxxx\"}]}",
        "{\"campaignId\":\"ccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccccc\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"w\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":100001,\"y\":0,\"terrain\":\"w\"}]}",
        "{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"baseDigest\":null,\"operations\":[{\"op\":\"setProperty\",\"key\":\"k\",\"value\":\"ok\"}]}",
    };
    static readonly string[] PatchExpected = new[]
    {
        "{\"ok\":true,\"patch\":{\"campaignId\":\"camp-1\",\"mapInstanceId\":\"map-1\",\"patchId\":\"patch-1\",\"baseDigest\":\"sha256:base\",\"operations\":[{\"op\":\"setTile\",\"x\":1,\"y\":2,\"terrain\":\"grass\"},{\"op\":\"setObject\",\"x\":3,\"y\":4,\"kind\":\"chest\",\"id\":\"obj-1\"},{\"op\":\"setObject\",\"x\":0,\"y\":0,\"kind\":\"tree\"},{\"op\":\"removeObject\",\"x\":5,\"y\":6,\"id\":\"obj-2\"},{\"op\":\"setHeroPosition\",\"heroId\":\"hero-1\",\"x\":7,\"y\":8},{\"op\":\"setProperty\",\"key\":\"name\",\"value\":\" New Name \"},{\"op\":\"setProperty\",\"key\":\"difficulty\",\"value\":3.5},{\"op\":\"setProperty\",\"key\":\"flag\",\"value\":true}]},\"digest\":\"sha256:b7340691c7779987991f82c8df578d6b82f9b5c84841bccf29f60981776bbd57\"}",
        "{\"ok\":true,\"patch\":{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setTile\",\"x\":0,\"y\":0,\"terrain\":\"water\"}]},\"digest\":\"sha256:17c91325d45c1afbc4cad664e79209314e89dde83a50e49d5e3b78b7c0be9615\"}",
        "{\"ok\":false,\"code\":\"invalid_patch\",\"message\":\"world patch proposal must be an object\"}",
        "{\"ok\":false,\"code\":\"invalid_patch\",\"message\":\"world patch proposal must be an object\"}",
        "{\"ok\":false,\"code\":\"invalid_patch\",\"message\":\"world patch proposal must be an object\"}",
        "{\"ok\":false,\"code\":\"invalid_campaign_id\",\"message\":\"campaignId must be a non-empty string up to 120 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_patch_id\",\"message\":\"patchId must be a non-empty string up to 120 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_base_digest\",\"message\":\"baseDigest must be a non-empty string up to 200 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_operations\",\"message\":\"operations must be an array\"}",
        "{\"ok\":false,\"code\":\"invalid_operations\",\"message\":\"operations must contain 1..64 entries\"}",
        "{\"ok\":false,\"code\":\"invalid_operations\",\"message\":\"operations must contain 1..64 entries\"}",
        "{\"ok\":false,\"code\":\"invalid_operation\",\"message\":\"operations[0] must be an object\"}",
        "{\"ok\":false,\"code\":\"invalid_op\",\"message\":\"operations[0].op \\\"explode\\\" is not supported\"}",
        "{\"ok\":false,\"code\":\"invalid_coordinate\",\"message\":\"operations[0] requires integer x/y in 0..100000\"}",
        "{\"ok\":false,\"code\":\"invalid_coordinate\",\"message\":\"operations[0] requires integer x/y in 0..100000\"}",
        "{\"ok\":false,\"code\":\"invalid_coordinate\",\"message\":\"operations[0] requires integer x/y in 0..100000\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].terrain must be a non-empty string up to 64 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].terrain must be a non-empty string up to 64 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].kind must be a non-empty string up to 80 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].id must be up to 120 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].id must be a non-empty string up to 120 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].heroId must be a non-empty string up to 120 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].value must be a string, number or boolean\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].value must be a string, number or boolean\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].value must be a string, number or boolean\"}",
        "{\"ok\":false,\"code\":\"invalid_field\",\"message\":\"operations[0].value string must be up to 500 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_campaign_id\",\"message\":\"campaignId must be a non-empty string up to 120 chars\"}",
        "{\"ok\":false,\"code\":\"invalid_coordinate\",\"message\":\"operations[0] requires integer x/y in 0..100000\"}",
        "{\"ok\":true,\"patch\":{\"campaignId\":\"c\",\"mapInstanceId\":\"m\",\"patchId\":\"p\",\"operations\":[{\"op\":\"setProperty\",\"key\":\"k\",\"value\":\"ok\"}]},\"digest\":\"sha256:2830f1fa874dd26417bb5f4f4410c7f051ab83f6872b9f318d6789d25dec5d66\"}",
    };

    static JsonNode? N(string raw) => raw == "null" ? null : JsonNode.Parse(raw);
    static void Same(string expected, JsonNode actual) => Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), actual), $"{expected} != {actual.ToJsonString()}");

    [Fact]
    public void WorldPatchValidationAndDigestMatchReferenceVectors()
    {
        for (var i = 0; i < PatchCases.Length; i++)
        {
            var actual = WorldPatchCore.Validate(N(PatchCases[i]));
            Same(PatchExpected[i], actual);
        }
    }

    [Fact]
    public void MapLifecycleDormancyEntryAndOutcomeMatchSpec()
    {
        // Dormancy/ticking classification.
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.Defined, true, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.Preparing, true, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.RunningVcmi, false, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.RunningVcmi, true, false));
        Assert.Equal("active", MapLifecycleCore.Classify(FsmMapInstanceState.RunningVcmi, true, true));
        Assert.Equal("dormant", MapLifecycleCore.Classify(FsmMapInstanceState.Suspended, true, true));
        Assert.Equal("terminal", MapLifecycleCore.Classify(FsmMapInstanceState.Completed, true, true));
        Assert.Equal("terminal", MapLifecycleCore.Classify(FsmMapInstanceState.Abandoned, true, true));
        Assert.True(MapLifecycleCore.TickingAllowed(FsmMapInstanceState.RunningVcmi, true, true));
        Assert.False(MapLifecycleCore.TickingAllowed(FsmMapInstanceState.RunningVcmi, true, false));
        Assert.False(MapLifecycleCore.TickingAllowed(FsmMapInstanceState.Suspended, true, true));

        // Re-entry plans: attach vs first prepare vs D4 resume=regeneration vs terminal refusal.
        Same("""{"ok":true,"action":"attach","from":"running_vcmi","to":"running_vcmi","regenerate":false,"dropSaveRef":false,"tickable":true,"steps":[]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.RunningVcmi, true, true));
        Same("""{"ok":true,"action":"prepare","from":"defined","to":"preparing","regenerate":false,"dropSaveRef":false,"tickable":false,"steps":["prepare"]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Defined, false, false));
        Same("""{"ok":true,"action":"continue_prepare","from":"preparing","to":"preparing","regenerate":false,"dropSaveRef":false,"tickable":false,"steps":[]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Preparing, false, false));
        Same("""{"ok":true,"action":"regenerate","from":"suspended","to":"running_vcmi","regenerate":true,"dropSaveRef":true,"tickable":true,"steps":["regenerate","start"]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Suspended, false, false));
        Same("""{"ok":true,"action":"regenerate","from":"running_vcmi","to":"running_vcmi","regenerate":true,"dropSaveRef":true,"tickable":true,"steps":["suspend","regenerate","start"]}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.RunningVcmi, false, false));
        Same("""{"ok":false,"code":"map_terminal","message":"map in state completed cannot be entered"}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Completed, false, false));
        Same("""{"ok":false,"code":"map_terminal","message":"map in state abandoned cannot be entered"}""",
            MapLifecycleCore.EntryPlan(FsmMapInstanceState.Abandoned, false, false));

        // Outcome transitions use the canonical FSM table; Suspended -> RunningVcmi regenerates (D4).
        Same("""{"ok":true,"from":"defined","to":"preparing","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Defined, "preparing", false, false));
        Same("""{"ok":true,"from":"preparing","to":"running_vcmi","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Preparing, "started", false, false));
        Same("""{"ok":true,"from":"running_vcmi","to":"suspended","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.RunningVcmi, "suspended", true, true));
        Same("""{"ok":true,"from":"suspended","to":"running_vcmi","regenerate":true,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Suspended, "started", false, false));
        Same("""{"ok":true,"from":"running_vcmi","to":"completed","regenerate":false,"tickable":false}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.RunningVcmi, "completed", true, true));
        Same("""{"ok":false,"code":"invalid_transition","message":"Invalid mapInstance transition: completed → running_vcmi"}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Completed, "started", true, true));
        Same("""{"ok":false,"code":"invalid_transition","message":"Invalid mapInstance transition: defined → completed"}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.Defined, "completed", false, false));
        Same("""{"ok":false,"code":"invalid_outcome","message":"map outcome must be preparing|started|running_vcmi|regenerate|suspended|completed|abandoned"}""",
            MapLifecycleCore.ApplyOutcome(FsmMapInstanceState.RunningVcmi, "bogus", true, true));
    }
}
