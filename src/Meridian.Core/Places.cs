namespace Meridian.Core;

/// <param name="Where">Zone and sector, for example "Little Tract, Holcomb Territories".</param>
/// <param name="QuantumTarget">Large site that the in-game map offers as a jump destination.</param>
public sealed record Place(string Name, string Category, string? Where, bool QuantumTarget, Vec3 Local);
