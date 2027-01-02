namespace Keepverse.World;

/// <summary>Whoever walks over the land by night leaves tracks. They are true, they have a direction and an age, and they fade.
/// This system hears who trod where and knows nothing else about them.</summary>
public sealed class Signs : IWorldPart
{
    /// <summary>What a system tells for every hex somebody of its own has crossed, and of what kind they are, for by morning they may
    /// be gone: <see cref="Way"/> is where they went on to.</summary>
    public const string Trod = "trod";

    readonly WorldContent _content;

    public Signs(WorldContent content) => _content = content;

    public string Id => "signs";

    public void Morning(Door door, string because)
    {
        var (w, grid) = (door.World, door.World.Page.Grid);
        foreach (var old in w.Of(Kinds.Sign).Where(s => w.Day - s.Since >= _content.Tuning.SignDays).ToArray()) door.Through(Hand.Sim, Id, new Change.Take(old.Id));
        // The newest lie on top; nothing stays on stone or water, where nobody can read it.
        foreach (var t in door.Told.Where(t => t.What == Trod && t.Day == w.Day - 1).ToArray())
        {
            if ((t.Whom ?? door.World.Find(t.Who)?.What) is not { } what || !Land.GroundAt(_content, door.World, t.At).Tracks) continue;
            var id = FormattableString.Invariant($"sign-{t.At}");
            if (door.World.Find(id) is not null) door.Through(Hand.Sim, Id, new Change.Take(id));
            door.Through(Hand.Sim, Id, new Change.Put(new(id, Kinds.Sign, what, t.At, new Dictionary<string, int>(t.Numbers), null, w.Day)));
        }
    }
}
