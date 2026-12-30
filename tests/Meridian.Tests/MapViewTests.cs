using System.Windows;
using Meridian.App;
namespace Meridian.Tests;

public class MapViewTests
{
    static readonly MapView V = new(-40, 58, 10, 1000, 600);
    [Theory, InlineData(-40, 58), InlineData(-20.5, 90.25), InlineData(-65, 20)]
    public void Round_trip(double lat, double lon)
    {
        var g = V.FromScreen(V.ToScreen(lat, lon), 1e6);
        Assert.Equal(lat, g.LatDeg, 6); Assert.Equal(lon, g.LonDeg, 6);
    }
    [Fact] public void North_is_up_and_east_is_right()
    {
        Assert.Equal(new Point(500, 300), V.ToScreen(-40, 58)); Assert.Equal(new Point(510, 290), V.ToScreen(-39, 59));
    }
    [Fact] public void Zoom_keeps_the_point_under_the_cursor()
    {
        var p = new Point(700, 200); var before = V.FromScreen(p, 1e6); var after = V.ZoomAt(p, 3).FromScreen(p, 1e6);
        Assert.Equal(before.LatDeg, after.LatDeg, 6); Assert.Equal(before.LonDeg, after.LonDeg, 6);
    }
    [Fact] public void Crossing_180()
    {
        var v = V with { CenterLon = 179 };
        Assert.Equal(520, v.ToScreen(-40, -179).X, 6); Assert.Equal(-179, v.FromScreen(new(520, 300), 1e6).LonDeg, 6);
    }
    [Fact] public void Panning() { var v = V.Pan(new Vector(100, 50)); Assert.Equal(48, v.CenterLon, 6); Assert.Equal(-35, v.CenterLat, 6); }
    [Fact] public void Limits()
    {
        Assert.Equal(90, V.Pan(new Vector(0, 1e6)).CenterLat); Assert.Equal(-90, V.Pan(new Vector(0, -1e6)).CenterLat);
        Assert.Equal(MapView.MaxZoom, V.ZoomAt(new(0, 0), 1e9).PixelsPerDegree);
        var world = V.ZoomAt(new(500, 300), 1e-9); Assert.True(world.PixelsPerDegree * 360 <= 1000.001); Assert.InRange(world.PixelsPerDegree, 2.7, 2.8);
        Assert.InRange(V.Pan(new Vector(-5000, 0)).CenterLon, -180, 180);
    }
}
