using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Spots /showlocation text in the clipboard. Any other text is ignored, never kept.</summary>
public sealed class ClipboardWatcher : IDisposable
{
    const int WmClipboardUpdate = 0x031D;
    readonly HwndSource _source;

    /// <summary>Position in the system and time of the copy, on the UI thread.</summary>
    public event Action<Vec3, DateTimeOffset>? LocationCopied;

    public ClipboardWatcher()
    {
        _source = new HwndSource(new HwndSourceParameters("Meridian.Clipboard") { ParentWindow = -3 /* message-only window */ });
        _source.AddHook(OnMessage);
        if (!AddClipboardFormatListener(_source.Handle)) throw new InvalidOperationException("Windows refused clipboard monitoring.");
    }

    nint OnMessage(nint hwnd, int msg, nint w, nint l, ref bool handled)
    {
        if (msg != WmClipboardUpdate) return 0;
        var at = DateTimeOffset.UtcNow;
        try
        {
            if (Clipboard.ContainsText() && ShowLocationParser.TryParse(Clipboard.GetText(), out var system)) LocationCopied?.Invoke(system, at);
        }
        catch (COMException) { /* clipboard held by another program */ }
        return 0;
    }

    public void Dispose()
    {
        RemoveClipboardFormatListener(_source.Handle);
        _source.Dispose();
    }

    [DllImport("user32.dll")] static extern bool AddClipboardFormatListener(nint window);
    [DllImport("user32.dll")] static extern bool RemoveClipboardFormatListener(nint window);
}
