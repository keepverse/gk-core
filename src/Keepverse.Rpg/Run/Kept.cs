using System.Text.Json;
using System.Text.Json.Serialization;

namespace Keepverse.Rpg;

/// <summary>What the parts of the game keep of a run, each under its own id. Nobody else reads it, and what belongs to a
/// part that is not here today is carried along untouched.</summary>
[JsonConverter(typeof(AsObject))]
public sealed class Kept
{
    public static readonly Kept Nothing = new(new Dictionary<string, object>());

    readonly IReadOnlyDictionary<string, object> _by;

    Kept(IReadOnlyDictionary<string, object> by) => _by = by;

    /// <summary>What a part keeps, or null. Ask once when a save is opened and keep the answer: until then it is text.</summary>
    public T? Of<T>(string part) where T : class => _by.GetValueOrDefault(part) switch
    {
        null => null,
        JsonElement text => Read<T>(part, text),
        T known => known,
        var other => throw new InvalidOperationException($"'{part}' keeps a {other.GetType().Name}, not a {typeof(T).Name}"),
    };

    /// <summary>What a part cannot read any more is a broken save like any other, and no reason for anything else to stop.</summary>
    static T Read<T>(string part, JsonElement text) where T : class
    {
        try { return Save.Filled(text.Deserialize<T>(Save.Options) ?? throw new ContentException($"save: what '{part}' keeps is empty")); }
        catch (JsonException e) { throw new ContentException($"save: what '{part}' keeps cannot be read: {e.Message}"); }
    }

    public Kept With(string part, object what) => new(new Dictionary<string, object>(_by, StringComparer.Ordinal) { [part] = what });

    public Kept Without(string part) => _by.ContainsKey(part) ? new(_by.Where(x => x.Key != part).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal)) : this;

    sealed class AsObject : JsonConverter<Kept>
    {
        public override Kept Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
            new(JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(ref reader, options)!.ToDictionary(x => x.Key, x => (object)x.Value, StringComparer.Ordinal));

        public override void Write(Utf8JsonWriter writer, Kept value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach (var (part, what) in value._by.OrderBy(x => x.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(part);
                JsonSerializer.Serialize(writer, what, what.GetType(), options);
            }
            writer.WriteEndObject();
        }
    }
}
