using Meridian.Core;
namespace Meridian.Tests;

public class RotationTests
{
    static readonly Body B = Bodies.NyxI;
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3);
    static readonly Vec3 Root = new(6469415158.9, -3795182681.4, -648855.3);
    static readonly DateTimeOffset T = new(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);

    [Fact] public void Phase_then_conversion_gives_the_position_back()
    {
        var phase = new Phase(Rotation.PhaseFrom(B, Me, Root, T)!.Value, T, "5.0");
        Assert.InRange((Rotation.ToLocal(B, phase, Root, T) - Me).Length, 0, 1);
    }
    [Fact] public void Conversion_still_right_24_h_later()
    {
        var phase = new Phase(Rotation.PhaseFrom(B, Me, Root, T)!.Value, T, "5.0");
        var later = T.AddHours(24);
        var system = Rotation.ToSystem(B, phase, Me, later);
        Assert.True((system - Root).Length > 100_000);
        Assert.InRange((Rotation.ToLocal(B, phase, system, later) - Me).Length, 0, 1);
    }
    [Fact] public void A_quarter_period_turns_90_degrees()
    {
        var phase = new Phase(0, T, "5.0");
        var a = Rotation.ToSystem(B, phase, new(1e6, 0, 0), DateTimeOffset.Parse("2020-01-01T00:00:00Z")) - B.Center;
        var b = Rotation.ToSystem(B, phase, new(1e6, 0, 0), DateTimeOffset.Parse("2020-01-01T00:37:12Z")) - B.Center;
        Assert.Equal(1e6, a.X, 0); Assert.Equal(1e6, b.Y, 0);
    }
    [Fact] public void No_phase_near_the_axis() =>
        Assert.Null(Rotation.PhaseFrom(B, new(500, 0, 1e6), B.Center + new Vec3(0, 500, 1e6), T));
}
