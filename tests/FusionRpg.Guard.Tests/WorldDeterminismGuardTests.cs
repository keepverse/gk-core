using Xunit;
using FusionRpg.Core.Workspace;

namespace FusionRpg.Guard.Tests;

/// <summary>
/// The replayed code reads no wall clock and rolls no unowned dice, and a world AI reads belief, never
/// the world. Neither shows up as a wrong answer in a behaviour test: replays drift apart between
/// machines, or the AI plays suspiciously well.
/// </summary>
public class WorldDeterminismGuardTests
{
    static readonly string[] BannedSymbols =
    {
        "DateTime.Now", "DateTime.UtcNow", "DateTimeOffset.Now", "DateTimeOffset.UtcNow",
        "Environment.TickCount", "Stopwatch", "System.Random", "new Random(", "Random.Shared",
    };

    /// <summary>The one exemption: the clock the injector hands to a live, real-time match.</summary>
    const string SystemEffectClockException = "public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;";

    [Theory]
    [InlineData("World")]
    [InlineData("Battle")]
    [InlineData("Effects")]
    [InlineData("Delve/Attrition")]
    [InlineData("Delve/Events")]
    [InlineData("Delve/Loot")]
    [InlineData("Creatures/Materialise")]
    public void Replayed_code_reads_no_clock_and_rolls_no_unowned_dice(string folder) =>
        ReadsNoClock(CodeLines(Path.Combine("FusionRpg.Core", folder)));

    /// <summary>Every project of the new game is replayed from its commands; only the server stands outside time.</summary>
    [Fact]
    public void The_new_game_reads_no_clock_and_rolls_no_unowned_dice() =>
        ReadsNoClock(Directory.GetDirectories(Sources, "Keepverse.*").Select(Path.GetFileName)
            .Where(project => project != "Keepverse.Server").SelectMany(project => CodeLines(project!)));

    static void ReadsNoClock(IEnumerable<(string Where, string Code)> lines)
    {
        var violations = lines
            .Where(l => l.Code.Trim() != SystemEffectClockException)
            .SelectMany(l => BannedSymbols.Where(l.Code.Contains).Select(b => $"{l.Where} -> {b}"))
            .ToList();

        Assert.True(violations.Count == 0,
            "wall clock or unowned RNG in replayed code:\n" + string.Join("\n", violations));
    }

    [Theory]
    [InlineData("Delve/Attrition", "ElapsedDays")]
    [InlineData("Delve/Events", "ElapsedDays")]
    [InlineData("Delve/Loot", "ElapsedDays")]
    [InlineData("Creatures/Materialise", "Guid.NewGuid")]
    public void A_derived_result_has_no_other_impure_input(string folder, string banned) =>
        Assert.DoesNotContain(CodeLines(Path.Combine("FusionRpg.Core", folder)), l => l.Code.Contains(banned, StringComparison.Ordinal));

    [Fact]
    public void Nothing_under_World_Ai_may_read_the_world_itself() =>
        Assert.DoesNotContain(CodeLines("FusionRpg.Core/World/Ai"), l => l.Code.Contains("WorldState", StringComparison.Ordinal));

    static string Sources => Path.Combine(KeepverseRoots.Core(), "src");

    /// <summary>Every written line below a source folder, without its <c>//</c> comment: prose may name the rule.</summary>
    static List<(string Where, string Code)> CodeLines(string folder)
    {
        var lines = Directory.EnumerateFiles(Path.Combine(Sources, folder), "*.cs", SearchOption.AllDirectories)
            .Where(file => !file.Split(Path.DirectorySeparatorChar).Contains("obj"))
            .SelectMany(file => File.ReadAllLines(file)
                .Select((line, i) => ($"{Path.GetFileName(file)}:{i + 1}", line.Split("//", 2)[0])))
            .ToList();
        Assert.NotEmpty(lines);
        return lines;
    }
}
