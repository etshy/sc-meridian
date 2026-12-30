using System.ComponentModel;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Row of the points table. A refused edit (empty name, full disk) goes back to the previous value.</summary>
public sealed class PointRow(SavedPoint point, Func<SavedPoint, bool> save) : INotifyPropertyChanged
{
    bool _selected;
    public event PropertyChangedEventHandler? PropertyChanged;

    public SavedPoint Point { get; private set; } = point;
    public string Name { get => Point.Name; set { if (value.Trim() is { Length: > 0 } v) Change(Point with { Name = v }); else Refresh(); } }
    public string Category { get => Point.Category; set => Change(Point with { Category = value.Trim() }); }
    public string Note { get => Point.Note; set => Change(Point with { Note = value.Trim() }); }
    public DateTime CreatedAt => Point.CreatedAt.LocalDateTime;
    public bool Selected { get => _selected; set { if (_selected == value) return; _selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }

    public void Update(SavedPoint point) { if (point != Point) { Point = point; Refresh(); } }

    void Change(SavedPoint next) { if (next == Point) return; if (save(next)) Point = next; Refresh(); }
    void Refresh() { foreach (var n in new[] { nameof(Name), nameof(Category), nameof(Note), nameof(CreatedAt) }) PropertyChanged?.Invoke(this, new(n)); }
}
