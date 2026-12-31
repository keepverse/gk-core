namespace FusionRpg.Core.Emotion;

/// <summary>
/// Emotion engine records ported from snapshot
/// <c>packages/shared/src/features/affect/types.ts</c> (W8 T8.2c-1, U3 observed
/// behaviour). State is a pure function of the event ledger; nothing here stores
/// the derived intensity.
/// </summary>
public sealed record AffectAbout(string Kind, string Id, string Label, string? Aspect = null)
{
    public const string Person = "person";
    public const string Group = "group";
    public const string Place = "place";
    public const string Self = "self";
    public const string Event = "event";
    public const string Idea = "idea";
}

public sealed record AffectCause(string Kind, string? Ref)
{
    public const string Act = "act";
    public const string EventKind = "event";
    public const string State = "state";
    public const string Thought = "thought";
}

/// <summary>One ledger row. <see cref="Birth"/> is fixed at creation, never edited.</summary>
public sealed record AffectEvent(
    string Id,
    string Holder,
    string Kind,
    AffectAbout About,
    AffectCause Cause,
    double Birth,
    long HalfLife,
    long At,
    bool Standing,
    string Source,
    string Rel,
    string Unexp,
    string Agency);

public sealed record LiveEmotion(AffectEvent Event, double I);

public sealed record AffectState(
    string Holder,
    long Turn,
    IReadOnlyList<LiveEmotion> Emotions,
    long Malformed);

public sealed record MoodVector(
    double PadP,
    double PadA,
    double PadD,
    string Octant,
    string Strength);

public sealed record ShownEmotion(
    string Kind,
    string Tier,
    string ShownTier,
    double I,
    AffectAbout About,
    string? CauseRef);

public sealed record AffectPacket(
    string Who,
    MoodVector Mood,
    string Guard,
    IReadOnlyList<ShownEmotion> Emotions,
    long Dropped,
    IReadOnlyList<string> CauseRefs,
    IReadOnlyList<string> Candidates);
