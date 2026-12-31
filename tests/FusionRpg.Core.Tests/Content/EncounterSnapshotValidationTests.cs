using System.Text.Json.Nodes;
using FusionRpg.Core.Content;
using Xunit;

namespace FusionRpg.Core.Tests.Content;

/// <summary>
/// T6.3 parity with blueprint `combat-engine/src/encounter-snapshot-validate.ts`
/// (behaviour from `combat-engine/test/encounter-snapshot.test.ts`): pure
/// JSON-shape validation returns issue strings verbatim; hostile shapes refuse
/// by issue string and never throw.
/// </summary>
public class EncounterSnapshotValidationTests
{
    const string Digest = "sha256:1111111111111111111111111111111111111111111111111111111111111111";
    const string ProfileDigest = "sha256:2222222222222222222222222222222222222222222222222222222222222222";

    static JsonObject Position(int x, int y) => new() { ["x"] = x, ["y"] = y };

    static JsonObject Stats() => new()
    {
        ["hp"] = new JsonObject { ["current"] = 10, ["max"] = 10, ["temp"] = 0 },
        ["ac"] = 14,
        ["speedFeet"] = 25,
        ["level"] = 1,
        ["perception"] = 0,
    };

    static JsonObject Combatant()
    {
        var combatant = new JsonObject
        {
            ["id"] = "a",
            ["characterId"] = "char-a",
            ["name"] = "An",
            ["side"] = "party",
            ["position"] = Position(1, 1),
            ["size"] = "medium",
            ["footprint"] = new JsonArray { Position(1, 1) },
            ["reachFeet"] = 5,
            ["character"] = new JsonObject { ["id"] = "char-a", ["values"] = new JsonObject { ["hp"] = 10 } },
            ["revision"] = 1,
            ["initiative"] = 10,
            ["stats"] = Stats(),
            ["conditions"] = new JsonArray(),
            ["pools"] = new JsonObject
            {
                ["unitBalances"] = new JsonObject
                {
                    ["action"] = new JsonObject { ["current"] = 2, ["max"] = 3 },
                    ["reaction"] = new JsonObject { ["current"] = 1, ["max"] = 1 },
                },
                ["ledgerPools"] = new JsonObject(),
            },
            ["resources"] = new JsonArray(),
            ["dying"] = 0,
            ["wounded"] = 0,
            ["appliedChanges"] = new JsonArray(),
        };
        return combatant;
    }

    static JsonObject Grid() => new()
    {
        ["width"] = 6,
        ["height"] = 6,
        ["cellSizeFeet"] = 5,
        ["diagonalRule"] = "5-10-5",
        ["diagonalAlgorithm"] = "equal",
        ["cells"] = new JsonObject(),
    };

    static JsonObject Context() => new()
    {
        ["campaignId"] = "snapshot-c",
        ["sourceKind"] = "standalone",
        ["status"] = "active",
        ["grid"] = Grid(),
        ["objectives"] = new JsonArray(),
        ["reactionDepth"] = 0,
    };

    static JsonObject ValidSnapshot() => new()
    {
        ["schemaVersion"] = 1,
        ["encounterId"] = "snapshot-e",
        ["profilePin"] = new JsonObject
        {
            ["rulesetId"] = "d20",
            ["profileVersion"] = "1.0.0",
            ["profileDigest"] = ProfileDigest,
            ["runtimeVersion"] = "1.0.0",
        },
        ["combatContractDigest"] = Digest,
        ["combatants"] = new JsonArray { Combatant() },
        ["order"] = new JsonArray { new JsonObject { ["combatantId"] = "a", ["initiative"] = 10 } },
        ["round"] = 1,
        ["turn"] = "a",
        ["seq"] = 3,
        ["seed"] = 41,
        ["rngSeq"] = 0,
        ["processedRequestIds"] = new JsonObject(),
        ["log"] = new JsonArray
        {
            new JsonObject { ["seq"] = 1, ["type"] = "encounter.started", ["combatantId"] = "a" },
        },
        ["context"] = Context(),
    };

    static JsonObject Clone(JsonNode node) => (JsonObject)JsonNode.Parse(node.ToJsonString())!;

    static IReadOnlyList<string> Validate(JsonNode? node) =>
        EncounterSnapshotValidation.ValidateEncounterSnapshotV1(node);

    static void AssertSingleIssue(Action<JsonObject> mutate, params string[] expected)
    {
        var snapshot = ValidSnapshot();
        mutate(snapshot);
        Assert.Equal(expected, Validate(snapshot));
    }

    [Fact]
    public void Valid_minimal_snapshot_has_no_issues()
    {
        Assert.Empty(Validate(ValidSnapshot()));
    }

    [Fact]
    public void Valid_full_snapshot_with_optional_blocks_has_no_issues()
    {
        var snapshot = ValidSnapshot();
        snapshot["profilePin"]!.AsObject()["contentPins"] = new JsonArray
        {
            new JsonObject { ["id"] = "pack-a", ["version"] = "1.0.0" },
        };
        snapshot["contentPins"] = new JsonArray
        {
            new JsonObject
            {
                ["id"] = "pack-a",
                ["version"] = "1.0.0",
                ["digest"] = ProfileDigest,
                ["integrity"] = "sha256-abc",
            },
        };

        var combatant = snapshot["combatants"]!.AsArray()[0]!.AsObject();
        combatant["size"] = "large";
        combatant["character"]!["extensions"] = new JsonObject { ["note"] = "x" };
        combatant["character"]!["applied"] = new JsonArray { new JsonObject { ["type"] = "hp" } };
        combatant["stats"]!["size"] = "large";
        combatant["conditions"] = new JsonArray { new JsonObject { ["id"] = "offguard", ["value"] = 1 } };
        combatant["resources"] = new JsonArray { new JsonObject { ["id"] = "spellSlots.rank1" } };
        combatant["appliedChanges"] = new JsonArray { new JsonObject { ["type"] = "damage" } };
        var pools = combatant["pools"]!.AsObject();
        pools["ledgerPools"] = new JsonObject { ["stamina"] = new JsonObject { ["current"] = 1, ["max"] = 2 } };
        pools["movementPool"] = new JsonObject { ["current"] = 1, ["max"] = 2 };
        pools["statusTrackers"] = new JsonObject { ["suppressed"] = 2 };

        snapshot["order"] = new JsonArray
        {
            new JsonObject { ["combatantId"] = "a", ["initiative"] = 10, ["active"] = true },
        };
        snapshot["processedRequestIds"] = new JsonObject
        {
            ["req-prior"] = new JsonObject { ["type"] = "startEncounter" },
        };
        snapshot["pendingPrompt"] = new JsonObject
        {
            ["promptId"] = "prompt-1",
            ["trigger"] = "leaves-reach",
            ["sourceCombatantId"] = "a",
            ["targetId"] = "a",
            ["sourcePosition"] = Position(2, 3),
            ["depth"] = 0,
            ["options"] = new JsonArray
            {
                new JsonObject
                {
                    ["optionId"] = "option-1",
                    ["combatantId"] = "a",
                    ["actionId"] = "reaction-action",
                    ["label"] = "Reaction",
                    ["requiresTarget"] = false,
                },
            },
        };
        snapshot["log"] = new JsonArray
        {
            new JsonObject { ["seq"] = 1, ["type"] = "encounter.started" },
            new JsonObject { ["seq"] = 2, ["type"] = "encounter.ended" },
        };
        snapshot["result"] = new JsonObject
        {
            ["campaignId"] = "snapshot-c",
            ["encounterId"] = "snapshot-e",
            ["outcome"] = "ended",
            ["round"] = 1,
            ["seed"] = 41,
            ["combatants"] = new JsonArray(),
            ["log"] = new JsonArray { new JsonObject { ["seq"] = 1, ["type"] = "encounter.ended" } },
        };
        snapshot["context"]!.AsObject()["chatSessionId"] = "chat-1";
        snapshot["context"]!["mapInstanceId"] = "map-1";
        snapshot["context"]!["sourceRef"] = "ref-1";
        snapshot["context"]!["policyOutcome"] = "victory";
        snapshot["context"]!["objectives"] = new JsonArray { new JsonObject { ["type"] = "defeat-all" } };
        snapshot["context"]!["grid"]!["cells"] = new JsonObject
        {
            ["0,0"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["terrain"] = "difficult", ["cover"] = "standard" },
        };
        snapshot["context"]!["grid"]!["terrainCosts"] = new JsonObject
        {
            ["normal"] = 1,
            ["difficult"] = 2,
            ["greater-difficult"] = 3,
            ["blocked"] = "blocked",
        };

        Assert.Empty(Validate(snapshot));
    }

    [Fact]
    public void Refuses_unknown_fields()
    {
        AssertSingleIssue(s => s["extra"] = 1, "snapshot has unknown field \"extra\"");

        AssertSingleIssue(s => s["combatants"]![0]!["extra"] = 1,
            "combatants[0] has unknown field \"extra\"");

        AssertSingleIssue(s => s["combatants"]![0]!["pools"]!["extra"] = 1,
            "combatants[0].pools has unknown field \"extra\"");

        AssertSingleIssue(s => s["context"]!["extra"] = 1,
            "context has unknown field \"extra\"");
    }

    [Fact]
    public void Refuses_profile_pin_and_contract_digest_errors()
    {
        AssertSingleIssue(s => s.Remove("profilePin"), "profilePin is required");
        AssertSingleIssue(s => s["profilePin"] = "d20", "profilePin is required");
        AssertSingleIssue(s => s["profilePin"]!.AsObject()["rulesetId"] = 123,
            "profilePin: profilePin.rulesetId must be non-empty");
        AssertSingleIssue(s => s["profilePin"]!.AsObject()["profileVersion"] = "",
            "profilePin: profilePin.profileVersion must be non-empty");
        AssertSingleIssue(s => s["profilePin"]!.AsObject()["profileDigest"] = "bad",
            "profilePin: profilePin.profileDigest must be sha256:<64 hex>");
        AssertSingleIssue(s => s["profilePin"]!.AsObject().Remove("runtimeVersion"),
            "profilePin: profilePin.runtimeVersion must be non-empty");
        AssertSingleIssue(s => s["profilePin"]!.AsObject()["extra"] = "x",
            "profilePin: unknown profile pin field \"extra\"");
        AssertSingleIssue(s => s["profilePin"]!.AsObject()["contentPins"] = null,
            "profilePin: profilePin.contentPins must be an array");
        AssertSingleIssue(s => s["profilePin"]!.AsObject()["contentPins"] = new JsonArray
            {
                new JsonObject { ["id"] = "pack-a" },
            },
            "profilePin: profilePin.contentPins[0] requires id/version");

        AssertSingleIssue(s => s["combatContractDigest"] = "sha256:xyz",
            "combatContractDigest must be sha256:<64 hex>");
        AssertSingleIssue(s => s.Remove("combatContractDigest"),
            "combatContractDigest must be sha256:<64 hex>");
    }

    [Fact]
    public void Refuses_content_pin_errors()
    {
        AssertSingleIssue(s => s["contentPins"] = null,
            "contentPins must be an array when present");
        AssertSingleIssue(s => s["contentPins"] = new JsonArray
            {
                new JsonObject { ["id"] = "pack-a", ["version"] = "1.0.0", ["digest"] = "bad" },
            },
            "contentPins[0] must contain id/version and sha256 digest");
        AssertSingleIssue(s => s["contentPins"] = new JsonArray
            {
                new JsonObject { ["id"] = "pack-a", ["version"] = "", ["digest"] = ProfileDigest },
            },
            "contentPins[0] must contain id/version and sha256 digest");
        AssertSingleIssue(s => s["contentPins"] = new JsonArray
            {
                new JsonObject
                {
                    ["id"] = "pack-a",
                    ["version"] = "1.0.0",
                    ["digest"] = ProfileDigest,
                    ["integrity"] = null,
                },
            },
            "contentPins[0].integrity must be a string when present");
    }

    [Fact]
    public void Refuses_top_level_core_field_errors()
    {
        AssertSingleIssue(s => s["schemaVersion"] = 2, "schemaVersion must be 1");
        AssertSingleIssue(s => s.Remove("schemaVersion"), "schemaVersion must be 1");
        AssertSingleIssue(s => s["encounterId"] = "", "encounterId must be non-empty");
        AssertSingleIssue(s => s["combatants"] = new JsonArray(), "combatants must be a non-empty array");
        AssertSingleIssue(s => s["combatants"] = null, "combatants must be a non-empty array");
        AssertSingleIssue(s => s["order"] = "x", "order must be an array");
        AssertSingleIssue(s => s["round"] = -1, "round must be a non-negative integer");
        AssertSingleIssue(s => s.Remove("turn"), "turn must be null or a non-empty combatant id");
        AssertSingleIssue(s => s["turn"] = "", "turn must be null or a non-empty combatant id");
        AssertSingleIssue(s => s["seq"] = 1.5, "seq must be a non-negative integer");
        AssertSingleIssue(s => s["seed"] = 1.5, "seed must be a safe integer");
        AssertSingleIssue(s => s["seed"] = 9007199254740992d, "seed must be a safe integer");
        AssertSingleIssue(s => s["rngSeq"] = -1, "rngSeq must be a non-negative integer");
        AssertSingleIssue(s => s["processedRequestIds"] = new JsonArray(), "processedRequestIds must be an object");
        AssertSingleIssue(s => s["processedRequestIds"] = new JsonObject
            {
                ["req-1"] = new JsonObject { ["type"] = "" },
            },
            "processedRequestIds[\"req-1\"] must contain a non-empty type");
        AssertSingleIssue(s => s["pendingPrompt"] = "x", "pendingPrompt must be an object or null");
        AssertSingleIssue(s => s["log"] = new JsonObject(), "log must be an array");

        // `turn: null` is the blueprint's explicit "no active combatant" state.
        var nullTurn = ValidSnapshot();
        nullTurn["turn"] = null;
        Assert.Empty(Validate(nullTurn));
    }

    [Fact]
    public void Refuses_combatant_and_pool_errors()
    {
        JsonObject C(JsonObject s) => s["combatants"]!.AsArray()[0]!.AsObject();

        AssertSingleIssue(s => C(s)["id"] = 5, "combatants[0].id must be non-empty");
        AssertSingleIssue(s => C(s)["characterId"] = true, "combatants[0].characterId must be non-empty");
        AssertSingleIssue(s => C(s)["name"] = "", "combatants[0].name must be non-empty");
        AssertSingleIssue(s => C(s)["side"] = null, "combatants[0].side must be non-empty");
        AssertSingleIssue(s => C(s)["position"] = new JsonObject { ["x"] = 1 },
            "combatants[0].position must have integer x and y");
        AssertSingleIssue(s => C(s)["size"] = "giant", "combatants[0].size is unsupported");
        AssertSingleIssue(s => C(s)["size"] = null, "combatants[0].size is unsupported");
        AssertSingleIssue(s => C(s)["footprint"] = new JsonArray(),
            "combatants[0].footprint must be a non-empty array");
        AssertSingleIssue(s => C(s)["footprint"] = new JsonArray { new JsonObject { ["x"] = 1.5, ["y"] = 1 } },
            "combatants[0].footprint[0] must have integer x and y");
        AssertSingleIssue(s => C(s)["reachFeet"] = 501,
            "combatants[0].reachFeet must be a finite number between 0 and 500");
        AssertSingleIssue(s => C(s)["character"] = new JsonObject { ["id"] = 5 },
            "combatants[0].character must be an object with a non-empty id",
            "combatants[0].character.id must equal characterId");
        AssertSingleIssue(s => C(s)["character"] = new JsonObject { ["id"] = "char-a", ["values"] = null },
            "combatants[0].character.values must be an object when present");
        AssertSingleIssue(s => C(s)["character"] = new JsonObject { ["id"] = "char-a", ["extensions"] = 1 },
            "combatants[0].character.extensions must be an object when present");
        AssertSingleIssue(s => C(s)["character"] = new JsonObject { ["id"] = "char-a", ["applied"] = "x" },
            "combatants[0].character.applied must be an array when present");
        AssertSingleIssue(s => C(s)["character"]!["id"] = "char-b",
            "combatants[0].character.id must equal characterId");
        AssertSingleIssue(s => C(s)["revision"] = -1,
            "combatants[0].revision must be a non-negative integer");
        AssertSingleIssue(s => C(s)["initiative"] = "fast",
            "combatants[0].initiative must be finite");
        AssertSingleIssue(s => C(s)["stats"] = new JsonArray(), "combatants[0].stats must be an object");
        AssertSingleIssue(s => C(s)["stats"]!["hp"]!["temp"] = "x",
            "combatants[0].stats.hp must contain finite current/max/temp");
        AssertSingleIssue(s => C(s)["stats"]!["ac"] = null,
            "combatants[0].stats.ac must be a finite number");
        AssertSingleIssue(s => C(s)["stats"]!["size"] = "giant",
            "combatants[0].stats.size is unsupported");
        AssertSingleIssue(s => C(s)["conditions"] = new JsonArray { new JsonObject() },
            "combatants[0].conditions[0] must have a non-empty id");
        AssertSingleIssue(s => C(s)["conditions"] = new JsonArray { 1 },
            "combatants[0].conditions[0] must have a non-empty id");
        AssertSingleIssue(s => C(s).Remove("pools"), "combatants[0].pools must be an object");
        AssertSingleIssue(s => C(s)["pools"]!["unitBalances"]!["action"]!["max"] = null,
            "combatants[0].pools.unitBalances.action must contain finite current/max");
        AssertSingleIssue(s => C(s)["pools"]!["unitBalances"] = 1,
            "combatants[0].pools.unitBalances must be an object");
        AssertSingleIssue(s => C(s)["pools"]!["ledgerPools"]!["q"] = new JsonObject { ["max"] = 2 },
            "combatants[0].pools.ledgerPools.q must contain a finite current and optional finite max");
        AssertSingleIssue(s => C(s)["pools"]!["ledgerPools"] = new JsonObject
            {
                ["q"] = new JsonObject { ["current"] = 1, ["max"] = "x" },
            },
            "combatants[0].pools.ledgerPools.q must contain a finite current and optional finite max");
        AssertSingleIssue(s => C(s)["pools"]!["movementPool"] = null,
            "combatants[0].pools.movementPool must have non-negative integer current and max");
        AssertSingleIssue(s => C(s)["pools"]!["movementPool"] = new JsonObject { ["current"] = 3, ["max"] = 2 },
            "combatants[0].pools.movementPool.current must be <= max");
        AssertSingleIssue(s => C(s)["pools"]!["movementPool"] = new JsonObject
            {
                ["current"] = 1, ["max"] = 2, ["step"] = 1,
            },
            "combatants[0].pools.movementPool has unknown field \"step\"");
        AssertSingleIssue(s => C(s)["pools"]!["statusTrackers"] = new JsonArray(),
            "combatants[0].pools.statusTrackers must be an object");
        AssertSingleIssue(s => C(s)["pools"]!["statusTrackers"] = new JsonObject { ["burn"] = 1.5 },
            "combatants[0].pools.statusTrackers[\"burn\"] must be an integer");
        AssertSingleIssue(s => C(s)["resources"] = null,
            "combatants[0].resources must be an array");
        AssertSingleIssue(s => C(s)["resources"] = new JsonArray { new JsonObject() },
            "combatants[0].resources[0] must have a non-empty id");
        AssertSingleIssue(s => C(s)["dying"] = -1,
            "combatants[0].dying must be a non-negative integer");
        AssertSingleIssue(s => C(s)["wounded"] = 0.5,
            "combatants[0].wounded must be a non-negative integer");
        AssertSingleIssue(s => C(s)["appliedChanges"] = new JsonArray { new JsonObject() },
            "combatants[0].appliedChanges[0] must be a change record with string type");
        AssertSingleIssue(s => s["combatants"] = new JsonArray { Combatant(), Combatant() },
            "combatants[1] duplicates id \"a\"");
    }

    [Fact]
    public void Refuses_order_prompt_log_result_errors()
    {
        AssertSingleIssue(s => s["order"] = new JsonArray { new JsonObject { ["combatantId"] = "a" } },
            "order[0] must contain combatantId and finite initiative");
        AssertSingleIssue(s => s["order"] = new JsonArray
            {
                new JsonObject { ["combatantId"] = "a", ["initiative"] = 10 },
                new JsonObject { ["combatantId"] = "a", ["initiative"] = 9 },
            },
            "order[1] duplicates combatantId \"a\"");
        AssertSingleIssue(s => s["order"] = new JsonArray
            {
                new JsonObject { ["combatantId"] = "a", ["initiative"] = 10, ["active"] = null },
            },
            "order[0].active must be boolean when present");

        JsonObject P(JsonObject s) => new()
        {
            ["promptId"] = "prompt-1",
            ["trigger"] = "leaves-reach",
            ["sourceCombatantId"] = "a",
            ["depth"] = 0,
            ["options"] = new JsonArray
            {
                new JsonObject
                {
                    ["optionId"] = "option-1",
                    ["combatantId"] = "a",
                    ["actionId"] = "reaction-action",
                    ["label"] = "Reaction",
                    ["requiresTarget"] = false,
                },
            },
        };

        AssertSingleIssue(s => s["pendingPrompt"] = new JsonObject { ["trigger"] = "leaves-reach" },
            "pendingPrompt.promptId must be non-empty",
            "pendingPrompt.sourceCombatantId must be non-empty",
            "pendingPrompt.depth must be a non-negative integer",
            "pendingPrompt.options must be a non-empty array");

        AssertSingleIssue(s =>
        {
            var prompt = P(s);
            prompt["targetId"] = null;
            s["pendingPrompt"] = prompt;
        }, "pendingPrompt.targetId must be non-empty when present");

        AssertSingleIssue(s =>
        {
            var prompt = P(s);
            prompt["sourcePosition"] = null;
            s["pendingPrompt"] = prompt;
        }, "pendingPrompt.sourcePosition must have integer x and y");

        AssertSingleIssue(s =>
        {
            var prompt = P(s);
            prompt["options"] = new JsonArray();
            s["pendingPrompt"] = prompt;
        }, "pendingPrompt.options must be a non-empty array");

        AssertSingleIssue(s =>
        {
            var prompt = P(s);
            prompt["options"]![0]!["requiresTarget"] = "no";
            s["pendingPrompt"] = prompt;
        }, "pendingPrompt.options[0] must contain optionId/combatantId/actionId/label and boolean requiresTarget");

        AssertSingleIssue(s => s["log"] = new JsonArray { new JsonObject { ["seq"] = 1.5, ["type"] = "x" } },
            "log[0] must contain integer seq and non-empty type");
        AssertSingleIssue(s => s["log"] = new JsonArray { new JsonObject() },
            "log[0] must contain integer seq and non-empty type");

        JsonObject R() => new()
        {
            ["campaignId"] = "snapshot-c",
            ["encounterId"] = "snapshot-e",
            ["outcome"] = "ended",
            ["round"] = 1,
            ["seed"] = 41,
            ["combatants"] = new JsonArray(),
            ["log"] = new JsonArray(),
        };

        AssertSingleIssue(s => s["result"] = null, "result must be an object when present");
        AssertSingleIssue(s =>
        {
            var r = R();
            r.Remove("campaignId");
            s["result"] = r;
        }, "result.campaignId must be non-empty");
        AssertSingleIssue(s =>
        {
            var r = R();
            r["encounterId"] = "other-e";
            s["result"] = r;
        }, "result.encounterId must match snapshot encounterId");
        AssertSingleIssue(s =>
        {
            var r = R();
            r["outcome"] = "victory";
            s["result"] = r;
        }, "result.outcome must be ended or abandoned");
        AssertSingleIssue(s =>
        {
            var r = R();
            r["round"] = -1;
            s["result"] = r;
        }, "result.round must be a non-negative integer");
        AssertSingleIssue(s =>
        {
            var r = R();
            r["seed"] = 1.5;
            s["result"] = r;
        }, "result.seed must be a safe integer");
        AssertSingleIssue(s =>
        {
            var r = R();
            r["combatants"] = new JsonObject();
            s["result"] = r;
        }, "result.combatants must be an array");
        AssertSingleIssue(s =>
        {
            var r = R();
            r["log"] = "x";
            s["result"] = r;
        }, "log must be an array");

        var validResult = ValidSnapshot();
        validResult["result"] = R();
        Assert.Empty(Validate(validResult));

        // Non-string snapshot encounterId must still fail the result match, as TS does
        var nonStringId = ValidSnapshot();
        nonStringId["encounterId"] = 123;
        var r = R();
        r["encounterId"] = "123";
        nonStringId["result"] = r;
        Assert.Equal(
            new[] { "encounterId must be non-empty", "result.encounterId must match snapshot encounterId" },
            Validate(nonStringId));
    }

    [Fact]
    public void Refuses_context_and_grid_errors()
    {
        AssertSingleIssue(s => s.Remove("context"), "context must be an object");

        JsonObject X(JsonObject s) => s["context"]!.AsObject();

        AssertSingleIssue(s => X(s).Remove("campaignId"), "context.campaignId must be non-empty");
        AssertSingleIssue(s => X(s)["chatSessionId"] = null, "context.chatSessionId must be non-empty");
        AssertSingleIssue(s => X(s)["mapInstanceId"] = 1, "context.mapInstanceId must be non-empty");
        AssertSingleIssue(s => X(s).Remove("sourceKind"), "context.sourceKind must be non-empty");
        AssertSingleIssue(s => X(s)["sourceRef"] = null, "context.sourceRef must be non-empty");
        AssertSingleIssue(s => X(s)["status"] = "paused", "context.status is invalid");
        AssertSingleIssue(s => X(s)["policyOutcome"] = null, "context.policyOutcome is invalid");
        AssertSingleIssue(s => X(s)["policyOutcome"] = "win", "context.policyOutcome is invalid");
        AssertSingleIssue(s => X(s)["objectives"] = new JsonObject(), "context.objectives must be an array");
        AssertSingleIssue(s => X(s)["objectives"] = new JsonArray { new JsonObject() },
            "context.objectives[0] must be an object with non-empty type");
        AssertSingleIssue(s => X(s)["objectives"] = new JsonArray { 1 },
            "context.objectives[0] must be an object with non-empty type");
        AssertSingleIssue(s => X(s)["reactionDepth"] = -1,
            "context.reactionDepth must be a non-negative integer");

        JsonObject G(JsonObject s) => X(s)["grid"]!.AsObject();

        AssertSingleIssue(s => X(s).Remove("grid"), "context.grid must be an object");
        AssertSingleIssue(s => G(s)["width"] = 0, "context.grid.width must be an integer between 1 and 200");
        AssertSingleIssue(s => G(s)["width"] = 201, "context.grid.width must be an integer between 1 and 200");
        AssertSingleIssue(s => G(s)["width"] = 1.5, "context.grid.width must be an integer between 1 and 200");
        AssertSingleIssue(s => G(s)["height"] = 0, "context.grid.height must be an integer between 1 and 200");
        AssertSingleIssue(s => G(s)["cellSizeFeet"] = 0, "context.grid.cellSizeFeet must be positive");
        AssertSingleIssue(s => G(s)["diagonalRule"] = "", "context.grid.diagonalRule must be non-empty");
        AssertSingleIssue(s => G(s)["diagonalAlgorithm"] = "manhattan",
            "context.grid.diagonalAlgorithm is unsupported");
        AssertSingleIssue(s => G(s)["cells"] = null, "context.grid.cells must be an object");
        AssertSingleIssue(s => G(s)["cells"] = new JsonObject { ["a"] = new JsonObject { ["x"] = 0.5, ["y"] = 1 } },
            "context.grid.cells[\"a\"] must contain integer x and y");
        AssertSingleIssue(s => G(s)["cells"] = new JsonObject { ["a"] = new JsonObject { ["x"] = 0, ["y"] = 6 } },
            "context.grid.cells[\"a\"] is out of bounds");
        AssertSingleIssue(s => G(s)["cells"] = new JsonObject
            {
                ["a"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["terrain"] = "lava" },
            },
            "context.grid.cells[\"a\"].terrain is unsupported");
        AssertSingleIssue(s => G(s)["cells"] = new JsonObject
            {
                ["a"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["cover"] = "full" },
            },
            "context.grid.cells[\"a\"].cover is unsupported");
        AssertSingleIssue(s => G(s)["terrainCosts"] = null,
            "context.grid.terrainCosts must be an object when present");
        AssertSingleIssue(s => G(s)["terrainCosts"] = new JsonObject { ["lava"] = 1 },
            "context.grid.terrainCosts.lava is invalid");
        AssertSingleIssue(s => G(s)["terrainCosts"] = new JsonObject { ["normal"] = 0 },
            "context.grid.terrainCosts.normal is invalid");
        AssertSingleIssue(s => G(s)["terrainCosts"] = new JsonObject { ["blocked"] = "ok" },
            "context.grid.terrainCosts.blocked is invalid");
    }

    [Fact]
    public void Hostile_shapes_refuse_by_issue_and_never_throw()
    {
        var mutations = new Action<JsonObject>[]
        {
            s => s["profilePin"] = "pin",
            s => s["profilePin"] = 7,
            s => s["combatants"] = "x",
            s => s["combatants"] = new JsonArray { 1 },
            s => s["order"] = new JsonArray { 1 },
            s => s["order"] = new JsonArray { new JsonObject { ["combatantId"] = 1, ["initiative"] = 1 } },
            s => s["processedRequestIds"] = new JsonArray { 1 },
            s => s["processedRequestIds"] = new JsonObject { ["r"] = 1 },
            s => s["pendingPrompt"] = 5,
            s => s["pendingPrompt"] = new JsonObject { ["promptId"] = 1 },
            s => s["pendingPrompt"] = new JsonObject
            {
                ["promptId"] = "p",
                ["trigger"] = "t",
                ["sourceCombatantId"] = "a",
                ["depth"] = 0,
                ["options"] = new JsonArray { 1 },
            },
            s => s["log"] = new JsonArray { 1 },
            s => s["result"] = 5,
            s => s["context"] = "x",
            s => s["context"]!["grid"] = 5,
            s => s["context"]!["grid"]!["cells"] = new JsonArray { 1 },
            s => s["context"]!["grid"]!["cells"] = new JsonObject { ["a"] = 1 },
            s => s["context"]!["grid"]!["cells"] = new JsonObject
            {
                ["a"] = new JsonObject { ["x"] = 0, ["y"] = 0, ["terrain"] = 1, ["cover"] = new JsonArray { 1 } },
            },
            s => s["context"]!["grid"]!["terrainCosts"] = new JsonArray(),
            s => s["combatants"]![0]!["stats"] = 5,
            s => s["combatants"]![0]!["stats"]!["hp"] = 5,
            s => s["combatants"]![0]!["stats"]!["hp"]!["current"] = "10",
            s => s["combatants"]![0]!["pools"] = new JsonArray { 1 },
            s => s["combatants"]![0]!["pools"]!["unitBalances"] = new JsonArray { 1 },
            s => s["combatants"]![0]!["pools"]!["ledgerPools"] = new JsonObject { ["q"] = 1 },
            s => s["combatants"]![0]!["pools"]!["movementPool"] = "x",
            s => s["combatants"]![0]!["pools"]!["statusTrackers"] = new JsonObject { ["a"] = "x" },
            s => s["combatants"]![0]!["appliedChanges"] = new JsonArray { 1 },
            s => s["combatants"]![0]!["character"] = 5,
            s => s["profilePin"]!.AsObject()["contentPins"] = new JsonArray { 1 },
            s => s["contentPins"] = new JsonArray { 1 },
        };

        foreach (var mutate in mutations)
        {
            var snapshot = ValidSnapshot();
            mutate(snapshot);
            var issues = Validate(snapshot);
            Assert.NotEmpty(issues);
        }
    }
}
