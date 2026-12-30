using System.Net.Http;
using Grpc.Core;
using Grpc.Net.Client;
using Meridian.Core;
using Sc.Game.Telemetry.V1;
namespace Meridian.App;

public enum TelemetryStatus { Off, Connecting, Connected, WrongPassphrase, Unavailable }

/// <summary>
/// Reads the game's official telemetry, on this machine only. Calls nothing but TelemetryStream:
/// no action is ever sent to the game. Events are raised off the UI thread.
/// </summary>
public sealed class TelemetryClient(int port = 2942, TimeSpan? retry = null) : IAsyncDisposable
{
    const double MaxSpeedMps = 1e6;
    readonly TimeSpan _retry = retry ?? TimeSpan.FromSeconds(5);
    CancellationTokenSource? _stop;
    Task _loop = Task.CompletedTask;
    TelemetryStatus _status = TelemetryStatus.Off;

    public event Action<TelemetrySample>? Sample;
    public event Action<TelemetryStatus>? StatusChanged;

    /// <summary>Call only while stopped.</summary>
    public void Start(string passphrase)
    {
        if (_stop is not null) throw new InvalidOperationException("Telemetry already started.");
        _stop = new();
        var token = _stop.Token;
        _loop = Task.Run(() => LoopAsync(passphrase, token));
    }

    public async Task StopAsync()
    {
        if (_stop is not { } stop) return;
        stop.Cancel();
        await _loop.ConfigureAwait(false);
        stop.Dispose();
        _stop = null;
        Report(TelemetryStatus.Off);
    }

    async Task LoopAsync(string passphrase, CancellationToken stop)
    {
        // No proxy and no redirect: the passphrase must not leave this machine.
        using var channel = GrpcChannel.ForAddress($"http://127.0.0.1:{port}", new()
        {
            HttpHandler = new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false, ConnectTimeout = TimeSpan.FromSeconds(3) },
            DisposeHttpClient = true
        });
        var client = new GameTelemetryService.GameTelemetryServiceClient(channel);
        Report(TelemetryStatus.Connecting);
        while (!stop.IsCancellationRequested)
        {
            try
            {
                using var call = client.TelemetryStream(new(), new Metadata { { "authorization", "Bearer " + passphrase } }, cancellationToken: stop);
                while (await call.ResponseStream.MoveNext(stop).ConfigureAwait(false))
                {
                    Report(TelemetryStatus.Connected);
                    Sample?.Invoke(Map(call.ResponseStream.Current, DateTimeOffset.UtcNow));
                }
            }
            catch (Exception) when (stop.IsCancellationRequested) { return; }
            catch (RpcException e) when (e.StatusCode == StatusCode.Unauthenticated) { Report(TelemetryStatus.WrongPassphrase); return; }
            catch (Exception) { /* game closed, telemetry off or stream interrupted: try again */ }
            Report(TelemetryStatus.Unavailable);
            try { await Task.Delay(_retry, stop).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
        }
    }

    void Report(TelemetryStatus s)
    {
        if (s == _status) return;
        _status = s;
        StatusChanged?.Invoke(s);
    }

    /// <summary>Keeps only what helps extend the position. "Piloting" requires flying near a planet.</summary>
    public static TelemetrySample Map(TelemetryStreamResponse frame, DateTimeOffset at)
    {
        var state = frame.Vehicle?.State;
        var quantum = state?.QuantumTravel is { } q && (q.HasEtaSeconds || q.State == QuantumTravelState.Traveling);
        if (state?.Flight?.Instruments is not { HasAltitude: true } i
            || !(i.Speed >= 0 && i.Speed <= MaxSpeedMps) || !float.IsFinite(i.VerticalSpeedIndicator) || !float.IsFinite(i.Heading))
            return new(at, false, 0, 0, 0, quantum);
        var landed = state.Flight.State?.IsLanded == true;
        return new(at, true, landed ? 0 : i.Speed, landed ? 0 : i.VerticalSpeedIndicator, i.Heading, quantum);
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
