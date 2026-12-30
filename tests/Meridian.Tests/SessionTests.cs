using System.IO;
using System.Text;
using System.Windows.Input;
using Meridian.App;
using Meridian.Core;
namespace Meridian.Tests;

public sealed class SessionTests : IDisposable
{
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3);
    static readonly Vec3 Root = new(6469415158.9, -3795182681.4, -648855.3);
    static readonly DateTimeOffset T = new(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);
    static readonly Phase P = new(Rotation.PhaseFrom(Bodies.NyxI, Me, Root, T)!.Value, T, "b1");
    readonly string _dir = Directory.CreateTempSubdirectory("meridian-test").FullName;
    public void Dispose() => Directory.Delete(_dir, true);
    string F(string n) => Path.Combine(_dir, n);

    static void Read(Session s, int from, int n)
    {
        for (var i = from; i < from + n; i++) s.OnReading(new(Me, Rotation.ToSystem(Bodies.NyxI, P, Me, T.AddSeconds(i))), T.AddSeconds(i));
    }

    [Fact] public void Readings_give_a_position_and_the_phase_survives_a_restart()
    {
        var s = new Session(Bodies.NyxI, F("state.json"), "b1"); Read(s, 0, 3);
        Assert.Equal(Me, s.Current(T.AddSeconds(3)).Local); s.SaveState();
        var again = new Session(Bodies.NyxI, F("state.json"), "b1");
        Assert.Null(again.OnShowLocation(Root, T)); Assert.InRange((again.Current(T).Local!.Value - Me).Length, 0, 5);
    }
    [Fact] public void Phase_is_forgotten_when_the_game_changes()
    {
        var s = new Session(Bodies.NyxI, F("state.json"), "b1"); Read(s, 0, 3); s.SaveState();
        Assert.NotNull(new Session(Bodies.NyxI, F("state.json"), "b2").OnShowLocation(Root, T));
    }
    [Fact] public void Damaged_state_is_ignored() { File.WriteAllText(F("state.json"), "{"); Assert.Equal(FixState.Lost, new Session(Bodies.NyxI, F("state.json"), "b1").Current(T).State); }

    [Theory, InlineData("Ctrl+Alt+M", Key.M, ModifierKeys.Control | ModifierKeys.Alt), InlineData("ctrl + shift + F9", Key.F9, ModifierKeys.Control | ModifierKeys.Shift)]
    public void Shortcut(string t, Key k, ModifierKeys m) { Assert.True(HotKey.TryParse(t, out var g)); Assert.Equal((k, m), g); }
    [Theory, InlineData("M"), InlineData("Ctrl+"), InlineData("Ctrl+Alt+Thing"), InlineData(""), InlineData("Ctrl+5")]
    public void Invalid_shortcut(string t) => Assert.Equal(t == "Ctrl+5", HotKey.TryParse(t, out _));
}
