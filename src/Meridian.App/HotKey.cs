using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;
namespace Meridian.App;

/// <summary>Global keyboard shortcut, active even when the game has focus.</summary>
public sealed class HotKey : IDisposable
{
    const int Id = 1, WmHotKey = 0x0312, NoRepeat = 0x4000;
    readonly HwndSource _source = new(new HwndSourceParameters("Meridian.HotKey") { ParentWindow = -3 });

    public event Action? Pressed;

    public HotKey() => _source.AddHook((nint _, int msg, nint _, nint _, ref bool handled) =>
    {
        if (msg == WmHotKey) { handled = true; Pressed?.Invoke(); }
        return 0;
    });

    /// <returns>False if the combination is invalid or already taken by another program.</returns>
    public bool Register(string text)
    {
        UnregisterHotKey(_source.Handle, Id);
        return TryParse(text, out var g) && RegisterHotKey(_source.Handle, Id, (int)g.Modifiers | NoRepeat, KeyInterop.VirtualKeyFromKey(g.Key));
    }

    /// <summary>One key with at least one modifier, for example "Ctrl+Alt+M".</summary>
    public static bool TryParse(string text, out (Key Key, ModifierKeys Modifiers) gesture)
    {
        gesture = default;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var modifiers = ModifierKeys.None;
        foreach (var p in parts[..^1])
            switch (p.ToLowerInvariant())
            {
                case "ctrl": modifiers |= ModifierKeys.Control; break;
                case "alt": modifiers |= ModifierKeys.Alt; break;
                case "shift": modifiers |= ModifierKeys.Shift; break;
                default: return false;
            }
        var name = parts[^1].Length == 1 && char.IsDigit(parts[^1][0]) ? "D" + parts[^1] : parts[^1];
        if (modifiers == 0 || name.Length == 0 || char.IsDigit(name[0]) || !Enum.TryParse<Key>(name, true, out var key) || key == Key.None) return false;
        gesture = (key, modifiers);
        return true;
    }

    public void Dispose() { UnregisterHotKey(_source.Handle, Id); _source.Dispose(); }

    [DllImport("user32.dll")] static extern bool RegisterHotKey(nint window, int id, int modifiers, int key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(nint window, int id);
}
