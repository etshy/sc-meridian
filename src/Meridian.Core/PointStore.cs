using System.Text.Json;
namespace Meridian.Core;

public sealed record SavedPoint(Guid Id, string Name, string Category, string Note, Vec3 Local, bool Estimated, DateTimeOffset CreatedAt);

/// <summary>Personal points in a JSON file, with a copy of the previous version.</summary>
public sealed class PointStore(string path)
{
    static readonly JsonSerializerOptions Options = new() { WriteIndented = true, IgnoreReadOnlyProperties = true };
    readonly string _backup = Path.ChangeExtension(path, ".bak.json");

    public bool RestoredFromBackup { get; private set; }

    /// <exception cref="InvalidDataException">The file and its copy are both damaged; neither is modified.</exception>
    public IReadOnlyList<SavedPoint> Load()
    {
        RestoredFromBackup = false;
        if (!File.Exists(path) && !File.Exists(_backup)) return [];
        if (TryRead(path) is { } points) return points;
        if (TryRead(_backup) is { } old) { RestoredFromBackup = true; return old; }
        throw new InvalidDataException($"Unreadable points: {path}");
    }

    public void Save(IReadOnlyList<SavedPoint> points)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        using (var s = new FileStream(temp, FileMode.Create)) { JsonSerializer.Serialize(s, points, Options); s.Flush(flushToDisk: true); }
        // A damaged file must not overwrite the good copy.
        if (TryRead(path) is not null) File.Replace(temp, path, _backup);
        else File.Move(temp, path, overwrite: true);
    }

    /// <summary>An antivirus or a backup may hold the file for a moment.</summary>
    static string ReadPatiently(string file)
    {
        for (var attempt = 0; ; attempt++)
            try { return File.ReadAllText(file); }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100); }
    }

    static List<SavedPoint>? TryRead(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var points = JsonSerializer.Deserialize<List<SavedPoint>>(ReadPatiently(file), Options);
            return points is null || points.Any(p => p?.Name is null || p.Category is null || p.Note is null) ? null : points;
        }
        catch (JsonException) { return null; }
    }
}
