using FusionRpg.Core.WorldSim;
using Xunit;

namespace FusionRpg.Core.Tests.WorldSim;

/// <summary>
/// W8 T8.3-3a parity with snapshot <c>shared/features/ext/mode.ts</c> (242 lines) and
/// <c>ext/state-machine.service.ts</c>. Golden vectors executed from snapshot TS under
/// Node 25 (U3; snapshot has no tests).
/// </summary>
public class ModeModelTests
{
    static ModeOverlay Overlay(string id) => ModeModel.BuiltinOverlays.First(o => o.Id == id);

    [Fact]
    public void Transitions_and_state_machine_match_golden()
    {
        Assert.Equal(new[] { "exploration", "dialogue", "combat", "travel_rest", "intimacy" }, ModeModel.GameActiveStates.ToArray());
        var invalid = new List<(string, string)>();
        foreach (var from in ModeModel.GameActiveStates)
        foreach (var to in ModeModel.GameActiveStates)
        {
            if (!ModeModel.ValidModeTransition(from, to)) invalid.Add((from, to));
            Assert.True(StateMachine.IsValidTransition(from, to));
        }
        Assert.Equal(new[] { ("travel_rest", "intimacy") }, invalid.ToArray());
        Assert.False(ModeModel.ValidModeTransition("bogus", "combat"));
        Assert.False(ModeModel.ValidModeTransition("combat", "bogus"));
        Assert.True(ModeModel.ValidModeTransition("combat", "combat"));
        Assert.False(ModeModel.ValidModeTransition("bogus", "bogus"));

        Assert.True(StateMachine.IsValidTransition("travel_rest", "intimacy", mode: false));
        Assert.False(StateMachine.IsValidTransition("travel_rest", "intimacy", mode: true));
        Assert.True(StateMachine.IsValidTransition("exploration", "combat", mode: true));
        Assert.False(StateMachine.IsValidTransition("bogus", "combat", mode: true));
        Assert.Equal("combat", StateMachine.ValidateTransition("exploration", "combat", mode: true));
        var error = Assert.Throws<InvalidOperationException>(() => StateMachine.ValidateTransition("travel_rest", "intimacy", mode: true));
        Assert.Equal("Invalid game state transition: travel_rest → intimacy", error.Message);
    }

    [Fact]
    public void Legal_and_blocked_verbs_apply_base_overlays_exits_and_presence()
    {
        var captive = Overlay("captive");
        var wounded = Overlay("wounded");
        var secluded = Overlay("secluded");
        var restrained = Overlay("restrained");

        Assert.Equal(new[] { "look", "move", "open", "rest", "take", "talk", "use", "wait" },
            ModeModel.LegalVerbs("exploration", Array.Empty<ModeOverlay>(), "gate").ToArray());
        Assert.Empty(ModeModel.LegalVerbs("exploration", Array.Empty<ModeOverlay>(), ""));
        Assert.Equal(new[] { "bargain", "comply", "demand_release", "halt", "look", "open", "plan_escape", "resist", "rest", "take", "talk", "use", "wait" },
            ModeModel.LegalVerbs("exploration", new[] { captive }, "gate").ToArray());
        Assert.Equal(new[] { "bind_wound", "endure", "halt", "look", "rest", "wait" },
            ModeModel.LegalVerbs("exploration", new[] { wounded }, "gate",
                new ObjectPresence { HasDoor = false, HasUsable = false, HasPerson = false, HasMovable = false }).ToArray());
        Assert.Equal(new[] { "ask", "demand_release", "endSeclusion", "halt", "say" },
            ModeModel.LegalVerbs("dialogue", new[] { captive, secluded }, "gate",
                new ObjectPresence { Verbs = new[] { "say", "ask", "halt", "demand_release" } }).ToArray());
        Assert.Empty(ModeModel.LegalVerbs("bogus", Array.Empty<ModeOverlay>(), "x"));
        Assert.Equal(new[] { "look", "move", "open", "rest", "take", "use", "wait" },
            ModeModel.LegalVerbs("exploration", Array.Empty<ModeOverlay>(), "gate",
                new ObjectPresence { Objects = new Dictionary<string, bool> { ["move"] = true, ["talk"] = false } }).ToArray());
        Assert.Equal(new[] { "open" },
            ModeModel.LegalVerbs("exploration", Array.Empty<ModeOverlay>(), "",
                new ObjectPresence { Objects = new Dictionary<string, bool> { ["open"] = true } }).ToArray());

        Assert.Empty(ModeModel.BlockedVerbs("exploration", Array.Empty<ModeOverlay>(), "gate"));
        Assert.Equal(new[] { new BlockedVerb("move", "captive") },
            ModeModel.BlockedVerbs("exploration", new[] { captive, wounded }, "gate").ToArray());
        Assert.Equal(new[] { new BlockedVerb("move", "captive") },
            ModeModel.BlockedVerbs("exploration", new[] { captive, wounded }, "",
                new ObjectPresence { Objects = new Dictionary<string, bool> { ["move"] = true, ["halt"] = true } }).ToArray());
        Assert.Empty(ModeModel.BlockedVerbs("dialogue", new[] { restrained }, "gate"));

        var view = ModeModel.ModeViewFor("exploration", new[] { captive }, "gate", "on-trigger");
        Assert.Equal(new[] { "bargain", "comply", "demand_release", "halt", "look", "open", "plan_escape", "resist", "rest", "take", "talk", "use", "wait" }, view.Allowed.ToArray());
        Assert.Equal(new[] { new BlockedVerb("move", "captive") }, view.Blocked.ToArray());
        Assert.Equal(new[] { "demand_release", "halt" }, view.Exits.ToArray());
        Assert.Equal(("exploration", "on-trigger"), (view.Base, view.Cadence));
        Assert.Equal(new[] { "captive" }, view.Overlays.ToArray());

        var combatView = ModeModel.ModeViewFor("combat", new[] { wounded, captive }, "gate", "hybrid",
            new ObjectPresence { HasDoor = false });
        Assert.Equal(new[] { "bargain", "bind_wound", "comply", "defend", "demand_release", "endure", "halt", "plan_escape", "resist", "yield" },
            combatView.Allowed.ToArray());
        Assert.Equal(new[] { new BlockedVerb("attack", "wounded"), new BlockedVerb("flee", "captive"), new BlockedVerb("move", "captive") },
            combatView.Blocked.ToArray());
        Assert.Equal(new[] { "demand_release", "halt" }, combatView.Exits.ToArray());
        Assert.Equal(new[] { "wounded", "captive" }, combatView.Overlays.ToArray());
    }

    [Fact]
    public void Overlay_issues_and_mode_port_match_golden()
    {
        Assert.Empty(ModeModel.OverlayIssues(ModeModel.BuiltinOverlays));
        Assert.Equal(new[] { "x: exits must not be empty" },
            ModeModel.OverlayIssues(new[] { new ModeOverlay { Id = "x", Exits = Array.Empty<string>() } }).ToArray());
        Assert.Equal(new[] { "x: duplicate exits" },
            ModeModel.OverlayIssues(new[] { new ModeOverlay { Id = "x", Exits = new[] { "go", "go" } } }).ToArray());
        Assert.Equal(new[] { "a: conflicts with b is one-sided" },
            ModeModel.OverlayIssues(new[]
            {
                new ModeOverlay { Id = "a", Exits = new[] { "go" }, Conflicts = new[] { "b" } },
                new ModeOverlay { Id = "b", Exits = new[] { "stay" } },
            }).ToArray());
        Assert.Empty(ModeModel.OverlayIssues(new[]
        {
            new ModeOverlay
            {
                Id = "a", Exits = new[] { "go" },
                Profile = new SituationProfileLike(new[] { new SituationRouteLike("r1", "go") }),
            },
        }));
        Assert.Empty(ModeModel.OverlayIssues(new[]
        {
            new ModeOverlay
            {
                Id = "a", Exits = new[] { "go" },
                Profile = new SituationProfileLike(new[] { new SituationRouteLike("r1", "go"), new SituationRouteLike("r2", "go") }),
            },
        }).Where(i => i.Contains("profile.routes") == false).ToArray());

        var partialLibrary = new[] { new ActionLibraryRef(Id: "move"), new ActionLibraryRef(Action: "wait") };
        var partialIssues = ModeModel.OverlayIssues(ModeModel.BuiltinOverlays, partialLibrary);
        Assert.Contains("verb \"act\" is not a registered action", partialIssues);
        Assert.DoesNotContain("verb \"move\" is not a registered action", partialIssues);
        Assert.DoesNotContain("verb \"wait\" is not a registered action", partialIssues);
        Assert.Equal(37, partialIssues.Count);

        var allVerbs = ModeModel.BaseVerbs.Values.SelectMany(v => v)
            .Concat(ModeModel.BuiltinOverlays.SelectMany(o => o.Allows.Concat(o.Exits)))
            .Distinct()
            .Select(v => new ActionLibraryRef(Id: v))
            .ToArray();
        Assert.Empty(ModeModel.OverlayIssues(ModeModel.BuiltinOverlays, allVerbs));

        var port = new ModePort(new ModePortInput
        {
            Base = "exploration", Overlays = Array.Empty<ModeOverlay>(), Cadence = "every-action", Place = "gate",
            Presence = new ObjectPresence { HasDoor = false },
        });
        Assert.Equal("exploration", port.Base());
        Assert.Empty(port.Overlays());
        Assert.Equal("every-action", port.Cadence());
        Assert.Equal(new[] { "look", "move", "rest", "take", "talk", "use", "wait" }, port.LegalVerbs("gate").ToArray());
        Assert.Empty(port.BlockedVerbs("gate"));

        Assert.Equal(new ModeOpResult(false, "empty_cause_ref"), port.EnterOverlay("captive", Array.Empty<string>()));
        Assert.Equal(new ModeOpResult(false, "bad_proposal", "unknown overlay nope"), port.EnterOverlay("nope", new[] { "m1" }));
        Assert.True(port.EnterOverlay("captive", new[] { "m1" }).Ok);
        var after = Assert.Single(port.Overlays());
        Assert.Equal("captive", after.Id);
        Assert.Equal(new[] { "comply", "resist", "bargain", "plan_escape" }, after.Allows.ToArray());
        Assert.True(port.EnterOverlay("captive", new[] { "m2" }).Ok);
        Assert.True(port.EnterOverlay("wounded", new[] { "m2" }).Ok); // builtins declare no mutual conflicts
        Assert.Equal(new[] { "bargain", "bind_wound", "comply", "demand_release", "endure", "halt", "look", "plan_escape", "resist", "rest", "take", "talk", "use", "wait" },
            port.LegalVerbs("gate").ToArray());
        Assert.Equal(new ModeOpResult(false, "bad_proposal", "not an exit verb"), port.LeaveOverlay("captive", "move"));
        Assert.True(port.LeaveOverlay("wounded", "halt").Ok);
        Assert.True(port.LeaveOverlay("captive", "demand_release").Ok);
        Assert.Empty(port.Overlays());

        var custom = new ModeOverlay
        {
            Id = "a", Allows = new[] { "x" }, Forbids = Array.Empty<string>(), Exits = new[] { "go" }, Conflicts = new[] { "b" },
        };
        var port2 = new ModePort(new ModePortInput
        {
            Base = "exploration", Overlays = new[] { custom }, Cadence = "on-trigger", Place = "gate",
        });
        Assert.True(port2.EnterOverlay("wounded", new[] { "m1" }).Ok);
        Assert.Equal(new[] { "a", "wounded" }, port2.Overlays().Select(o => o.Id).ToArray());
    }
}
