using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Meridian.App;
using Meridian.Core;
using Xunit.Abstractions;
namespace Meridian.Tests;

/// <summary>Tests that show a window or write to the clipboard. Run only if MERIDIAN_LIVE points to a full screenshot.</summary>
public class LiveTests(ITestOutputHelper output)
{
    static readonly string? Shot = Environment.GetEnvironmentVariable("MERIDIAN_LIVE");

    static void OnUi(Action<Dispatcher> body)
    {
        Exception? error = null;
        var t = new Thread(() => { try { body(Dispatcher.CurrentDispatcher); Dispatcher.Run(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start();
        Assert.True(t.Join(TimeSpan.FromSeconds(15)), "timed out");
        if (error is not null) throw error;
    }

    [Theory, InlineData(false), InlineData(true)] public void Window_capture_is_read_and_validated(bool titleBar)
    {
        if (Shot is null) return;
        var log = new List<string>(); Vec3? accepted = null;
        OnUi(ui =>
        {
            var image = new BitmapImage(new Uri(Shot));
            var window = new Window { WindowStyle = titleBar ? WindowStyle.SingleBorderWindow : WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, Left = 0, Top = 0,
                Content = new Image { Source = image, Stretch = System.Windows.Media.Stretch.Fill } };
            window.SourceInitialized += (_, _) => { var d = System.Windows.Media.VisualTreeHelper.GetDpi(window); ((FrameworkElement)window.Content).Width = image.PixelWidth / d.DpiScaleX; ((FrameworkElement)window.Content).Height = image.PixelHeight / d.DpiScaleY; window.SizeToContent = SizeToContent.WidthAndHeight; };
            window.Show();
            var reader = new OverlayReader(); var frames = 0;
            var capture = new GameCapture(System.Diagnostics.Process.GetCurrentProcess().ProcessName, TimeSpan.FromMilliseconds(300));
            capture.StatusChanged += s => { lock (log) log.Add($"status {s}"); };
            capture.Corner += (c, at) =>
            {
                var sw = System.Diagnostics.Stopwatch.StartNew(); var r = reader.Read(c, Bodies.NyxI);
                lock (log) log.Add($"corner {c.Width}x{c.Height}, read in {sw.ElapsedMilliseconds} ms, delay {(DateTimeOffset.UtcNow - at).TotalMilliseconds:F0} ms, {r}");
                if (r.Local is { } p) accepted = p;
                if (++frames >= 2) { capture.Dispose(); ui.InvokeShutdown(); }
            };
            // A still image produces no new frame: vary one pixel.
            var n = 0; new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Render, (_, _) => window.Opacity = 1 - (++n % 2) * 0.002, ui).Start();
            capture.Start();
            new DispatcherTimer(TimeSpan.FromSeconds(8), DispatcherPriority.Normal, (_, _) => ui.InvokeShutdown(), ui).Start();
        });
        log.ForEach(output.WriteLine);
        Assert.NotNull(accepted);
        Assert.InRange((accepted.Value - new Vec3(402058.6, 646131.5, -648855.3)).Length, 0, 0.2);
    }
}
