using System.IO;
using System.Text.Json;
namespace Meridian.App;

public sealed record Settings(string HotKey = "Ctrl+Alt+M", bool ReadScreen = true, bool Follow = true,
    IReadOnlyList<string>? HiddenPlaces = null, IReadOnlyList<string>? HiddenPoints = null, string? GameMapBuild = null, bool ShowGameBiomes = true, IReadOnlyList<string>? HiddenGameBiomes = null,
    string? GameFolder = null);

/// <summary>Meridian's files, all in %LOCALAPPDATA%\Meridian.</summary>
public static class AppFiles
{
    public static readonly string Folder = Environment.GetEnvironmentVariable("MERIDIAN_DATA")
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meridian");
    public static string Points => Path.Combine(Folder, "points.json");
    public static string State => Path.Combine(Folder, "state.json");
    public static string Places => Path.Combine(Folder, "places-nyx1.json");
    public static string Passphrase => Path.Combine(Folder, "telemetry.bin");
    public static string GameMap => Path.Combine(Folder, "map-nyx1.jpg");
    public static string GameSurface => Path.Combine(Folder, "surface-nyx1.bin");
    static string SettingsFile => Path.Combine(Folder, "settings.json");

    public static Settings LoadSettings(string? file = null)
    {
        file ??= SettingsFile;
        try
        {
            var s = File.Exists(file) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(file)) ?? new() : new();
            return s.HotKey is null ? s with { HotKey = new Settings().HotKey } : s;
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return new(); }
    }
    public static void Save(Settings s) => WriteText(SettingsFile, JsonSerializer.Serialize(s));

    /// <summary>Writes next to the file, then replaces it, so that a truncated file is never left behind.</summary>
    public static void WriteText(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path + ".tmp", text);
        File.Move(path + ".tmp", path, overwrite: true);
    }
}
