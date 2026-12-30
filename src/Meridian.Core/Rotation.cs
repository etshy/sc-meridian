namespace Meridian.Core;

/// <summary>Measured offset between a body's theoretical rotation and its local frame in game.</summary>
public sealed record Phase(double Deg, DateTimeOffset MeasuredAt, string GameBuild);

public static class Rotation
{
    /// <summary>Below this, the angle around the axis is too imprecise to set the phase.</summary>
    public const double MinAxisDistanceM = 50_000;
    static readonly DateTimeOffset Epoch = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Theoretical rotation since 1 January 2020, the convention used by community tools.</summary>
    public static double SpinDeg(Body body, DateTimeOffset at) =>
        360 * ((at - Epoch).TotalSeconds / body.PeriodS % 1);

    public static double? PhaseFrom(Body body, Vec3 local, Vec3 system, DateTimeOffset at)
    {
        var rel = system - body.Center;
        if (local.AxisDistance < MinAxisDistanceM || rel.AxisDistance < MinAxisDistanceM) return null;
        var turned = (Math.Atan2(rel.Y, rel.X) - Math.Atan2(local.Y, local.X)) * 180 / Math.PI;
        return Wrap(turned - SpinDeg(body, at));
    }

    public static Vec3 ToLocal(Body body, Phase phase, Vec3 system, DateTimeOffset at) =>
        AroundZ(system - body.Center, -(phase.Deg + SpinDeg(body, at)));

    public static Vec3 ToSystem(Body body, Phase phase, Vec3 local, DateTimeOffset at) =>
        AroundZ(local, phase.Deg + SpinDeg(body, at)) + body.Center;

    /// <summary>Brings an angle back between -180 and 180.</summary>
    public static double Wrap(double deg) => deg - 360 * Math.Round(deg / 360);

    static Vec3 AroundZ(Vec3 p, double deg)
    {
        var (s, c) = Math.SinCos(deg * Math.PI / 180);
        return new(p.X * c - p.Y * s, p.X * s + p.Y * c, p.Z);
    }
}
