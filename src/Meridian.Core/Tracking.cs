namespace Meridian.Core;

public enum FixState { Lost, Measured, Estimated, Old }

/// <summary>The useful part of the telemetry. It contains no coordinates.</summary>
public sealed record TelemetrySample(DateTimeOffset At, bool Piloting, double SpeedMps, double VerticalMps, double HeadingDeg, bool QuantumTraveling);

/// <param name="MeasuredAt">Time of the last real fix, even if the position has been estimated since.</param>
/// <param name="Approximate">Fix converted with a rotation measured more than 24 h ago.</param>
public sealed record PositionView(FixState State, Vec3? Local, DateTimeOffset? MeasuredAt, double UncertaintyM, double? HeadingDeg, bool Approximate = false);

/// <summary>Keeps the last measured position and extends it with telemetry, never hiding that it is an estimate.</summary>
public sealed class PositionTracker(Body body)
{
    static readonly TimeSpan FreshFor = TimeSpan.FromSeconds(5), MaxGap = TimeSpan.FromSeconds(2), MaxAway = TimeSpan.FromSeconds(60), MaxPhaseAge = TimeSpan.FromHours(24);
    const double BaseUncertaintyM = 50, DriftRatio = 0.10;

    Vec3? _local;
    DateTimeOffset _measuredAt;
    double _estimatedM;
    TimeSpan _away;        // time spent away from the controls since the fix
    TelemetrySample? _last;
    DateTimeOffset _sampledAt;   // actual time of the last sample, which fixes do not refresh
    bool _broken;          // a telemetry gap: the estimate is worthless from then on
    bool _approximate;
    readonly List<Vec3> _seen = [];
    (Vec3 System, DateTimeOffset At, string? Result)? _lastCopy;
    const int MaxSeen = 500;

    /// <summary>/showlocation positions already seen: the ground rotates, so an old copy would give a wrong place.</summary>
    public IReadOnlyList<Vec3> Seen { get => _seen; init => _seen = [.. value]; }

    public Phase? Phase { get; set; }

    /// <summary>Validated screen reading or typed position.</summary>
    public void OnLocalPosition(Vec3 local, DateTimeOffset at) => Set(local, at, false);

    void Set(Vec3 local, DateTimeOffset at, bool approximate)
    {
        if (_local is not null && at < _measuredAt) return;
        (_local, _measuredAt, _estimatedM, _away, _broken, _approximate) = (local, at, 0, TimeSpan.Zero, false, approximate);
        if (_last is { } s && s.At < at) _last = s with { At = at };   // do not count the path flown before the fix twice
    }

    /// <returns>Null if the position is accepted, otherwise the reason it was refused.</returns>
    public string? OnShowLocation(Vec3 system, DateTimeOffset at)
    {
        // Windows sometimes reports the same copy twice.
        if (_lastCopy is { } last && last.System == system && (at - last.At).Duration() < TimeSpan.FromSeconds(2)) return last.Result;
        var result = Convert(system, at);
        _lastCopy = (system, at, result);
        return result;
    }

    string? Convert(Vec3 system, DateTimeOffset at)
    {
        if (_seen.Contains(system)) return "This /showlocation was already copied: type the command again in game.";
        // Remembered even if refused below: it will be out of date by the time the rotation is known.
        _seen.Add(system);
        if (_seen.Count > MaxSeen) _seen.RemoveAt(0);
        if (!body.IsNear(system - body.Center)) { _local = null; return $"This position is outside {body.Name}."; }
        if (Phase is not { } phase) return "Planet rotation unknown: show r_DisplayInfo 1 for a few seconds, then type /showlocation again.";
        Set(Rotation.ToLocal(body, phase, system, at), at, at - phase.MeasuredAt > MaxPhaseAge);
        return null;
    }

    public void OnTelemetry(TelemetrySample s)
    {
        var previous = _last;
        _last = s;
        _sampledAt = s.At;
        if (_local is not { } local) return;
        if (s.QuantumTraveling) { _local = null; return; }
        if (previous is null || s.At <= previous.At) return;
        var elapsed = s.At - previous.At;
        if (elapsed > MaxGap)
        {
            _away += elapsed;
            _broken |= s.Piloting || previous.Piloting || _away > MaxAway;
            return;
        }
        if (!s.Piloting || !previous.Piloting)
        {
            _away += elapsed;
            if (_away > MaxAway) _broken = true;
            return;
        }
        if (_broken) return;
        var distance = Math.Sqrt(Math.Max(0, s.SpeedMps * s.SpeedMps - s.VerticalMps * s.VerticalMps)) * elapsed.TotalSeconds;
        _local = Geo.Advance(local, s.HeadingDeg, distance);
        _estimatedM += distance;
    }

    public PositionView Current(DateTimeOffset now)
    {
        double? heading = _last is { Piloting: true } l && now - _sampledAt <= MaxGap ? l.HeadingDeg : null;
        if (_local is not { } p) return new(FixState.Lost, null, null, 0, heading);
        var state = now - _measuredAt < FreshFor ? FixState.Measured : heading is not null && !_broken ? FixState.Estimated : FixState.Old;
        return new(state, p, _measuredAt, BaseUncertaintyM + DriftRatio * _estimatedM, heading, _approximate);
    }
}
