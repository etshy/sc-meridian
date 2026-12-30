using System.IO;
using Meridian.App;
namespace Meridian.Tests;

public sealed class GameInstallTests : IDisposable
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

    [Fact] public void Finds_the_last_folder_still_present_in_the_log()
    {
        string old = Install("Old"), now = Install("My games"), gone = Path.Combine(_root, "Gone", "StarCitizen", "LIVE"); var logs = Path.Combine(_root, "logs"); Directory.CreateDirectory(logs);
        var log = Path.Combine(logs, "log.log");
        File.WriteAllText(log, $"[info] Launching LIVE from ({old})\n{{ \"path\": \"{now.Replace(@"\", @"\\")}\\\\loginData.json\" }}\n[info] Uninstalled {gone}, C:\\Windows");
        using var launcher = new FileStream(log, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);   // the launcher keeps its log open
        Assert.Equal(now, GameInstall.FromLogs(logs));
        Assert.Null(GameInstall.FromLogs(Path.Combine(_root, "missing")));
    }
}
