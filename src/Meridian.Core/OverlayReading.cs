using System.Text.RegularExpressions;
namespace Meridian.Core;

/// <summary>The two positions r_DisplayInfo shows on one frame. Null: unreadable.</summary>
public sealed record OverlayReading(Vec3? Local, Vec3? System);

/// <summary>
/// Extracts positions from the recognised text, where '?' marks an uncertain character. The text is monospaced:
/// exactly one separator precedes each number. Two of them reveal a lost "-", and the line is dropped.
/// </summary>
public static partial class OverlayParser
{
    // The game shows 4 decimals in km and 2 in m: the number of decimals confirms the unit.
    const string N = @"[\s?](-?\d{1,9}\.(?:\d{4}k|\d{2})m)";
    [GeneratedRegex(@"[\s?](\S+)[\s?]Pos:" + N + N + N + @"\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex Line();
    // "SolarSystem" is followed by an identifier; "Root" stands alone.
    [GeneratedRegex(@"SolarSystem[\s?_][\d?]+[\s?]Pos:" + N + N + N + @"\z", RegexOptions.CultureInvariant, 100)]
    private static partial Regex SolarLine();

    public static OverlayReading Parse(IReadOnlyList<string> lines, Body body)
    {
        Vec3? local = null, system = null; bool localClash = false, systemClash = false;
        foreach (var line in lines)
        {
            if (line.Length > 200) continue;
            if (SolarLine().Match(line) is { Success: true } solar) Keep(ref system, ref systemClash, Position(solar, 1));
            else if (Line().Match(line) is { Success: true } m)
            {
                if (SameName(m.Groups[1].Value, body.ZoneName)) Keep(ref local, ref localClash, Position(m, 2));
                else if (SameName(m.Groups[1].Value, "Root")) Keep(ref system, ref systemClash, Position(m, 2));
            }
        }
        return new(localClash ? null : local, systemClash ? null : system);
    }

    /// <summary>Root and SolarSystem show the same position: a mismatch discards both.</summary>
    static void Keep(ref Vec3? kept, ref bool clash, Vec3 p)
    {
        if (kept is { } k && (k - p).Length > 1) clash = true;
        kept ??= p;
    }

    static Vec3 Position(Match m, int first) => new(Metres(m.Groups[first]), Metres(m.Groups[first + 1]), Metres(m.Groups[first + 2]));

    static double Metres(Group g)
    {
        var km = g.Value.EndsWith("km", StringComparison.Ordinal);
        var n = double.Parse(g.ValueSpan[..^(km ? 2 : 1)], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
        return km ? Math.Round(n * 1000, 1) : n;
    }

    /// <summary>Same name, with at most one uncertain character.</summary>
    static bool SameName(string read, string expected) =>
        read.Length == expected.Length && read.Count(c => c == '?') <= 1
        && read.Zip(expected).All(p => p.First == p.Second || p.First == '?');
}

/// <summary>Accepts a reading only if both frames, the rotation and the movement agree.</summary>
public sealed class ReadingValidator(Body body, string gameBuild)
{
    const double MatchM = 5, PhaseToleranceDeg = 0.05, FrameToleranceM = 150, MirrorM = 2000;
    const double MaxSpeedMps = 2000, SlackM = 100, MaxAccelerationMps2 = 200;
    const int Confirmations = 3, PhaseConfirmations = 10;
    static readonly TimeSpan MaxGap = TimeSpan.FromSeconds(10);

    sealed record Seen(Vec3 Local, double? Phase, DateTimeOffset At);
    readonly List<Seen> _pending = [];
    Seen? _last;
    Vec3 _velocity;

    public Phase? Phase { get; set; }

    /// <summary>The local position if it is certain, otherwise null.</summary>
    public Vec3? Check(OverlayReading r, DateTimeOffset at)
    {
        if (r.Local is not { } local || r.System is not { } system || !body.IsNear(local)) return null;
        var rel = system - body.Center;
        if (Math.Abs(rel.AxisDistance - local.AxisDistance) > MatchM || Math.Abs(rel.Z - local.Z) > MatchM) return null;

        var seen = new Seen(local, Rotation.PhaseFrom(body, local, system, at), at);
        if (_last is not null && IsMirror(_last, seen)) return null;
        var phaseConflict = false;
        if (Phase is { } phase)
        {
            // In metres rather than degrees: the check also holds near the axis and when X or Y is close to 0.
            var expected = Rotation.ToLocal(body, phase, system, at);
            var gap = (expected - local).Length;
            phaseConflict = gap > FrameToleranceM;
            // A lost sign also stays consistent over time: it is never a reason to realign the rotation.
            if (phaseConflict && Flips(local).Min(f => (expected - f).Length) is var flipped && flipped < MirrorM && flipped < gap / 4) return null;
        }
        if (!phaseConflict && _last is not null && Continues(_last, seen)) return Accept(seen, _last);

        // First position, jump, or different phase: wait for a run of consistent readings.
        if (_pending.Count > 0 && !(seen.At - _pending[^1].At <= MaxGap && Follows(_pending[^1], seen))) _pending.Clear();
        _pending.Add(seen);
        return _pending.Count >= (phaseConflict ? PhaseConfirmations : Confirmations) ? Accept(seen, _pending[^2]) : null;
    }

    Vec3 Accept(Seen seen, Seen before)
    {
        var seconds = (seen.At - before.At).TotalSeconds;
        _velocity = seconds > 0 ? 1 / seconds * (seen.Local - before.Local) : default;
        _pending.Clear();
        _last = seen;
        if (seen.Phase is { } deg) Phase = new(deg, seen.At, gameBuild);
        return seen.Local;
    }

    static IEnumerable<Vec3> Flips(Vec3 p) => [p with { X = -p.X }, p with { Y = -p.Y }, p with { X = -p.X, Y = -p.Y }];

    /// <summary>Movement expected from the current speed. The same error on both lines only shows up as a jump.</summary>
    bool Continues(Seen before, Seen after)
    {
        var elapsed = after.At - before.At;
        if (!Follows(before, after) || elapsed > MaxGap) return false;
        var t = elapsed.TotalSeconds;
        return (after.Local - (before.Local + t * _velocity)).Length <= SlackM + MaxAccelerationMps2 * t * Math.Max(1, t);
    }

    static bool SamePhase(double a, double b) => Math.Abs(Rotation.Wrap(a - b)) <= PhaseToleranceDeg;

    /// <summary>Same place in the other hemisphere: the sign of Z was lost on both lines.</summary>
    static bool IsMirror(Seen before, Seen after) =>
        !Follows(before, after) && Follows(before, after with { Local = after.Local with { Z = -after.Local.Z } });

    static bool Follows(Seen before, Seen after)
    {
        var seconds = (after.At - before.At).TotalSeconds;
        return seconds >= 0 && (after.Local - before.Local).Length <= SlackM + MaxSpeedMps * seconds
            && (before.Phase is not { } a || after.Phase is not { } b || SamePhase(a, b));
    }
}
