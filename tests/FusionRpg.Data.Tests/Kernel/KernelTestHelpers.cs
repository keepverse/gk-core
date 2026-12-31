using System.Text.Json.Nodes;
using FusionRpg.Data.Kernel;

namespace FusionRpg.Data.Tests.Kernel;

/// <summary>
/// Test seams mirroring blueprint `data-engine/test/helpers.ts` +
/// `src/fixture-kind.ts`. The fixture kind is test-only surface (not ported
/// as product code in W2); the settable clock drives lease expiry tests.
/// </summary>
internal static class KernelTestSeams
{
    public const string FixtureKind = "fixture.note";
    public const string FixtureOwner = "fixture";

    public static KindDefinition FixtureNoteKind() => new(FixtureKind, FixtureOwner, 1, ValidateFixture);

    static IReadOnlyList<string>? ValidateFixture(JsonNode? data, KindValidationContext ctx)
    {
        if (data is not JsonObject)
            return ["payload must be an object"];
        var issues = new List<string>();
        var title = data["title"];
        if (title is null || title.GetValueKind() != System.Text.Json.JsonValueKind.String ||
            string.IsNullOrWhiteSpace(title.GetValue<string>()))
        {
            issues.Add("title must be a non-empty string");
        }
        if (data["body"] is not null && data["body"]!.GetValueKind() != System.Text.Json.JsonValueKind.String)
            issues.Add("body must be a string");
        if (data["count"] is not null)
        {
            var count = data["count"]!;
            if (count.GetValueKind() != System.Text.Json.JsonValueKind.Number ||
                !count.GetValue<double>().Equals(Math.Truncate(count.GetValue<double>())) ||
                count.GetValue<double>() < 0)
            {
                issues.Add("count must be a non-negative integer");
            }
        }
        return issues;
    }

    public static DataKernel Open(string path, KernelClock? clock = null, IEnumerable<KindDefinition>? kinds = null) =>
        new(new DataKernelOptions
        {
            Path = path,
            Clock = clock,
            Kinds = kinds ?? [FixtureNoteKind()],
        });

    public static JsonObject NoteData(string title) => new() { ["title"] = title };

    public static string Hash(JsonNode? value) => CanonicalJson.ComputeIntentHash(value);

    public static CommitRequest PutNote(string id, string title, long expectedRevision, string requestId,
        IReadOnlyList<RecordRef>? refs = null, IReadOnlyList<OutboxEventInput>? outbox = null)
    {
        var intent = new JsonObject
        {
            ["requestId"] = requestId,
            ["id"] = id,
            ["title"] = title,
            ["expectedRevision"] = expectedRevision,
        };
        return new CommitRequest(
            FixtureOwner,
            requestId,
            Hash(intent),
            [new PutOperation(FixtureKind, id, 1, NoteData(title), expectedRevision, refs)],
            outbox);
    }
}

internal sealed class KernelTempDir : IDisposable
{
    public string Dir { get; }

    public KernelTempDir()
    {
        Dir = Path.Combine(Path.GetTempPath(), "gk-data-kernel-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Dir);
    }

    public string Db(string name) => Path.Combine(Dir, name);

    public void Dispose()
    {
        try { Directory.Delete(Dir, recursive: true); }
        catch (IOException ex)
        {
            // Handle still flushing; temp cleanup is best-effort, but trace it instead of an
            // empty/comment-only catch (substrate guard swallowed-delete).
            Console.Error.WriteLine($"kernel temp cleanup (io) failed for {Dir}: {ex.Message}");
        }
        catch (UnauthorizedAccessException ex)
        {
            Console.Error.WriteLine($"kernel temp cleanup (access) failed for {Dir}: {ex.Message}");
        }
    }
}

/// <summary>Settable millisecond clock (blueprint `makeClock`).</summary>
internal sealed class KernelTestClock(long startMs)
{
    long _now = startMs;

    public long Now() => _now;
    public void Advance(long ms) => _now += ms;
    public void Set(long ms) => _now = ms;
}
