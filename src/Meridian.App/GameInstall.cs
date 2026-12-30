using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Meridian.App;

/// <summary>Location of the game: the folder that contains Data.p4k.</summary>
public static partial class GameInstall
{
    public const string Archive = "Data.p4k";
    public const string UnknownBuild = "unknown";
    const int MaxDepth = 4;

    /// <summary>Game folder from what the user picked: LIVE, StarCitizen, or the launcher's folder. Null if Data.p4k is not there.</summary>
    public static string? Resolve(string folder) =>
        new[] { folder, Path.Combine(folder, "LIVE"), Path.Combine(folder, "StarCitizen", "LIVE") }.FirstOrDefault(f => File.Exists(Path.Combine(f, Archive)));

    /// <summary>Last folder mentioned in the RSI launcher log. Instant, unlike <see cref="Detect"/>.</summary>
    public static string? FromLauncher() => FromLogs(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "rsilauncher", "logs"));

    /// <summary>Launcher log, then a "StarCitizen" folder on any fixed drive, whatever the folders above it are called. Can take 20 s on hard drives: keep it off the UI thread.</summary>
    public static string? Detect(CancellationToken stop = default) =>
        FromLauncher() ?? Search([.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name)], stop);

    /// <summary>All drives at once, level by level: a shallow install is found before any drive is fully listed. Links are not followed.</summary>
    internal static string? Search(IReadOnlyList<string> roots, CancellationToken stop = default)
    {
        var levels = roots.Select(r => new List<string> { r }).ToArray(); var found = new string?[roots.Count];
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            Parallel.For(0, roots.Count, i => (found[i], levels[i]) = SearchLevel(levels[i], stop));
            stop.ThrowIfCancellationRequested();
            if (found.FirstOrDefault(f => f is not null) is { } first) return first;
        }
        return null;
    }

    static (string? Found, List<string> Next) SearchLevel(List<string> level, CancellationToken stop)
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows); var next = new List<string>();
        var options = new EnumerationOptions { IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var folder in level)
        {
            if (stop.IsCancellationRequested) break;
            try
            {
                foreach (var child in Directory.EnumerateDirectories(folder, "*", options))
                {
                    if (Path.GetFileName(child).Equals("StarCitizen", StringComparison.OrdinalIgnoreCase) && Resolve(child) is { } found) return (found, next);
                    if (!child.Equals(windows, StringComparison.OrdinalIgnoreCase)) next.Add(child);
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        return (null, next);
    }

    internal static string? FromLogs(string folder)
    {
        try
        {
            if (!Directory.Exists(folder)) return null;
            foreach (var log in new DirectoryInfo(folder).GetFiles("*.log").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                using var s = new StreamReader(new FileStream(log.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
                foreach (var path in LivePath().Matches(s.ReadToEnd()).Select(m => m.Value.Replace(@"\\", @"\")).Reverse().Distinct())
                    if (Resolve(path) is { } found) return found;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return null;
    }
    [GeneratedRegex("""[A-Za-z]:\\[^/:*?"<>|\r\n]*?StarCitizen\\{1,2}LIVE(?![\w-])""", RegexOptions.IgnoreCase)] private static partial Regex LivePath();

    /// <summary>Game version; "unknown" if it cannot be read.</summary>
    public static string Build(string? folder) => (folder is null ? null : ReadBuild(folder)) ?? UnknownBuild;

    /// <summary>Version read from build_manifest.id in the game folder, or null.</summary>
    public static string? ReadBuild(string folder)
    {
        try
        {
            var file = Path.Combine(folder, "build_manifest.id");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            return doc.RootElement.GetProperty("Data").GetProperty("Version").GetString();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException) { return null; }
    }
}
