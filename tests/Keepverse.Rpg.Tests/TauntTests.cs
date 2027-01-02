using Keepverse.Actor;
using Xunit;

namespace Keepverse.Rpg.Tests;

/// <summary>Whoever draws the enemy on is struck in place of somebody they would rather have struck.</summary>
public sealed class TauntTests
{
    [Fact]
    public void The_enemy_strikes_who_draws_it_on()
    {
        const string Coward = "{\"number\": \"flees\", \"op\": \"flat\", \"amount\": 50}";
        string? Struck(int taunt)
        {
            var rules = Small.With(Array.Empty<IActorPart>(), ("species", Coward, $"{{\"number\": \"taunt\", \"op\": \"flat\", \"amount\": {taunt}}}"));
            var c = rules.Content;
            var hero = Build.Of(c, "Hero", "kin.root", 1, new Dictionary<string, int> { ["red"] = 1, ["blue"] = 1 }, Array.Empty<string>(), new[] { Small.Item("club") });
            // Two of a kind beside one enemy, but for what draws it on; the other stands first.
            var s = Battle.Start(rules, new BattleSetup(4, new Placed[] { new("hero", hero, new(-4, 0)), new("first", Build.Stack(c, "foe.post", 1, 1, Side.Warband, hero), new(0, 1)), new("draws", Build.Stack(c, "foe.coward", 1, 1, Side.Warband, hero), new(1, 0)) },
                new Placed[] { new("foe-1", Build.Stack(c, "foe.post", 1, 1, Side.Enemy), default) }, new Dictionary<Hex, string>(), Array.Empty<string>(), Array.Empty<Arrival>())).State;
            for (var n = 0; n < 8; n++)
            {
                var step = Battle.Apply(s, BattleCommand.End);
                if (step.Events.OfType<Hit>().FirstOrDefault(h => h.By == "foe-1") is { } hit) return hit.Actor;
                s = step.State;
            }
            return null;
        }
        Assert.Equal(("first", "draws"), (Struck(0), Struck(50)));
    }
}
