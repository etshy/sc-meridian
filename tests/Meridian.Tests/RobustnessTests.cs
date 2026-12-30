using System.IO;
using System.Text;
using Meridian.App;
using Meridian.Core;
namespace Meridian.Tests;

public sealed class RobustnessTests : IDisposable
{
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3);
    static readonly DateTimeOffset T = new(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);
    readonly string _dir = Directory.CreateTempSubdirectory("meridian-test").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    string F(string n) => Path.Combine(_dir, n);
    static SavedPoint P(string n) => new(Guid.NewGuid(), n, "", "", Me, false, T);
    static readonly Phase Ph = new(12, T, "b1");
    Session Known() { AppFiles.WriteText(F("s.json"), System.Text.Json.JsonSerializer.Serialize(new SessionState(Ph, []))); return new(Bodies.NyxI, F("s.json"), "b1"); }

    [Fact] public void Copies_already_seen_are_kept_across_restarts()
    {
        var root = Rotation.ToSystem(Bodies.NyxI, Ph, Me, T);
        var s = Known(); Assert.Null(s.OnShowLocation(root, T)); s.SaveState();
        Assert.NotNull(new Session(Bodies.NyxI, F("s.json"), "b1").OnShowLocation(root, T.AddMinutes(5)));
    }
    [Theory, InlineData(23, false), InlineData(25, true)]
    public void Old_rotation_gives_an_approximate_position(int hours, bool approximate)
    {
        var at = T.AddHours(hours); var s = Known();
        Assert.Null(s.OnShowLocation(Rotation.ToSystem(Bodies.NyxI, Ph, Me, at), at));
        Assert.Equal(approximate, s.Current(at).Approximate);
        s.OnManual(Me, at.AddSeconds(1)); Assert.False(s.Current(at.AddSeconds(1)).Approximate);
    }
    [Fact] public async Task Points_file_briefly_locked()
    {
        new PointStore(F("points.json")).Save([P("a")]);
        var held = new FileStream(F("points.json"), FileMode.Open, FileAccess.Read, FileShare.None);
        var load = Task.Run(() => new PointStore(F("points.json")).Load());
        await Task.Delay(150); held.Dispose();
        Assert.Single(await load);
    }
    [Fact] public void One_instance_per_folder()
    {
        using var first = new SingleInstance(_dir); using var second = new SingleInstance(_dir); using var other = new SingleInstance(_dir + "x");
        Assert.True(first.IsFirst); Assert.False(second.IsFirst); Assert.True(other.IsFirst);
        using var shown = new ManualResetEventSlim(); first.ShowRequested += shown.Set;
        second.RequestShow(); Assert.True(shown.Wait(2000));
    }
    [Fact] public void Null_setting_is_replaced() { File.WriteAllText(F("r.json"), """{"HotKey":null}"""); Assert.Equal("Ctrl+Alt+M", AppFiles.LoadSettings(F("r.json")).HotKey); }

    [Theory, InlineData(1922, 1112, 1, 31, 1920, 1080, 1, 31, 1920, 1080), InlineData(2560, 1440, 0, 0, 2560, 1440, 0, 0, 2560, 1440),
     InlineData(800, 600, 10, 40, 900, 900, 10, 40, 790, 560), InlineData(800, 600, 900, 0, 800, 600, 0, 0, 800, 600), InlineData(800, 600, 0, 0, 0, 0, 0, 0, 800, 600)]
    public void Game_area_without_the_title_bar(int iw, int ih, int x, int y, int w, int h, int ex, int ey, int ew, int eh) =>
        Assert.Equal((ex, ey, ew, eh), GameCapture.ClientArea(iw, ih, x, y, w, h));
}
