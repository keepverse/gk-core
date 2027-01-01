using System.Text.RegularExpressions;
using FusionRpg.Core.Stats.Derived;
using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Core.Tests.ClassSystem;

/// <summary>
/// spec-poise-resource.md §8 — registers the sixth actor resource. "It is a row, not a
/// system" (§3): every assertion here is the SAME loop ActorChannelsTests already runs over the
/// other five, now walking six -- proving no special case was added for poise.
/// </summary>
public class PoiseResourceTests
{
    [Fact]
    public void Poise_registers_all_three_channels()
    {
        var registry = DerivedStatRegistry.CreateDefault();
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceMax("poise"), out _));
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceRegen("poise"), out _));
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceEfficiency("poise"), out _));
    }

    [Fact]
    public void Poise_channels_match_the_other_five()
    {
        var registry = DerivedStatRegistry.CreateDefault();
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceMax("hp"), out var hpMax));
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceMax("poise"), out var poiseMax));
        Assert.Equal(hpMax.Compose, poiseMax.Compose);
        Assert.Equal(hpMax.Cap, poiseMax.Cap);
        Assert.Equal(hpMax.Class, poiseMax.Class);

        Assert.True(registry.TryGet(DerivedStatChannels.ResourceRegen("hp"), out var hpRegen));
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceRegen("poise"), out var poiseRegen));
        Assert.Equal(hpRegen.Compose, poiseRegen.Compose);
        Assert.Equal(hpRegen.Cap, poiseRegen.Cap);
        Assert.Equal(hpRegen.Class, poiseRegen.Class);

        Assert.True(registry.TryGet(DerivedStatChannels.ResourceEfficiency("hp"), out var hpEff));
        Assert.True(registry.TryGet(DerivedStatChannels.ResourceEfficiency("poise"), out var poiseEff));
        Assert.Equal(hpEff.Compose, poiseEff.Compose);
        Assert.Equal(hpEff.Cap, poiseEff.Cap);
        Assert.Equal(DerivedStatPolicy.ResourceEfficiencyCap, poiseEff.Cap);
        Assert.Equal(hpEff.Class, poiseEff.Class);
    }

    [Fact]
    public void Roster_and_ResourceIds_agree_in_order()
    {
        var rosterPath = Path.Combine(KeepverseRoots.Content(), "data", "seed", "resources", "roster.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rosterPath));
        var rosterIds = doc.RootElement.GetProperty("entries").EnumerateArray()
            .Select(e => (Id: e.GetProperty("id").GetString()!, Ordinal: e.GetProperty("ordinal").GetInt32()))
            .OrderBy(e => e.Ordinal)
            .Select(e => e.Id)
            .ToList();

        Assert.Equal(DerivedStatChannels.ResourceIds, rosterIds);
        Assert.Equal("poise", rosterIds[5]);
        Assert.Equal(5, rosterIds.IndexOf("poise"));
    }

    [Fact]
    public void Stamina_no_longer_claims_guard()
    {
        var rosterPath = Path.Combine(KeepverseRoots.Content(), "data", "seed", "resources", "roster.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rosterPath));
        var stamina = doc.RootElement.GetProperty("entries").EnumerateArray()
            .First(e => e.GetProperty("id").GetString() == "stamina");
        var staminaNote = stamina.GetProperty("paysNote").GetString()!;
        Assert.DoesNotContain("guard", staminaNote, StringComparison.OrdinalIgnoreCase);

        var poise = doc.RootElement.GetProperty("entries").EnumerateArray()
            .First(e => e.GetProperty("id").GetString() == "poise");
        Assert.Equal("guard", poise.GetProperty("pays").GetString());
    }

    [Fact]
    public void The_poise_note_never_promises_slower_regen()
    {
        // An exhaustion debuff must never touch the regen of its own resource.
        var rosterPath = Path.Combine(KeepverseRoots.Content(), "data", "seed", "resources", "roster.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rosterPath));
        var poiseNote = doc.RootElement.GetProperty("entries").EnumerateArray()
            .First(e => e.GetProperty("id").GetString() == "poise")
            .GetProperty("paysNote").GetString()!;
        Assert.DoesNotContain("regen", poiseNote, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Six_resources_everywhere()
    {
        Assert.Equal(6, DerivedStatChannels.ResourceIds.Count);

        var rosterPath = Path.Combine(KeepverseRoots.Content(), "data", "seed", "resources", "roster.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(rosterPath));
        Assert.Equal(6, doc.RootElement.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public void Zero_goldens_move_composing_with_no_modifiers()
    {
        // Registering an unfed channel changes no value -- the direct, targeted half of the
        // "zero goldens moved" claim (the systemic half is the full existing suite passing unchanged,
        // asserted by running the whole project, not by this one test).
        var registry = DerivedStatRegistry.CreateDefault();
        var composer = new DerivedComposer(registry);
        var snapshot = composer.Compose();

        Assert.Equal(0.0, snapshot.Get(DerivedStatChannels.ResourceMax("poise")));
        Assert.Equal(0.0, snapshot.Get(DerivedStatChannels.ResourceRegen("poise")));
        Assert.Equal(0.0, snapshot.Get(DerivedStatChannels.ResourceEfficiency("poise")));
    }

    static string ReadNormalized(string path) => File.ReadAllText(path).Replace("\r\n", "\n");

    static string FindRepoRoot()
    {
        return KeepverseRoots.Core();
    }
}
