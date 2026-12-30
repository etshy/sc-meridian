using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Settings shown over the map. Decides nothing: every action is passed up to the window.</summary>
public partial class SettingsPane : UserControl
{
    readonly ObservableCollection<PointRow> _rows = [];
    readonly ICollectionView _view;
    IReadOnlyList<SavedPoint> _latest = [];
    bool _showing;

    public event Action? CloseRequested, ForgetRequested, GameMapRequested, LocateGameRequested, ChooseGameRequested;
    public event Action<bool>? ReadScreenChanged;
    public event Action<string>? HotKeyRequested, ConnectRequested;
    /// <summary>Saves the modified points; false if that is impossible.</summary>
    public Func<IReadOnlyList<SavedPoint>, bool> SavePoints { get; set; } = _ => false;
    public Action<IReadOnlyList<SavedPoint>> DeletePoints { get; set; } = _ => { };

    public SettingsPane()
    {
        InitializeComponent();
        _view = CollectionViewSource.GetDefaultView(_rows);
        _view.Filter = o => Matches((PointRow)o);
        _view.SortDescriptions.Add(new(nameof(PointRow.Name), ListSortDirection.Ascending));
        Points.ItemsSource = _view;
        foreach (var (column, max) in new[] { (NameColumn, 100), (CategoryColumn, 50), (NoteColumn, 1000) })
        {
            var style = new Style(typeof(TextBox), (Style?)TryFindResource(typeof(TextBox)));
            style.Setters.Add(new Setter(TextBox.MaxLengthProperty, max));
            column.EditingElementStyle = style;
        }
        KeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; CloseRequested?.Invoke(); } };
        Nav.SelectedIndex = 0;
    }

    IEnumerable<PointRow> Checked => _rows.Where(r => r.Selected);
    bool Matches(PointRow r) => ListFilter.Points([r.Point], PointFilter.Text, new HashSet<string>()).Any();

    /// <summary>Updates the table row by row, keeping the sort order and the ticked boxes.</summary>
    public void ShowPoints(IReadOnlyList<SavedPoint> points)
    {
        // Committing an edit in progress saves the point, which calls this method again: only the latest state counts.
        _latest = points;
        if (_showing) return;
        _showing = true;
        try
        {
            if (points.Count != _rows.Count || _rows.Any(r => points.All(p => p.Id != r.Point.Id))) CommitEdits();
            Sync(_latest);
        }
        finally { _showing = false; }
    }

    void Sync(IReadOnlyList<SavedPoint> points)
    {
        var next = points.ToDictionary(p => p.Id);
        var gone = _rows.Where(r => !next.ContainsKey(r.Point.Id)).ToList();
        var known = _rows.Select(r => r.Point.Id).ToHashSet();
        var added = points.Where(p => !known.Contains(p.Id)).ToList();
        foreach (var r in gone) _rows.Remove(r);
        foreach (var r in _rows) r.Update(next[r.Point.Id]);
        foreach (var p in added)
        {
            var row = new PointRow(p, x => SavePoints([x]));
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(PointRow.Selected)) ShowSelection(); };
            _rows.Add(row);
        }
        BulkCategory.ItemsSource = points.Select(p => p.Category).Where(c => c.Length > 0).Distinct().Order().ToList();
        ShowSelection();
    }

    public void CommitEdits() { Points.CommitEdit(DataGridEditingUnit.Cell, true); Points.CommitEdit(DataGridEditingUnit.Row, true); }

    void ShowSelection()
    {
        var n = Checked.Count(); var shown = _rows.Count(Matches);
        ApplyCategory.IsEnabled = Delete.IsEnabled = n > 0;
        Delete.Content = n > 0 ? $"Delete ({n})" : "Delete";
        All.IsChecked = shown > 0 && n == shown; All.IsEnabled = shown > 0;
        NoPoints.Text = _rows.Count == 0 ? "No points. Mark your position or click on the map." : "No point matches the filter.";
        NoPoints.Visibility = shown == 0 ? Visibility.Visible : Visibility.Collapsed;
        Points.Visibility = shown == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void PointFilter_TextChanged(object sender, TextChangedEventArgs e)
    {
        CommitEdits();
        _view.Refresh();
        foreach (var r in Checked.Where(r => !Matches(r)).ToList()) r.Selected = false;   // never act on a hidden point
        ShowSelection();
    }

    void All_Click(object sender, RoutedEventArgs e) { var on = All.IsChecked == true; foreach (var r in _rows.Where(Matches).ToList()) r.Selected = on; }
    void ApplyCategory_Click(object sender, RoutedEventArgs e)
    {
        CommitEdits();
        var category = BulkCategory.Text.Trim(); if (category.Length > 50) category = category[..50];
        SavePoints(Checked.Select(r => r.Point with { Category = category }).ToList());
    }
    void Delete_Click(object sender, RoutedEventArgs e) { CommitEdits(); DeletePoints(Checked.Select(r => r.Point).ToList()); }

    void Nav_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        CommitEdits();
        for (var i = 0; i < Pages.Children.Count; i++) Pages.Children[i].Visibility = i == Nav.SelectedIndex ? Visibility.Visible : Visibility.Collapsed;
    }
    void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke();
    void ReadScreen_Click(object sender, RoutedEventArgs e) => ReadScreenChanged?.Invoke(ReadScreen.IsChecked == true);
    void HotKey_Click(object sender, RoutedEventArgs e) => HotKeyRequested?.Invoke(HotKeyText.Text.Trim());
    void Connect_Click(object sender, RoutedEventArgs e) => ConnectRequested?.Invoke(Passphrase.Password.Trim());
    void Forget_Click(object sender, RoutedEventArgs e) => ForgetRequested?.Invoke();
    void CreateGameMap_Click(object sender, RoutedEventArgs e) => GameMapRequested?.Invoke();
    void LocateGame_Click(object sender, RoutedEventArgs e) => LocateGameRequested?.Invoke();
    void ChooseGame_Click(object sender, RoutedEventArgs e) => ChooseGameRequested?.Invoke();
}
