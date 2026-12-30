using Meridian.Core;
namespace Meridian.Tests;

public class GeoTests
{
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3);
    static readonly Vec3 Livesey = new(-2647.771, 663979.255, -747760.097);

    [Fact] public void Real_position()
    {
        var g = Geo.ToGeo(Me);
        Assert.Equal(-40.4517, g.LatDeg, 3); Assert.Equal(58.1079, g.LonDeg, 3); Assert.Equal(1000075.1, g.RadiusM, 0);
    }
    [Fact] public void Livesey_is_420_km_away_heading_120()
    {
        Assert.InRange(Geo.DistanceM(Me, Livesey, 1e6), 419_900, 420_300);
        Assert.InRange(Geo.BearingDeg(Me, Livesey), 119.9, 120.1);
    }
    [Fact] public void Round_trip()
    {
        var p = Geo.ToLocal(Geo.ToGeo(Me));
        Assert.Equal(Me.X, p.X, 2); Assert.Equal(Me.Y, p.Y, 2); Assert.Equal(Me.Z, p.Z, 2);
    }
    [Fact] public void Crosses_180()
    {
        var a = Geo.ToLocal(new(0, 179, 1e6)); var b = Geo.ToLocal(new(0, -179, 1e6));
        Assert.Equal(90, Geo.BearingDeg(a, b), 3); Assert.InRange(Geo.DistanceM(a, b, 1e6), 34_900, 34_910);
    }
    [Fact] public void Advance_follows_heading_and_distance()
    {
        var p = Geo.Advance(Me, 120, 10_000);
        Assert.InRange(Geo.DistanceM(Me, p, Me.Length), 9_999.5, 10_000.5);
        Assert.Equal(Me.Length, p.Length, 2); Assert.Equal(120, Geo.BearingDeg(Me, p), 2);
    }
    [Fact] public void Due_north_increases_Z() => Assert.True(Geo.Advance(Me, 0, 5_000).Z > Me.Z);
    [Fact] public void Identical_points()
    {
        Assert.Equal(0, Geo.DistanceM(Me, Me, 1e6), 3);
        Assert.True(double.IsFinite(Geo.BearingDeg(Me, Me)));
    }
    [Fact] public void Great_circle_keeps_both_ends()
    {
        var pts = Geo.GreatCircle(Me, Livesey, 32);
        Assert.Equal(33, pts.Count);
        Assert.Equal(-40.4517, pts[0].LatDeg, 3); Assert.Equal(90.2285, pts[^1].LonDeg, 3);
        Assert.InRange(Geo.DistanceM(Me, Geo.ToLocal(pts[16]), 1e6), 209_900, 210_200);
    }
}
