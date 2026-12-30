using System.Globalization;
using System.Text.RegularExpressions;
namespace Meridian.Core;

/// <summary>Text copied by the /showlocation command: position in the system, in metres.</summary>
public static partial class ShowLocationParser
{
    [GeneratedRegex(@"\A\s*Coordinates:\s*x:(-?\d+(?:\.\d+)?)\s+y:(-?\d+(?:\.\d+)?)\s+z:(-?\d+(?:\.\d+)?)\s*\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Line();

    public static bool TryParse(string? text, out Vec3 system)
    {
        system = default;
        if (text is null || text.Length > 200 || Line().Match(text) is not { Success: true } m) return false;
        system = new(Num.Parse(m.Groups[1]), Num.Parse(m.Groups[2]), Num.Parse(m.Groups[3]));
        return true;
    }
}

/// <summary>Local position typed or pasted: a line from the game or three numbers, in km by default.</summary>
public static partial class LocalPositionParser
{
    [GeneratedRegex(@"\A\s*(?:Zone:\s*(\S+)\s+Pos:\s*)?(-?\d+(?:\.\d+)?)\s*(km|m)?[\s/;]+(-?\d+(?:\.\d+)?)\s*(km|m)?[\s/;]+(-?\d+(?:\.\d+)?)\s*(km|m)?\s*\z", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase, 100)]
    private static partial Regex Line();

    public static bool TryParse(string? text, Body body, out Vec3 local)
    {
        local = default;
        if (text is null || text.Length > 200 || Line().Match(text) is not { Success: true } m) return false;
        if (m.Groups[1].Success && !m.Groups[1].Value.Equals(body.ZoneName, StringComparison.OrdinalIgnoreCase)) return false;
        double At(int i) => Num.Parse(m.Groups[i]) * (m.Groups[i + 1].Value.Equals("m", StringComparison.OrdinalIgnoreCase) ? 1 : 1000);
        var p = new Vec3(At(2), At(4), At(6));
        if (!body.IsNear(p)) return false;
        local = p;
        return true;
    }
}

static class Num
{
    public static double Parse(Capture c) => double.Parse(c.ValueSpan, NumberStyles.Float, CultureInfo.InvariantCulture);
}
