using System.Windows;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Equirectangular projection: a degree has the same size everywhere, north is up.</summary>
public sealed record MapView(double CenterLat, double CenterLon, double PixelsPerDegree, double Width, double Height)
{
    public const double MaxZoom = 2000;
    double MinZoom => Math.Max(0.1, Math.Min(Width / 360, Height / 180));

    /// <summary>Position on screen, on the longitude copy closest to the centre.</summary>
    public Point ToScreen(double lat, double lon) =>
        new(Width / 2 + Rotation.Wrap(lon - CenterLon) * PixelsPerDegree, Height / 2 - (lat - CenterLat) * PixelsPerDegree);

    public GeoPoint FromScreen(Point p, double radiusM) =>
        new(Math.Clamp(CenterLat - (p.Y - Height / 2) / PixelsPerDegree, -90, 90), Rotation.Wrap(CenterLon + (p.X - Width / 2) / PixelsPerDegree), radiusM);

    public MapView Pan(Vector delta) => this with
    {
        CenterLat = Math.Clamp(CenterLat + delta.Y / PixelsPerDegree, -90, 90),
        CenterLon = Rotation.Wrap(CenterLon - delta.X / PixelsPerDegree)
    };

    public MapView ZoomAt(Point p, double factor)
    {
        var zoom = Math.Clamp(PixelsPerDegree * factor, MinZoom, MaxZoom);
        var k = 1 / PixelsPerDegree - 1 / zoom;
        return this with
        {
            PixelsPerDegree = zoom,
            CenterLat = Math.Clamp(CenterLat - (p.Y - Height / 2) * k, -90, 90),
            CenterLon = Rotation.Wrap(CenterLon + (p.X - Width / 2) * k)
        };
    }

    public MapView Resize(double width, double height)
    {
        var v = this with { Width = Math.Max(1, width), Height = Math.Max(1, height) };
        return v with { PixelsPerDegree = Math.Clamp(v.PixelsPerDegree, v.MinZoom, MaxZoom) };
    }
}
