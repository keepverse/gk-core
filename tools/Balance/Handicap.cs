using Keepverse.Actor;

namespace Keepverse.Balance;

/// <summary>Makes every enemy stronger or weaker by the same share, half of it health and half of it blows. It comes in as one
/// more contributor, so the rules know nothing of it.</summary>
/// <param name="strength">1 leaves them as the contract drew them.</param>
sealed class Handicap(double strength) : IActorPart
{
    public string Id => "handicap";

    public IContributor<Subject> Contributor(RpgContent content, Func<Subject, ResolvedActor> resolve) => new Giver(strength);

    sealed class Giver(double strength) : IContributor<Subject>
    {
        static readonly Contributed None = Contributed.Nothing("fights as it is");
        readonly double _more = 100 * (Math.Sqrt(strength) - 1);

        public string Id => "handicap";

        public Contributed From(Subject s) => s.Build.Side != Side.Enemy || _more == 0 ? None : Contributed.Of(
            new[] { "hp", "damage" }.Select(channel => new Contribution(Id, new Gift.Number(channel, Op.More, _more, TagSet.Any), Need.None)), "");
    }
}
