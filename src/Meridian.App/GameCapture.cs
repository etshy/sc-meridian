using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Graphics.Imaging;
using WinRT;
namespace Meridian.App;

public enum CaptureStatus { GameNotFound, Minimized, Capturing, Failed }

/// <summary>
/// Captures the corner of the game window through Windows Graphics Capture, like OBS.
/// Nothing touches the game process.
/// </summary>
public sealed class GameCapture(string processName = "StarCitizen", TimeSpan? interval = null) : IDisposable
{
    readonly TimeSpan _interval = interval ?? TimeSpan.FromSeconds(1);
    readonly CancellationTokenSource _stop = new();
    IDirect3DDevice? _device;
    Direct3D11CaptureFramePool? _pool;
    GraphicsCaptureSession? _session;
    GraphicsCaptureItem? _item;
    nint _window;
    Windows.Graphics.SizeInt32 _size;
    CaptureStatus? _status;

    /// <summary>Top right corner and exact time of the frame. Raised off the UI thread.</summary>
    public event Action<PixelImage, DateTimeOffset>? Corner;
    public event Action<CaptureStatus>? StatusChanged;

    public void Start() => _ = Task.Run(LoopAsync);

    async Task LoopAsync()
    {
        using var timer = new PeriodicTimer(_interval);
        try
        {
            do
            {
                try { Report(await TickAsync()); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // After a graphics driver reset, the old device is no longer usable.
                    Close(); _device?.Dispose(); _device = null; Report(CaptureStatus.Failed);
                }
            } while (await timer.WaitForNextTickAsync(_stop.Token));
        }
        catch (OperationCanceledException) { }
        finally { Close(); _device?.Dispose(); }
    }

    async Task<CaptureStatus> TickAsync()
    {
        var window = FindWindow();
        if (window == 0) { Close(); return CaptureStatus.GameNotFound; }
        if (IsIconic(window)) return CaptureStatus.Minimized;
        if (window != _window || _pool is null) Open(window);

        // The queue holds old frames: drain them, then wait for the next one.
        while (_pool!.TryGetNextFrame() is { } old) old.Dispose();
        Direct3D11CaptureFrame? frame = null;
        for (var i = 0; i < 25 && (frame = _pool.TryGetNextFrame()) is null; i++) await Task.Delay(10, _stop.Token);
        if (frame is null) return CaptureStatus.Capturing;   // nothing changed on screen
        using (frame)
        {
            if (frame.ContentSize.Width != _size.Width || frame.ContentSize.Height != _size.Height) { Close(); return CaptureStatus.Capturing; }
            var age = Stopwatch.GetElapsedTime(0, Stopwatch.GetTimestamp()) - frame.SystemRelativeTime;
            var at = DateTimeOffset.UtcNow - age;
            using var bitmap = await SoftwareBitmap.CreateCopyFromSurfaceAsync(frame.Surface, BitmapAlphaMode.Ignore);
            var px = new byte[bitmap.PixelWidth * bitmap.PixelHeight * 4];
            bitmap.CopyToBuffer(px.AsBuffer());
            var image = new PixelImage(px, bitmap.PixelWidth, bitmap.PixelHeight);
            var (x, y, width, height) = FindClientArea(window, image.Width, image.Height);
            int w = (int)Math.Round(width * OverlayReader.CornerWidth), h = (int)Math.Round(height * OverlayReader.CornerHeight);
            if (w > 0 && h > 0) Corner?.Invoke(image.Crop(x + width - w, y, w, h), at);
        }
        return CaptureStatus.Capturing;
    }

    void Open(nint window)
    {
        Close();
        _device ??= CreateDevice();
        _item = GraphicsCaptureItem.TryCreateFromWindowId(new((ulong)window)) ?? throw new InvalidOperationException("Windows refused the capture.");
        _size = _item.Size;
        _pool = Direct3D11CaptureFramePool.CreateFreeThreaded(_device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, _size);
        _session = _pool.CreateCaptureSession(_item);
        _session.IsCursorCaptureEnabled = false;
        try { _session.IsBorderRequired = false; } catch (Exception) { /* the yellow border stays, harmless */ }
        _session.StartCapture();
        _window = window;
    }

    void Close()
    {
        _session?.Dispose(); _pool?.Dispose();
        _session = null; _pool = null; _item = null; _window = 0;
    }

    void Report(CaptureStatus s)
    {
        if (s == _status) return;
        _status = s;
        StatusChanged?.Invoke(s);
    }

    nint FindWindow()
    {
        nint found = 0;
        foreach (var p in Process.GetProcessesByName(processName)) using (p) if (found == 0) found = p.MainWindowHandle;
        return found;
    }

    /// <summary>Game area within the window image, without title bar or borders. The whole image if the measurements are inconsistent.</summary>
    internal static (int X, int Y, int Width, int Height) ClientArea(int imageWidth, int imageHeight, int x, int y, int width, int height) =>
        x < 0 || y < 0 || width <= 0 || height <= 0 || x >= imageWidth || y >= imageHeight
            ? (0, 0, imageWidth, imageHeight) : (x, y, Math.Min(width, imageWidth - x), Math.Min(height, imageHeight - y));

    static (int, int, int, int) FindClientArea(nint window, int imageWidth, int imageHeight)
    {
        const int extendedFrameBounds = 9;
        var origin = new Pt();
        if (DwmGetWindowAttribute(window, extendedFrameBounds, out var frame, Marshal.SizeOf<Rc>()) != 0
            || !GetClientRect(window, out var client) || !ClientToScreen(window, ref origin)) return (0, 0, imageWidth, imageHeight);
        return ClientArea(imageWidth, imageHeight, origin.X - frame.Left, origin.Y - frame.Top, client.Right, client.Bottom);
    }

    static IDirect3DDevice CreateDevice()
    {
        const int hardware = 1, bgra = 0x20, sdk = 7;
        Marshal.ThrowExceptionForHR(D3D11CreateDevice(0, hardware, 0, bgra, 0, 0, sdk, out var d3d, out _, out var context));
        Marshal.Release(context);
        try
        {
            var dxgiId = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");
            Marshal.ThrowExceptionForHR(Marshal.QueryInterface(d3d, in dxgiId, out var dxgi));
            try
            {
                Marshal.ThrowExceptionForHR(CreateDirect3D11DeviceFromDXGIDevice(dxgi, out var inspectable));
                try { return MarshalInterface<IDirect3DDevice>.FromAbi(inspectable); }
                finally { Marshal.Release(inspectable); }
            }
            finally { Marshal.Release(dxgi); }
        }
        finally { Marshal.Release(d3d); }
    }

    [DllImport("d3d11.dll")] static extern int D3D11CreateDevice(nint adapter, int driver, nint software, int flags, nint levels, int count, int sdk, out nint device, out int level, out nint context);
    [DllImport("d3d11.dll")] static extern int CreateDirect3D11DeviceFromDXGIDevice(nint dxgi, out nint device);
    struct Pt { public int X, Y; }
    struct Rc { public int Left, Top, Right, Bottom; }
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint window, int attribute, out Rc value, int size);
    [DllImport("user32.dll")] static extern bool GetClientRect(nint window, out Rc client);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint window, ref Pt point);
    [DllImport("user32.dll")] static extern bool IsIconic(nint window);

    public void Dispose() => _stop.Cancel();
}
