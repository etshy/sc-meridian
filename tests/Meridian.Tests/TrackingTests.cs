using Meridian.Core;
namespace Meridian.Tests;

public class TrackingTests
{
    static readonly Body B = Bodies.NyxI;
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3);
    static readonly Vec3 Root = new(6469415158.9, -3795182681.4, -648855.3);
    static readonly DateTimeOffset T = new(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);
    static DateTimeOffset At(double s) => T.AddSeconds(s);
    static TelemetrySample Fly(double s, double speed = 100, double vertical = 0, double heading = 120, bool piloting = true, bool quantum = false) =>
        new(At(s), piloting, speed, vertical, heading, quantum);
    static PositionTracker Flown(double seconds, double speed = 100, double vertical = 0)
    {
        var t = new PositionTracker(B); t.OnLocalPosition(Me, T);
        for (var s = 0.0; s <= seconds; s += 0.5) t.OnTelemetry(Fly(s, speed, vertical));
        return t;
    }

    [Fact] public void Lost_without_a_fix() => Assert.Equal(FixState.Lost, new PositionTracker(B).Current(T).State);
    [Fact] public void Fix_then_old()
    {
        var t = new PositionTracker(B); t.OnLocalPosition(Me, T);
        Assert.Equal(FixState.Measured, t.Current(At(4)).State);
        var old = t.Current(At(6)); Assert.Equal(FixState.Old, old.State); Assert.Equal(Me, old.Local); Assert.Equal(T, old.MeasuredAt);
    }
    [Fact] public void Estimated_flight()
    {
        var c = Flown(60).Current(At(60));
        Assert.Equal(FixState.Estimated, c.State);
        Assert.InRange(Geo.DistanceM(Me, c.Local!.Value, Me.Length), 5_990, 6_010);
        Assert.Equal(120, Geo.BearingDeg(Me, c.Local.Value), 0); Assert.InRange(c.UncertaintyM, 640, 660); Assert.Equal(120, c.HeadingDeg);
    }
    [Theory, InlineData(100, 60, 4800), InlineData(50, 80, 0)]
    public void Ground_speed(double speed, double vertical, double metres) =>
        Assert.InRange(Geo.DistanceM(Me, Flown(60, speed, vertical).Current(At(60)).Local!.Value, Me.Length), metres - 10, metres + 10);
    [Fact] public void Position_is_frozen_on_foot()
    {
        var t = new PositionTracker(B); t.OnLocalPosition(Me, T);
        for (var s = 0; s < 20; s++) t.OnTelemetry(Fly(s, piloting: false));
        var c = t.Current(At(20)); Assert.Equal((FixState.Old, Me), (c.State, c.Local!.Value));
    }
    [Fact] public void No_estimate_after_a_long_time_away_from_the_controls()
    {
        var t = new PositionTracker(B); t.OnLocalPosition(Me, T);
        for (var s = 0; s < 90; s++) t.OnTelemetry(Fly(s, piloting: false));   // on foot or as a passenger: unknown path
        for (var s = 90; s < 100; s++) t.OnTelemetry(Fly(s));
        Assert.Equal(FixState.Old, t.Current(At(99)).State);
    }
    [Fact] public void Telemetry_gap_is_not_integrated()
    {
        var t = Flown(20); t.OnTelemetry(Fly(30)); t.OnTelemetry(Fly(30.5));
        var c = t.Current(At(30.5)); Assert.Equal(FixState.Old, c.State);
        Assert.InRange(Geo.DistanceM(Me, c.Local!.Value, Me.Length), 1_990, 2_010);
        t.OnLocalPosition(Me, At(31)); Assert.Equal(FixState.Measured, t.Current(At(31)).State);
    }
    [Fact] public void Lost_after_quantum_travel() { var t = Flown(20); t.OnTelemetry(Fly(20.5, quantum: true)); Assert.Equal(FixState.Lost, t.Current(At(20.5)).State); Assert.Null(t.Current(At(20.5)).Local); }
    [Fact] public void Late_fix_is_ignored() { var t = new PositionTracker(B); t.OnLocalPosition(Me, At(5)); t.OnLocalPosition(new(1e6, 0, 0), T); Assert.Equal(Me, t.Current(At(5)).Local); }

    [Fact] public void Showlocation_converted()
    {
        var t = new PositionTracker(B) { Phase = new(Rotation.PhaseFrom(B, Me, Root, T)!.Value, T, "5.0") };
        Assert.Null(t.OnShowLocation(Root, T));
        Assert.InRange((t.Current(T).Local!.Value - Me).Length, 0, 1);
    }
    [Fact] public void Showlocation_without_a_phase() { var t = new PositionTracker(B); Assert.Contains("r_DisplayInfo", t.OnShowLocation(Root, T)); Assert.Equal(FixState.Lost, t.Current(T).State); }
    [Fact] public void Showlocation_elsewhere() { var t = new PositionTracker(B) { Phase = new(0, T, "5.0") }; Assert.Contains("outside Nyx I", t.OnShowLocation(new(1, 2, 3), T)); }
    [Fact] public void Showlocation_copied_again_is_refused()
    {
        var t = new PositionTracker(B) { Phase = new(0, T, "5.0") }; t.OnShowLocation(Root, T);
        Assert.NotNull(t.OnShowLocation(Root, At(600))); Assert.Equal(T, t.Current(At(600)).MeasuredAt);
    }
    [Fact] public void Showlocation_refused_for_lack_of_a_phase_stays_refused()
    {
        var t = new PositionTracker(B); Assert.Contains("again", t.OnShowLocation(Root, T));
        t.Phase = new(0, T, "5.0");
        Assert.NotNull(t.OnShowLocation(Root, At(60))); Assert.Equal(FixState.Lost, t.Current(At(60)).State);
    }
    [Fact] public void Showlocation_A_B_A_is_refused()
    {
        var t = new PositionTracker(B) { Phase = new(0, T, "5.0") }; var b = Root + new Vec3(300, 0, 0);
        Assert.Null(t.OnShowLocation(Root, T)); Assert.Null(t.OnShowLocation(b, At(100)));
        Assert.NotNull(t.OnShowLocation(Root, At(200))); Assert.Equal(At(100), t.Current(At(200)).MeasuredAt);
    }
    [Fact] public void Same_copy_reported_twice_by_Windows_is_no_error()
    {
        var t = new PositionTracker(B) { Phase = new(0, T, "5.0") };
        Assert.Null(t.OnShowLocation(Root, T)); Assert.Null(t.OnShowLocation(Root, At(0.2))); Assert.Equal(T, t.Current(At(1)).MeasuredAt);
    }
    [Fact] public void Showlocation_away_from_the_body_drops_the_old_position()
    {
        var t = new PositionTracker(B) { Phase = new(0, T, "5.0") }; t.OnLocalPosition(Me, T);
        t.OnShowLocation(new(1, 2, 3), At(60)); Assert.Equal(FixState.Lost, t.Current(At(60)).State);
    }
    [Fact] public void Gap_on_foot_counts_as_unknown_time()
    {
        var t = new PositionTracker(B); t.OnLocalPosition(Me, T);
        t.OnTelemetry(Fly(0, piloting: false)); t.OnTelemetry(Fly(600, piloting: false)); t.OnTelemetry(Fly(601)); t.OnTelemetry(Fly(602));
        Assert.Equal(FixState.Old, t.Current(At(602)).State);
    }
    [Fact] public void Gap_on_foot_does_not_erase_a_gap_in_flight()
    {
        var t = Flown(10); t.OnTelemetry(Fly(300, piloting: false)); t.OnTelemetry(Fly(305, piloting: false)); t.OnTelemetry(Fly(306)); t.OnTelemetry(Fly(307));
        Assert.Equal(FixState.Old, t.Current(At(307)).State);
    }
    [Fact] public void Outdated_heading_is_not_refreshed_by_a_fix()
    {
        var t = new PositionTracker(B); t.OnTelemetry(Fly(0)); t.OnLocalPosition(Me, At(300));
        Assert.Null(t.Current(At(300)).HeadingDeg);
    }
}
