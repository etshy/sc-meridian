namespace Meridian.Core;

/// <summary>Point or vector in metres. In the local frame, the origin is the body's centre and Z its axis.</summary>
public readonly record struct Vec3(double X, double Y, double Z)
{
    public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    /// <summary>Distance from the Z axis.</summary>
    public double AxisDistance => Math.Sqrt(X * X + Y * Y);
    public static Vec3 operator +(Vec3 a, Vec3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static Vec3 operator -(Vec3 a, Vec3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static Vec3 operator *(double k, Vec3 a) => new(k * a.X, k * a.Y, k * a.Z);
    public double Dot(Vec3 b) => X * b.X + Y * b.Y + Z * b.Z;
    public Vec3 Cross(Vec3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
}

public readonly record struct GeoPoint(double LatDeg, double LonDeg, double RadiusM);

public static class Geo
{
    const double Deg = Math.PI / 180;

    public static GeoPoint ToGeo(Vec3 p) =>
        new(Math.Atan2(p.Z, p.AxisDistance) / Deg, Math.Atan2(p.Y, p.X) / Deg, p.Length);

    public static Vec3 ToLocal(GeoPoint p)
    {
        var (lat, lon) = (p.LatDeg * Deg, p.LonDeg * Deg);
        return new(p.RadiusM * Math.Cos(lat) * Math.Cos(lon), p.RadiusM * Math.Cos(lat) * Math.Sin(lon), p.RadiusM * Math.Sin(lat));
    }

    static double AngleRad(Vec3 a, Vec3 b) => Math.Atan2(a.Cross(b).Length, a.Dot(b));

    /// <summary>Ground distance along the great circle.</summary>
    public static double DistanceM(Vec3 a, Vec3 b, double bodyRadiusM) => bodyRadiusM * AngleRad(a, b);

    /// <summary>Initial great-circle heading, 0 = north (+Z), 90 = east.</summary>
    public static double BearingDeg(Vec3 from, Vec3 to)
    {
        var (a, b) = (ToGeo(from), ToGeo(to));
        var (la, lb, d) = (a.LatDeg * Deg, b.LatDeg * Deg, (b.LonDeg - a.LonDeg) * Deg);
        var y = Math.Sin(d) * Math.Cos(lb);
        var x = Math.Cos(la) * Math.Sin(lb) - Math.Sin(la) * Math.Cos(lb) * Math.Cos(d);
        return (Math.Atan2(y, x) / Deg + 360) % 360;
    }

    /// <summary>Moves along the surface of the sphere that passes through <paramref name="from"/>.</summary>
    public static Vec3 Advance(Vec3 from, double headingDeg, double distanceM)
    {
        var r = from.Length;
        if (r == 0 || distanceM == 0) return from;
        var g = ToGeo(from);
        var (lat, lon, h, a) = (g.LatDeg * Deg, g.LonDeg * Deg, headingDeg * Deg, distanceM / r);
        var north = new Vec3(-Math.Sin(lat) * Math.Cos(lon), -Math.Sin(lat) * Math.Sin(lon), Math.Cos(lat));
        var east = new Vec3(-Math.Sin(lon), Math.Cos(lon), 0);
        return Math.Cos(a) * from + r * Math.Sin(a) * (Math.Cos(h) * north + Math.Sin(h) * east);
    }

    /// <summary>Ground path in <paramref name="segments"/> segments, both ends included.</summary>
    public static IReadOnlyList<GeoPoint> GreatCircle(Vec3 a, Vec3 b, int segments)
    {
        var (angle, heading) = (AngleRad(a, b), BearingDeg(a, b));
        var points = new GeoPoint[segments + 1];
        for (var i = 0; i < segments; i++) points[i] = ToGeo(Advance(a, heading, a.Length * angle * i / segments));
        points[segments] = ToGeo(b);
        return points;
    }
}
