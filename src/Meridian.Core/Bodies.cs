namespace Meridian.Core;

/// <param name="Center">Centre in the system frame, in metres.</param>
public sealed record Body(string Name, string ZoneName, Vec3 Center, double RadiusM, double PeriodS)
{
    /// <summary>A position near the ground, 0.9 to 1.5 radii from the centre.</summary>
    public bool IsNear(Vec3 local) => local.Length >= 0.9 * RadiusM && local.Length <= 1.5 * RadiusM;
}

public static class Bodies
{
    // Read from the game files: nyxsystem.xml (centre), nyx1.xml (radius), 2.48 h rotation. Centre checked against a real fix.
    public static readonly Body NyxI = new("Nyx I", "nyx1", new(6469339219.763, -3794425469.167, 0), 1_000_000, 8928);
}
