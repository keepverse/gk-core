using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Keepverse.Balance;

/// <summary>Whether the rules still do exactly what they did: the same fights, blow by blow. For a change that is meant to change nothing,
/// write before it and compare after it.</summary>
static class Fingerprint
{
    /// <summary>One line for each fight: what it was, and a hash of everything that happened in it.</summary>
    public static IReadOnlyList<string> Of(RpgRules rules, int fights, int cores)
    {
        var lines = new ConcurrentDictionary<int, string>();
        Parallel.For(1, fights + 1, new ParallelOptions { MaxDegreeOfParallelism = cores }, n =>
        {
            var dice = new Random(n);
            var hero = Draft.Random(rules, 1 + n % 10, dice);
            var (game, run) = (new Run(rules), hero.Run(rules, (ulong)n * 7919));
            var offer = run.Offers[n % run.Offers.Count];
            run = game.Take(run, offer.Id).Run;
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var orders = 0;
            while (run.Live!.Outcome == Outcome.None)
            {
                var legal = Keepverse.Rpg.Battle.Legal(run.Live);
                // Good play, bad play and auto play come to different corners of the rules.
                var order = (n % 3) switch { 0 => Greedy.Choose(run.Live), 1 => legal[dice.Next(legal.Count)], _ => BattleCommand.Auto };
                var step = game.Act(run, order);
                foreach (var e in step.Events) hash.AppendData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize<object>(e)));
                (run, orders) = (step.Run, orders + 1);
            }
            lines[n] = $"{n} {hero.Species} L{hero.Level} {offer.Kind} {orders} {run.Live.Outcome} {Convert.ToHexString(hash.GetHashAndReset())[..16]}";
        });
        return lines.OrderBy(x => x.Key).Select(x => x.Value).ToArray();
    }
}
