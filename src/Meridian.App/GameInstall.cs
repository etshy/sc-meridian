using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
namespace Meridian.App;

/// <summary>Location of the game: the folder that contains Data.p4k.</summary>
public static partial class GameInstall
{
    public const string Archive = "Data.p4k";
    public const string UnknownBuild = "unknown";
    // "Jeux" is the usual name of a games folder on French systems.
    static readonly string[] Usual = ["", "RSI", "Roberts Space Industries", @"Program Files\Roberts Space Industries", "Games", @"Games\Roberts Space Industries", @"Games\RSI", "Jeux", @"Jeux\Roberts Space Industries"];

    /// <summary>Game folder from what the user picked: LIVE, StarCitizen, or the launcher's folder. Null if Data.p4k is not there.</summary>
    public static string? Resolve(string folder) =>
        new[] { folder, Path.Combine(folder, "LIVE"), Path.Combine(folder, "StarCitizen", "LIVE") }.FirstOrDefault(f => File.Exists(Path.Combine(f, Archive)));

    /// <summary>Looks for the game: last folder mentioned in the RSI launcher log, then the usual locations on each drive.</summary>
    public static string? Detect() => FromLogs(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "rsilauncher", "logs"))
        ?? DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).SelectMany(d => Usual.Select(u => Resolve(Path.Combine(d.Name, u)))).FirstOrDefault(f => f is not null);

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
