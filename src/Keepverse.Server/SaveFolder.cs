namespace Keepverse.Server;

/// <summary>One file per save. A save is replaced whole, so a crash leaves the old one or the new one.</summary>
public sealed class SaveFolder
{
    readonly string _path;

    public SaveFolder(string path) => _path = Directory.CreateDirectory(path).FullName;

    public IReadOnlyList<string> Ids() => Directory.EnumerateFiles(_path, "*.json")
        .OrderByDescending(File.GetLastWriteTimeUtc).Select(f => Path.GetFileNameWithoutExtension(f)!).ToList();

    public string? Read(string id) => File.Exists(FileOf(id)) ? File.ReadAllText(FileOf(id)) : null;

    public void Write(string id, string json)
    {
        var next = FileOf(id) + ".next";
        File.WriteAllText(next, json);
        File.Move(next, FileOf(id), overwrite: true);
    }

    /// <summary>An id names a file here and nothing else: letters and digits only.</summary>
    string FileOf(string id) => id.Length is > 0 and <= 40 && id.All(char.IsAsciiLetterOrDigit)
        ? Path.Combine(_path, id + ".json")
        : throw new BadHttpRequestException("that is not a save");
}
