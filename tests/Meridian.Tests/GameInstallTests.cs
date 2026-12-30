using System.IO;
using Meridian.App;
namespace Meridian.Tests;

public sealed class GameInstallTests(Xunit.Abstractions.ITestOutputHelper output) : IDisposable
{
    readonly string _root = Directory.CreateTempSubdirectory("meridian").FullName;
    public void Dispose() => Directory.Delete(_root, true);
    string Install(string name) { var f = Path.Combine(_root, name, "StarCitizen", "LIVE"); Directory.CreateDirectory(f); File.WriteAllText(Path.Combine(f, "Data.p4k"), ""); return f; }

    [Fact] public void Accepts_the_LIVE_folder_or_one_above_it()
    {
        var live = Install("My games");
        Assert.Equal(live, GameInstall.Resolve(live)); Assert.Equal(live, GameInstall.Resolve(Path.GetDirectoryName(live)!)); Assert.Equal(live, GameInstall.Resolve(Path.Combine(_root, "My games")));
        Assert.Null(GameInstall.Resolve(_root)); Assert.Null(GameInstall.Resolve(Path.Combine(_root, "missing")));
    }

    [Theory, InlineData("Jeux"), InlineData("Spiele"), InlineData("ゲーム"), InlineData(@"a\b\c")]
    public void Finds_the_game_whatever_the_folders_are_called(string parent)
    {
        Directory.CreateDirectory(Path.Combine(_root, "Fan art", "StarCitizen"));   // same name, but not the game
        Assert.Null(GameInstall.Search([_root]));
        Assert.Equal(Install(parent), GameInstall.Search([_root]));
    }

    [Fact] public void Search_stops_at_a_reasonable_depth()
    {
        Install(@"a\b\c\d");
        Assert.Null(GameInstall.Search([_root])); Assert.Null(GameInstall.Search([Path.Combine(_root, "missing")]));
    }

    [Fact] public void Finds_the_last_folder_still_present_in_the_log()
    {
        string old = Install("Old"), now = Install("My games"), gone = Path.Combine(_root, "Gone", "StarCitizen", "LIVE"); var logs = Path.Combine(_root, "logs"); Directory.CreateDirectory(logs);
        var log = Path.Combine(logs, "log.log");
        File.WriteAllText(log, $"[info] Launching LIVE from ({old})\n{{ \"path\": \"{now.Replace(@"\", @"\\")}\\\\loginData.json\" }}\n[info] Uninstalled {gone}, C:\\Windows");
        using var launcher = new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);   // the launcher keeps its log open
        Assert.Equal(now, GameInstall.FromLogs(logs));
        Assert.Null(GameInstall.FromLogs(Path.Combine(_root, "missing")));
    }
    [Fact] public void Searches_every_drive_and_can_be_cancelled()
    {
        string one = Path.Combine(_root, "one"), two = Path.Combine(_root, "two"); Directory.CreateDirectory(one); var live = Install(@"two\x");
        Assert.Equal(live, GameInstall.Search([one, two]));
        Assert.Throws<OperationCanceledException>(() => GameInstall.Search([one, two], new CancellationToken(true)));
    }

    /// <summary>Times the search on the real drives, without the launcher log. Run only if MERIDIAN_SEARCH is set.</summary>
    [Fact] public void Real_drives()
    {
        if (Environment.GetEnvironmentVariable("MERIDIAN_SEARCH") is null) return;
        var drives = DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.Name).ToList();
        var clock = System.Diagnostics.Stopwatch.StartNew(); var found = GameInstall.Search(drives);
        output.WriteLine($"{string.Join(' ', drives)} {clock.ElapsedMilliseconds} ms: {found}");
        Assert.NotNull(found);
    }
}
