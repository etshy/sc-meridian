using System.IO;
using System.Text.Json;
using Meridian.Core;
namespace Meridian.App;

public sealed record SessionState(Phase? Phase, IReadOnlyList<Vec3>? Seen);

/// <summary>Connects screen readings, /showlocation and telemetry. Access is locked: each source has its own thread.</summary>
public sealed class Session
{
    readonly object _lock = new();
    readonly string _file;
    readonly ReadingValidator _validator;
    readonly PositionTracker _tracker;

    public Session(Body body, string stateFile, string gameBuild)
    {
        _file = stateFile;
        _validator = new(body, gameBuild);
        var state = Load();
        _tracker = new(body) { Seen = state?.Seen ?? [] };
        if (state?.Phase is { } p && p.GameBuild == gameBuild && double.IsFinite(p.Deg)) _validator.Phase = _tracker.Phase = p;
    }

    /// <returns>True if the reading is certain and was accepted.</returns>
    public bool OnReading(OverlayReading r, DateTimeOffset at)
    {
        lock (_lock)
        {
            if (_validator.Check(r, at) is not { } p) return false;
            _tracker.Phase = _validator.Phase;
            _tracker.OnLocalPosition(p, at);
            return true;
        }
    }

    public string? OnShowLocation(Vec3 system, DateTimeOffset at) { lock (_lock) return _tracker.OnShowLocation(system, at); }
    public void OnManual(Vec3 local, DateTimeOffset at) { lock (_lock) _tracker.OnLocalPosition(local, at); }
    public void OnTelemetry(TelemetrySample s) { lock (_lock) _tracker.OnTelemetry(s); }
    public PositionView Current(DateTimeOffset now) { lock (_lock) return _tracker.Current(now); }

    public void SaveState()
    {
        SessionState s;
        lock (_lock) s = new(_tracker.Phase, [.. _tracker.Seen]);
        AppFiles.WriteText(_file, JsonSerializer.Serialize(s, Compact));
    }

    static readonly JsonSerializerOptions Compact = new() { IgnoreReadOnlyProperties = true };

    SessionState? Load()
    {
        try { return File.Exists(_file) ? JsonSerializer.Deserialize<SessionState>(File.ReadAllText(_file)) : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}
