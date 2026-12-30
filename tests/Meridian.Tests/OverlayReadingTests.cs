using Meridian.Core;
namespace Meridian.Tests;

public class OverlayReadingTests
{
    static readonly Body B = Bodies.NyxI;
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3);
    static readonly Vec3 Root = new(6469415158.9, -3795182681.4, -648855.3);
    static readonly DateTimeOffset T = new(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);
    static DateTimeOffset At(double s) => T.AddSeconds(s);
    static readonly Phase True = new(Rotation.PhaseFrom(B, Me, Root, T)!.Value, T, "5.0");
    static OverlayReading Read(Vec3 local, double s) => new(local, Rotation.ToSystem(B, True, local, At(s)));

    // --- Text parsing
    [Theory, InlineData("Zone: nyx1 Pos: 402.0586km 646.1315km -648.8553km"), InlineData("Zone: nyx1?Pos:?402.0586km?646.1315km -648.8553km"),
     InlineData("?  Zo?e: ny?1 Pos: 402.0586km 646.1315km?-648.8553km")]
    public void Local_line(string l) => Assert.InRange((OverlayParser.Parse([l], B).Local!.Value - Me).Length, 0, 0.2);

    [Theory, InlineData("Zone: Root Pos: 6469415.1589km -3795182.6814km -648.8553km"),
     InlineData("Zone: SolarSystem?12345678?012 Pos: 6469415.1589km -3795182.6814km -648.8553km")]
    public void System_line(string l) => Assert.InRange((OverlayParser.Parse([l], B).System!.Value - Root).Length, 0, 0.2);

    [Theory, InlineData("Zone: nyx1 Pos: 402.?586km 646.1315km -648.8553km"), InlineData("Zone: nyx1 Pos: 402.0586km 646.1315km ?648.8553km"),
     InlineData("Zone: nyx1 Pos: 402.0586km 646.1315km  648.8553km"), InlineData("Zone: nyx1 Pos:  402.0586km 646.1315km -648.8553km"),
     InlineData("Zone: n??1 Pos: 402.0586km 646.1315km -648.8553km"),
     InlineData("Zone: nyx1 Pos: 402.058km 646.1315km -648.8553km"), InlineData("Zone: nyx1 Pos: 402.0586km 646.1315km"),
     InlineData("Zone: DRAK_Golem_OX 1234567890123 Pos: -0.00m 6.61m 0.31m")]
    public void Uncertain_number_is_never_guessed(string l) => Assert.Null(OverlayParser.Parse([l], B).Local);

    [Fact] public void Mixed_metres_and_kilometres()
    {
        var v = OverlayParser.Parse(["Zone: nyx1 Pos: 512.25m 999.9000km -3.1000km"], B).Local!.Value;
        Assert.Equal(new Vec3(512.25, 999_900, -3_100), v);
    }
    [Fact] public void Conflicting_system_lines() => Assert.Null(OverlayParser.Parse(
        ["Zone: Root Pos: 6469415.1589km -3795182.6814km -648.8553km", "Zone: SolarSystem 99 Pos: 6469415.1589km -3795182.6874km -648.8553km"], B).System);

    // --- Validation
    static ReadingValidator Ready()
    {
        var v = new ReadingValidator(B, "5.0");
        for (var s = 0; s < 3; s++) v.Check(Read(Me, s), At(s));
        return v;
    }
    [Fact] public void Accepted_on_the_third_reading()
    {
        var v = new ReadingValidator(B, "5.0");
        Assert.Null(v.Check(Read(Me, 0), At(0))); Assert.Null(v.Check(Read(Me, 1), At(1)));
        Assert.Equal(Me, v.Check(Read(Me, 2), At(2)));
        Assert.InRange(Math.Abs(v.Phase!.Deg - True.Deg), 0, 0.001);
        Assert.Equal(Me, v.Check(Read(Me, 3), At(3)));
    }
    [Fact] public void Real_OCR_error_is_rejected()
    {
        var bad = new Vec3(402858.6, 646131.5, -648855.3);
        var v = Ready();
        for (var s = 3; s < 30; s++) Assert.Null(v.Check(new(bad, Rotation.ToSystem(B, True, Me, At(s))), At(s)));
    }
    [Fact] public void Rejected_without_a_system_line() => Assert.Null(Ready().Check(new(Me, null), At(3)));
    [Fact] public void Lost_sign_is_rejected() =>
        Assert.Null(Ready().Check(new(new(-402058.6, 646131.5, -648855.3), Rotation.ToSystem(B, True, Me, At(3))), At(3)));
    [Fact] public void Z_sign_lost_on_both_lines_is_never_accepted()
    {
        var v = Ready();
        for (var s = 3; s < 40; s++)
        {
            var root = Rotation.ToSystem(B, True, Me, At(s));
            Assert.Null(v.Check(new(Me with { Z = -Me.Z }, root with { Z = -root.Z }), At(s)));
        }
    }
    [Fact] public void Wrong_digit_when_X_is_near_zero_is_rejected()
    {
        var pos = new Vec3(2000, 760_000, -648_000); var v = new ReadingValidator(B, "5.0");
        for (var s = 0; s < 3; s++) v.Check(Read(pos, s), At(s));
        Assert.Null(v.Check(new(new(8000, 760_000, -648_000) , Rotation.ToSystem(B, True, pos, At(3))), At(3)));
        Assert.Null(v.Check(new(new(2800, 760_000, -648_000), Rotation.ToSystem(B, True, pos, At(3))), At(3)));
    }
    [Fact] public void Impossible_jump_is_rejected_then_confirmed()
    {
        var far = Geo.Advance(Me, 90, 50_000); var v = Ready();
        Assert.Null(v.Check(Read(far, 3), At(3))); Assert.Null(v.Check(Read(far, 4), At(4)));
        Assert.Equal(far, v.Check(Read(far, 5), At(5)));
    }
    [Fact] public void Normal_flight_is_followed()
    {
        var v = Ready(); var p = Me;
        for (var s = 3; s < 20; s++) { p = Geo.Advance(p, 120, Math.Min(1000, 150 * (s - 2))); Assert.Equal(p, v.Check(Read(p, s), At(s))); }
    }
    [Theory, InlineData(-1, 1), InlineData(1, -1), InlineData(-1, -1)]
    public void Persistently_lost_sign_is_never_accepted(int x, int y)
    {
        var v = Ready(); var phase = v.Phase;
        for (var s = 3; s < 60; s++) Assert.Null(v.Check(new(new(Me.X * x, Me.Y * y, Me.Z), Rotation.ToSystem(B, True, Me, At(s))), At(s)));
        Assert.InRange(Math.Abs(v.Phase!.Deg - phase!.Deg), 0, 0.001);
    }
    [Fact] public void Same_Z_error_on_both_lines_is_not_accepted_at_once()
    {
        var v = Ready(); var bad = Me with { Z = Me.Z + 800 };
        Assert.Null(v.Check(Read(bad, 3), At(3))); Assert.Equal(Me, v.Check(Read(Me, 4), At(4)));
    }
    [Theory, InlineData(1000), InlineData(30_000)]
    public void Lost_sign_near_the_axis_is_never_accepted(double x)
    {
        var pos = new Vec3(x, 20_000, 999_300); var v = new ReadingValidator(B, "5.0") { Phase = True };
        for (var s = 0; s < 3; s++) v.Check(Read(pos, s), At(s));
        for (var s = 3; s < 40; s++) Assert.Null(v.Check(new(pos with { X = -x }, Rotation.ToSystem(B, True, pos, At(s))), At(s)));
    }
    [Fact] public void Small_X_error_near_zero_is_rejected()
    {
        var pos = new Vec3(2000, 760_000, -648_000); var v = new ReadingValidator(B, "5.0");
        for (var s = 0; s < 3; s++) v.Check(Read(pos, s), At(s));
        Assert.Null(v.Check(new(pos with { X = 2500 }, Rotation.ToSystem(B, True, pos, At(3))), At(3)));
    }
    [Fact] public void Outdated_phase_is_replaced_after_ten_readings()
    {
        var v = new ReadingValidator(B, "5.0") { Phase = True with { Deg = True.Deg + 5 } };
        for (var s = 0; s < 9; s++) Assert.Null(v.Check(Read(Me, s), At(s)));
        Assert.Equal(Me, v.Check(Read(Me, 9), At(9)));
        Assert.InRange(Math.Abs(v.Phase!.Deg - True.Deg), 0, 0.001);
    }
}
