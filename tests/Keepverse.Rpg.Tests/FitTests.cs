using Xunit;

namespace Keepverse.Rpg.Tests;

public sealed class FitTests
{
    [Fact]
    public void What_each_part_gives_is_found_again_in_noisy_sums_and_the_error_is_honest()
    {
        var dice = new Random(3);
        var worth = new Dictionary<string, double> { ["a"] = 0.3, ["b"] = -0.2, ["c"] = 0, ["d"] = 0.1 };
        var (inside, all) = (0, 0);
        for (var again = 0; again < 40; again++)
        {
            var rows = Enumerable.Range(0, 400).Select(_ =>
            {
                var there = worth.Keys.Where(_ => dice.Next(2) == 0).Append("always").ToDictionary(k => k, _ => 1.0);
                return ((IReadOnlyDictionary<string, double>)there, 0.5 + there.Keys.Sum(k => worth.GetValueOrDefault(k)) + dice.NextDouble() - 0.5);
            }).ToArray();
            var fit = new Fit(rows);
            foreach (var (id, real) in worth)
            {
                var (value, error) = fit.Of(new[] { (id, 1.0) });
                Assert.InRange(value, real - 0.15, real + 0.15);
                all++;
                if (Math.Abs(value - real) <= 1.96 * error) inside++;
            }
        }
        Assert.InRange(inside / (double)all, 0.88, 1);
    }
}
