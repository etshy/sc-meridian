using System.Security.Cryptography;
using System.Text;
namespace Meridian.App;

/// <summary>One window per data folder: two instances would erase each other's points.</summary>
public sealed class SingleInstance : IDisposable
{
    readonly EventWaitHandle _show;
    readonly RegisteredWaitHandle? _wait;

    public bool IsFirst { get; }
    /// <summary>A second launch asks for the window. Raised off the UI thread.</summary>
    public event Action? ShowRequested;

    public SingleInstance(string folder)
    {
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())))[..16];
        _show = new(false, EventResetMode.AutoReset, @"Local\Meridian." + id, out var created);
        IsFirst = created;
        if (created) _wait = ThreadPool.RegisterWaitForSingleObject(_show, (_, _) => ShowRequested?.Invoke(), null, Timeout.Infinite, false);
    }

    public void RequestShow() => _show.Set();
    public void Dispose() { _wait?.Unregister(null); _show.Dispose(); }
}
