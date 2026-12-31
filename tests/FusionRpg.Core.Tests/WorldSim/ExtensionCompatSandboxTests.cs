using System.Text.Json.Nodes;
using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-3b-2b-1 parity with snapshot shared <c>lifecycle.ts</c> flag/dependency helpers,
/// server <c>lib/canonical-json.ts</c>, <c>ext/epoch.service.ts pinSimVersions</c>,
/// <c>ext/sim-compat.service.ts compatibleSimulation</c> and pure parts of
/// <c>ext/sandbox.service.ts</c>. Golden vectors executed from snapshot TS under Node 25 (U3).
/// </summary>
public class ExtensionCompatSandboxTests
{
    static JsonObject Obj(string json) => JsonNode.Parse(json)!.AsObject();

    [Fact]
    public void Extension_flags_deep_closure_missing_dependencies_and_readiness_match_golden()
    {
        var fTrue = ExtensionLifecycle.NormalizeFlag(JsonValue.Create(true))!;
        Assert.Equal((true, 1.0, (JsonObject?)null), (fTrue.Enabled, fTrue.SchemaVersion, fTrue.Config));
        Assert.Null(ExtensionLifecycle.NormalizeFlag(JsonValue.Create(false)));
        Assert.Null(ExtensionLifecycle.NormalizeFlag(null));
        Assert.Equal(1, ExtensionLifecycle.NormalizeFlag(Obj("{\"enabled\":true}"))!.SchemaVersion);
        var rich = ExtensionLifecycle.NormalizeFlag(Obj("{\"enabled\":true,\"schemaVersion\":2.7,\"config\":{\"a\":1}}"))!;
        Assert.Equal((true, 3.0), (rich.Enabled, rich.SchemaVersion));
        Assert.Equal("{\"a\":1}", rich.Config!.ToJsonString());
        Assert.Null(ExtensionLifecycle.NormalizeFlag(Obj("{\"enabled\":false}")));
        Assert.Null(ExtensionLifecycle.NormalizeFlag(JsonValue.Create(5)));
        Assert.Null(ExtensionLifecycle.NormalizeFlag(new JsonArray()));
        Assert.Equal(1, ExtensionLifecycle.NormalizeFlag(Obj("{\"enabled\":true,\"schemaVersion\":-2}"))!.SchemaVersion);

        Assert.Equal(new[] { true, true, false, true, false, false },
            new[]
            {
                ExtensionLifecycle.IsExtensionEnabled(Obj("{\"gameExtensions\":{\"W1\":true}}"), "W1"),
                ExtensionLifecycle.IsExtensionEnabled(Obj("{\"gameExtensions\":{\"W1\":{\"enabled\":true}}}"), "W1"),
                ExtensionLifecycle.IsExtensionEnabled(Obj("{\"gameExtensions\":{\"W1\":{\"enabled\":false}}}"), "W1"),
                ExtensionLifecycle.IsExtensionEnabled(Obj("{\"W1\":true}"), "W1"),
                ExtensionLifecycle.IsExtensionEnabled(Obj("{\"gameExtensions\":{\"W1\":1}}"), "W1"),
                ExtensionLifecycle.IsExtensionEnabled(null, "W1"),
            }.ToArray());

        Assert.Equal(new[] { true, true, false, false, true, false, false },
            new[]
            {
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"W1\":true}"), "W1"),
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"S1\":true}"), "S1"),
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"S1\":{\"enabled\":true,\"config\":{\"deep\":false}}}"), "S1"),
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"S1\":{\"enabled\":true,\"config\":{\"coreOnly\":true}}}"), "S1"),
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"S1\":{\"enabled\":true,\"config\":{\"deep\":true}}}"), "S1"),
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"S1\":{\"enabled\":true,\"config\":{\"deep\":false,\"coreOnly\":false}}}"), "S1"),
                ExtensionLifecycle.ExtensionDeepEnabled(Obj("{\"S1\":{\"enabled\":false,\"config\":{\"deep\":true}}}"), "S1"),
            }.ToArray());

        Assert.Equal(new[] { "F1" }, ExtensionLifecycle.ExtensionDependencyClosure("SIM2").ToArray());
        Assert.Equal(new[] { "SIM2", "F1" }, ExtensionLifecycle.ExtensionDependencyClosure("MODE").ToArray());
        Assert.Equal(new[] { "MODE", "SIM2", "F1", "A1" }, ExtensionLifecycle.ExtensionDependencyClosure("SANDBOX").ToArray());
        Assert.Equal(new[] { "SANDBOX", "MODE", "SIM2", "F1", "A1", "F2" }, ExtensionLifecycle.ExtensionDependencyClosure("OPEN_WORLD").ToArray());
        Assert.Equal(new[] { "SIM2", "F1", "S1" }, ExtensionLifecycle.ExtensionDependencyClosure("FACT").ToArray());
        Assert.Equal(new[] { "FACT", "SIM2", "F1", "S1", "S3" }, ExtensionLifecycle.ExtensionDependencyClosure("P1").ToArray());
        Assert.Equal(new[] { "N10", "SIM2", "F1", "W2", "A3", "S2" }, ExtensionLifecycle.ExtensionDependencyClosure("COUPLE").ToArray());
        Assert.Equal(new[] { "WF1", "F2", "S2", "A3", "P1", "FACT", "SIM2", "F1", "S1", "S3" }, ExtensionLifecycle.ExtensionDependencyClosure("WF2").ToArray());
        Assert.Empty(ExtensionLifecycle.ExtensionDependencyClosure("W1"));

        Assert.Equal(new[] { "F1" }, ExtensionLifecycle.MissingExtensionDependencies(Obj("{\"SANDBOX\":true,\"MODE\":true,\"SIM2\":true,\"A1\":true}"), "SANDBOX").ToArray());
        Assert.Equal(new[] { "SIM2", "F1", "A1" }, ExtensionLifecycle.MissingExtensionDependencies(Obj("{\"SANDBOX\":{\"enabled\":true},\"MODE\":{\"enabled\":true}}"), "SANDBOX").ToArray());
        Assert.Equal(new[] { "F1" }, ExtensionLifecycle.MissingExtensionDependencies(Obj("{\"SANDBOX\":true,\"MODE\":true,\"SIM2\":{\"enabled\":true,\"config\":{\"deep\":false}},\"A1\":true}"), "SANDBOX").ToArray());
        Assert.Equal(new[] { "F1" }, ExtensionLifecycle.MissingExtensionDependencies(Obj("{\"OPEN_WORLD\":true,\"SANDBOX\":true,\"MODE\":true,\"SIM2\":true,\"A1\":true,\"F2\":true}"), "OPEN_WORLD").ToArray());
        Assert.Equal(new[] { "MODE", "SIM2", "F1", "A1" }, ExtensionLifecycle.MissingExtensionDependencies(Obj("{\"W1\":true}"), "SANDBOX").ToArray());
        Assert.Empty(ExtensionLifecycle.MissingExtensionDependencies(Obj("{\"SIM2\":true,\"F1\":true,\"MODE\":true,\"SANDBOX\":true,\"A1\":true,\"OPEN_WORLD\":true,\"F2\":true}"), "OPEN_WORLD"));
        Assert.Equal(new[] { false, false, true },
            new[]
            {
                ExtensionLifecycle.IsExtensionReady(Obj("{\"SANDBOX\":true,\"MODE\":true,\"SIM2\":true,\"A1\":true}"), "SANDBOX"),
                ExtensionLifecycle.IsExtensionReady(Obj("{\"SANDBOX\":true}"), "SANDBOX"),
                ExtensionLifecycle.IsExtensionReady(Obj("{\"W1\":true}"), "W1"),
            }.ToArray());
    }

    [Fact]
    public void Canonical_encoding_and_pin_compat_match_golden()
    {
        Assert.Equal("{\"a\":[3,{\"y\":\"x\",\"z\":null}],\"b\":1}", CanonicalEncoding.Stringify(Obj("{\"b\":1,\"a\":[3,{\"z\":null,\"y\":\"x\"}]}")));
        Assert.Equal("\"Xin chào\"", CanonicalEncoding.Stringify(JsonValue.Create("Xin chào")));
        Assert.Equal("null", CanonicalEncoding.Stringify(null));
        Assert.Equal("[null,1,{\"b\":2}]", CanonicalEncoding.Stringify(JsonNode.Parse("[null,1,{\"b\":2}]")));
        Assert.Equal(10, CanonicalEncoding.ByteLength(Obj("{\"a\":\"é\"}")));

        static JsonObject Sim(string extra = "") => Obj("{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0" + extra + "}");
        (bool Ok, string Json) Pin(JsonObject sim, JsonObject meta) => (SimCompat.PinSimVersions(sim, meta), sim.ToJsonString());

        Assert.Equal((true, "{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0,\"rulesVersion\":\"sim2:1\",\"packDigest\":\"none\",\"seedVersion\":2}"),
            Pin(Sim(), new JsonObject()));
        Assert.Equal(true, Pin(Sim(",\"rulesVersion\":\"sim2:1\",\"packDigest\":\"none\",\"seedVersion\":2"), new JsonObject()).Ok);
        Assert.Equal(false, Pin(Sim(",\"rulesVersion\":\"old\""), new JsonObject()).Ok);
        Assert.Equal(false, Pin(Sim(), Obj("{\"gameExtensions\":{\"SIM2\":{\"config\":{\"rulesVersion\":\"v2\"}}}}")).Ok);
        Assert.Equal(true, Pin(Sim(), Obj("{\"gameExtensions\":{\"SIM2\":{\"config\":{\"rulesVersion\":\"sim2:1\"}}}}")).Ok);
        Assert.Equal(false, Pin(Sim(",\"rulesVersion\":\"sim2:1\""), Obj("{\"gameExtensions\":{\"SIM2\":{\"config\":{\"rulesVersion\":\"v2\"}}}}")).Ok);
        Assert.Equal(false, Pin(Sim(",\"seedVersion\":1"), new JsonObject()).Ok);
        Assert.Equal(false, Pin(Sim(",\"packDigest\":\"sha256:other\""), new JsonObject()).Ok);

        var kitPin = Pin(Sim(",\"packDigest\":\"none\""), Obj("{\"gameWorldKit\":{\"b\":1,\"a\":2}}"));
        Assert.Equal(true, kitPin.Ok);
        Assert.Equal("sha256:d3626ac30a87e6f7a6428233b3c68299976865fa5508e4267c5415c76af7a772",
            Obj(kitPin.Json)["packDigest"]!.GetValue<string>());
        Assert.Equal(2, Obj(kitPin.Json)["seedVersion"]!.GetValue<double>());
        Assert.Equal("sim2:1", Obj(kitPin.Json)["rulesVersion"]!.GetValue<string>());

        var kitArray = Pin(Sim(), Obj("{\"gameWorldKit\":[1,\"x\"]}"));
        Assert.Equal(true, kitArray.Ok);
        Assert.Equal("sha256:b1aafb0d4ee706f1fe2ea1f8a4d7d84ec4c24870a2b91d2da6f2ddb0c2249dcf",
            Obj(kitArray.Json)["packDigest"]!.GetValue<string>());
        Assert.Equal("none", Obj(Pin(Sim(), Obj("{\"gameWorldKit\":null}")).Json)["packDigest"]!.GetValue<string>());

        Assert.Equal(new[] { true, false, false, false, true, false, true, true, false },
            new[]
            {
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":2,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0},\"gameEconomy\":{\"version\":2}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0},\"gameContracts\":{\"version\":2}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0},\"gameContracts\":{\"version\":1}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0},\"gameExtensions\":{\"W1\":true,\"S1\":{\"enabled\":true,\"schemaVersion\":2}}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0},\"gameExtensions\":{\"W1\":true,\"S1\":{\"enabled\":true,\"schemaVersion\":1}}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0}}")),
                SimCompat.CompatibleSimulation(Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0,\"rulesVersion\":\"bad\"}}")),
            }.ToArray());

        var meta = Obj("{\"gameSim\":{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0}}");
        Assert.True(SimCompat.CompatibleSimulation(meta));
        // compatibleSimulation pins a copy, never the chat's sim pointer.
        Assert.Equal("{\"version\":1,\"seed\":1,\"seedSource\":\"chat\",\"serial\":0,\"revision\":0,\"appliedMinute\":0}", meta["gameSim"]!.ToJsonString());
    }

    [Fact]
    public void Sandbox_cadence_and_overlay_patch_match_golden()
    {
        Assert.Equal(new[] { "hybrid", "on-trigger", "every-action", "every-action", "every-action" },
            new[]
            {
                Sandbox.Cadence(Obj("{\"gameCadence\":\"hybrid\"}")),
                Sandbox.Cadence(Obj("{\"gameCadence\":\"on-trigger\",\"SANDBOX\":true}")),
                Sandbox.Cadence(Obj("{\"gameCadence\":\"bogus\",\"SANDBOX\":true,\"MODE\":true,\"SIM2\":true,\"A1\":true}")),
                Sandbox.Cadence(new JsonObject()),
                Sandbox.Cadence(Obj("{\"SANDBOX\":true,\"MODE\":true,\"SIM2\":true,\"A1\":true}")),
            }.ToArray());
        Assert.Equal("hybrid", Sandbox.Cadence(Obj("{\"SANDBOX\":true,\"MODE\":true,\"SIM2\":true,\"A1\":true,\"F1\":true}")));

        string Patch(JsonObject meta, string id, string action) => Sandbox.OverlayPatch(meta, id, action)["gameOverlays"]!.ToJsonString();
        Assert.Equal("[\"captive\"]", Patch(new JsonObject(), "captive", "enter"));
        Assert.Equal("[\"captive\"]", Patch(Obj("{\"gameOverlays\":[\"captive\"]}"), "captive", "enter"));
        Assert.Equal("[\"captive\",\"wounded\"]", Patch(Obj("{\"gameOverlays\":[\"captive\"]}"), "wounded", "enter"));
        Assert.Equal("[\"wounded\",\"secluded\"]", Patch(Obj("{\"gameOverlays\":[\"wounded\",\"captive\",\"secluded\"]}"), "captive", "leave"));
        Assert.Equal("[\"captive\"]", Patch(Obj("{\"gameOverlays\":[\"captive\"]}"), "wounded", "leave"));
        Assert.Equal("[\"captive\"]", Patch(Obj("{\"gameOverlays\":[]}"), "captive", "enter"));
        Assert.Equal("[\"secluded\"]", Patch(Obj("{\"gameOverlays\":null}"), "secluded", "enter"));
        Assert.Equal("[\"captive\",\"secluded\"]", Patch(Obj("{\"gameOverlays\":[\"secluded\",\"captive\"]}"), "captive", "enter"));

        foreach (var invalidMeta in new[] { "{\"gameOverlays\":\"captive\"}", "{\"gameOverlays\":[\"captive\",\"bogus\"]}", "{\"gameOverlays\":[1]}" })
        {
            var error = Assert.Throws<GameRouteException>(() => Sandbox.OverlayPatch(Obj(invalidMeta), "captive", "enter"));
            Assert.Equal((409, "unsupported_version", "Unsupported overlay state"), (error.StatusCode, error.Code, error.Message));
        }
        var badId = Assert.Throws<GameRouteException>(() => Sandbox.OverlayPatch(new JsonObject(), "bogus", "enter"));
        Assert.Equal((400, "bad_proposal", "Invalid overlay definition"), (badId.StatusCode, badId.Code, badId.Message));
    }
}
