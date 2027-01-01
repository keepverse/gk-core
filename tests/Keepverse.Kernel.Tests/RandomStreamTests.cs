using Xunit;

namespace Keepverse.Kernel.Tests;

public class RandomStreamTests
{
    /// <summary>Saves and replays of both games depend on these numbers. A change here is a new kind of save.</summary>
    [Fact]
    public void The_numbers_never_change()
    {
        var s = new RandomStream(42);
        Assert.Equal(new[] { 1546998764402558742UL, 6990951692964543102UL, 12544586762248559009UL, 17057574109182124193UL }, new[] { s.Next(), s.Next(), s.Next(), s.Next() });
    }

    [Fact]
    public void One_name_one_stream()
    {
        ulong[] Draw(string name) { var s = RandomStream.Of(7, name); return new[] { s.Next(), s.Next(), s.Next() }; }
        Assert.Equal(Draw("weather/3"), Draw("weather/3"));
        Assert.NotEqual(Draw("weather/3"), Draw("weather/4"));
    }

    [Fact]
    public void Picks_are_distinct_and_even()
    {
        var s = RandomStream.Of(1, "picks");
        Assert.Equal(new[] { 1, 2, 3 }, s.Pick(new[] { 1, 2, 3 }, 9).OrderBy(n => n));
        var times = new int[6];
        for (var i = 0; i < 60000; i++) times[s.Below(6)]++;
        Assert.All(times, n => Assert.InRange(n, 9600, 10400));
    }
}
