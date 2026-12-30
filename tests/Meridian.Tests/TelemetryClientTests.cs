using System.Collections.Concurrent;
using System.IO;
using System.Text;
using Grpc.Core;
using Meridian.App;
using Meridian.Core;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Sc.Game.Telemetry.V1;
namespace Meridian.Tests;

public class TelemetryClientTests
{
    static readonly DateTimeOffset T = new(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);

    static TelemetryStreamResponse Flight(float speed = 120, float vertical = -3, float heading = 45, float? altitude = 900, bool landed = false)
    {
        var i = new VehicleFlightInstruments { Speed = speed, VerticalSpeedIndicator = vertical, Heading = heading };
        if (altitude is { } a) i.Altitude = a;
        return new() { Vehicle = new() { State = new() { Flight = new() { State = new() { IsLanded = landed }, Instruments = i } } } };
    }

    [Fact] public void Instruments_are_copied() => Assert.Equal(new TelemetrySample(T, true, 120, -3, 45, false), TelemetryClient.Map(Flight(), T));
    [Fact] public void On_foot() => Assert.Equal(new TelemetrySample(T, false, 0, 0, 0, false), TelemetryClient.Map(new(), T));
    [Fact] public void Vehicle_not_flying() => Assert.False(TelemetryClient.Map(new() { Vehicle = new() { State = new() } }, T).Piloting);
    [Fact] public void Far_from_a_planet_is_not_tracked() => Assert.False(TelemetryClient.Map(Flight(altitude: null), T).Piloting);
    [Fact] public void Landed_means_zero_speed() { var s = TelemetryClient.Map(Flight(speed: 700, landed: true), T); Assert.True(s.Piloting); Assert.Equal(0, s.SpeedMps); }
    [Theory, InlineData(float.NaN, 0, 0), InlineData(1, float.PositiveInfinity, 0), InlineData(1, 0, float.NaN), InlineData(-5, 0, 0), InlineData(1e9f, 0, 0)]
    public void Absurd_value_is_ignored(float speed, float vertical, float heading)
    {
        var s = TelemetryClient.Map(Flight(speed, vertical, heading), T); Assert.False(s.Piloting); Assert.Equal((0d, 0d, 0d), (s.SpeedMps, s.VerticalMps, s.HeadingDeg));
    }
    [Fact] public void Quantum()
    {
        var f = Flight(); f.Vehicle.State.QuantumTravel = new() { EtaSeconds = 12 }; Assert.True(TelemetryClient.Map(f, T).QuantumTraveling);
        f.Vehicle.State.QuantumTravel = new() { State = QuantumTravelState.Traveling }; Assert.True(TelemetryClient.Map(f, T).QuantumTraveling);
        f.Vehicle.State.QuantumTravel = new() { State = QuantumTravelState.Cooldown }; Assert.False(TelemetryClient.Map(f, T).QuantumTraveling);
    }

    // --- Fake game server
    sealed class Game { public string Pass = "right"; public int Calls; public CancellationTokenSource Regenerated = new(); public StatusCode? Fail; }
    sealed class Service(Game game) : GameTelemetryService.GameTelemetryServiceBase
    {
        public override async Task TelemetryStream(TelemetryStreamRequest r, IServerStreamWriter<TelemetryStreamResponse> w, ServerCallContext c)
        {
            Interlocked.Increment(ref game.Calls);
            if (game.Fail is { } f) { game.Fail = null; throw new RpcException(new(f, "")); }
            if (c.RequestHeaders.GetValue("authorization") != "Bearer " + game.Pass) throw new RpcException(new(StatusCode.Unauthenticated, ""));
            while (!c.CancellationToken.IsCancellationRequested)
            {
                if (game.Regenerated.IsCancellationRequested) throw new RpcException(new(StatusCode.Unauthenticated, ""));
                await w.WriteAsync(Flight()); await Task.Delay(20);
            }
        }
    }
    static async Task<(WebApplication App, int Port)> Serve(Game game, int fixedPort = 0)
    {
        var b = WebApplication.CreateSlimBuilder(); b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => k.Listen(System.Net.IPAddress.Loopback, fixedPort, o => o.Protocols = HttpProtocols.Http2));
        b.Services.AddGrpc(); b.Services.AddSingleton(game);
        var app = b.Build(); app.MapGrpcService<Service>(); await app.StartAsync();
        return (app, new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First()).Port);
    }
    static async Task Until(Func<bool> done) { for (var i = 0; i < 250 && !done(); i++) await Task.Delay(20); Assert.True(done(), "timed out"); }
    static (TelemetryClient, ConcurrentQueue<TelemetryStatus>, ConcurrentQueue<TelemetrySample>) Client(int port)
    {
        var c = new TelemetryClient(port, TimeSpan.FromMilliseconds(100)); var st = new ConcurrentQueue<TelemetryStatus>(); var sa = new ConcurrentQueue<TelemetrySample>();
        c.StatusChanged += st.Enqueue; c.Sample += sa.Enqueue; return (c, st, sa);
    }

    [Fact] public async Task Connects_then_stops()
    {
        var (app, port) = await Serve(new()); await using var _ = app; var (c, status, samples) = Client(port);
        c.Start("right"); await Until(() => samples.Count > 3); Assert.Equal([TelemetryStatus.Connecting, TelemetryStatus.Connected], status);
        await c.StopAsync(); var n = samples.Count; await Task.Delay(100); Assert.Equal(n, samples.Count); Assert.Equal(TelemetryStatus.Off, status.Last());
    }
    [Fact] public async Task Wrong_passphrase_is_not_retried()
    {
        var game = new Game(); var (app, port) = await Serve(game); await using var _ = app; var (c, status, _) = Client(port); await using var __ = c;
        c.Start("wrong"); await Until(() => status.Contains(TelemetryStatus.WrongPassphrase)); await Task.Delay(400); Assert.Equal(1, game.Calls);
    }
    [Fact] public async Task Passphrase_regenerated_during_the_stream()
    {
        var game = new Game(); var (app, port) = await Serve(game); await using var _ = app; var (c, status, samples) = Client(port); await using var __ = c;
        c.Start("right"); await Until(() => !samples.IsEmpty); game.Regenerated.Cancel(); await Until(() => status.Last() == TelemetryStatus.WrongPassphrase);
    }
    [Theory, InlineData(StatusCode.ResourceExhausted), InlineData(StatusCode.Unavailable)]
    public async Task Temporary_refusal_then_recovery(StatusCode code)
    {
        var (app, port) = await Serve(new() { Fail = code }); await using var _ = app; var (c, status, samples) = Client(port); await using var __ = c;
        c.Start("right"); await Until(() => !samples.IsEmpty); Assert.Contains(TelemetryStatus.Unavailable, status); Assert.Equal(TelemetryStatus.Connected, status.Last());
    }
    /// <summary>Fake game on the real port, for trying out the application. Run only if MERIDIAN_SERVE gives a duration in seconds.</summary>
    [Fact] public async Task Fake_game_for_manual_testing()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("MERIDIAN_SERVE"), out var seconds)) return;
        var (app, _) = await Serve(new(), 2942); await using var __ = app; await Task.Delay(TimeSpan.FromSeconds(seconds));
    }
    [Fact] public async Task Game_closed() { var (c, status, _) = Client(1); await using var __ = c; c.Start("right"); await Until(() => status.Contains(TelemetryStatus.Unavailable)); }

    // --- Passphrase
    [Theory, InlineData("abc-123", true), InlineData("", false), InlineData("é", false), InlineData("a\nb", false), InlineData("two words", true)]
    public void Passphrase_validity(string p, bool ok) => Assert.Equal(ok, SecretStore.IsValid(p));
    [Fact] public void Too_long() => Assert.False(SecretStore.IsValid(new('a', 129)));
    [Fact] public void Secret_is_encrypted_read_back_then_erased()
    {
        var f = Path.Combine(Directory.CreateTempSubdirectory("meridian-test").FullName, "p.bin"); var s = new SecretStore(f);
        Assert.Null(s.Load()); s.Save("SECRET-xyz"); Assert.Equal("SECRET-xyz", s.Load());
        Assert.DoesNotContain("SECRET", Encoding.Latin1.GetString(File.ReadAllBytes(f)));
        File.WriteAllBytes(f, [1, 2, 3]); Assert.Null(s.Load()); s.Clear(); Assert.False(File.Exists(f)); Directory.Delete(Path.GetDirectoryName(f)!);
    }
}
