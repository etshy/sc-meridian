#pragma warning disable WPF0001
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Meridian.App;
using Meridian.Core;
namespace Meridian.Tests;

/// <summary>Walks through the real window. Run only if MERIDIAN_UI points to an image folder and MERIDIAN_DATA to a disposable data folder. Star Citizen must be installed.</summary>
public class InterfaceTests
{
    static readonly string? Out = Environment.GetEnvironmentVariable("MERIDIAN_UI");
    static T Get<T>(FrameworkElement w, string name) where T : class => (T)w.FindName(name)!;
    static void Click(ButtonBase b) { if (b is ToggleButton t) t.IsChecked = t.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); }
    static Button Labelled(DependencyObject root, string text) => All(root).OfType<Button>().First(b => b.Content as string == text);
    static IEnumerable<DependencyObject> All(DependencyObject o)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var c = VisualTreeHelper.GetChild(o, i); yield return c; foreach (var x in All(c)) yield return x; }
    }
    static void Wait() { var f = new DispatcherFrame(); new DispatcherTimer(TimeSpan.FromMilliseconds(700), DispatcherPriority.Background, (s, _) => { ((DispatcherTimer)s!).Stop(); f.Continue = false; }, Dispatcher.CurrentDispatcher).Start(); Dispatcher.PushFrame(f); }
    static void Shoot(Window w, string name)
    {
        Wait();
        var c = (FrameworkElement)w.Content; var b = new RenderTargetBitmap((int)c.ActualWidth, (int)c.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var v = new DrawingVisual(); using (var d = v.RenderOpen()) { d.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), null, new(0, 0, c.ActualWidth, c.ActualHeight)); d.DrawRectangle(new VisualBrush(c) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new(0, 0, c.ActualWidth, c.ActualHeight) }, null, new(0, 0, c.ActualWidth, c.ActualHeight)); }
        b.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var s = File.Create(Path.Combine(Out!, name + ".png")); e.Save(s);
    }

    [Fact] public void Walkthrough()
    {
        if (Out is null) return;
        Assert.NotNull(Environment.GetEnvironmentVariable("MERIDIAN_DATA"));
        Exception? error = null;
        var t = new Thread(() => { try { Run(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA); t.Start(); Assert.True(t.Join(120_000), "timed out");
        if (error is not null) throw new Exception(error.ToString());
    }

    static void Run()
    {
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());   // as during a real click
        var app = new Application { ThemeMode = ThemeMode.Dark, ShutdownMode = ShutdownMode.OnExplicitShutdown };
        AppFiles.Save(new Settings(HotKey: "Ctrl+Alt+Shift+F11", ReadScreen: false, Follow: false));
        var at = new DateTimeOffset(2026, 12, 29, 22, 41, 25, TimeSpan.Zero);
        SavedPoint P(string n, string c, Vec3 v) => new(Guid.NewGuid(), n, c, "", v, false, at);
        new PointStore(AppFiles.Points).Save([P("Swamp 1", "Swamp", new(402058.6, 646131.5, -648855.3)), P("North ore", "Ore", new(700000, 300000, 648000)), P("Wreck", "", new(900000, -300000, 316000))]);
        File.Delete(AppFiles.GameMap); File.Delete(AppFiles.GameSurface); File.Delete(AppFiles.Places);
        var installed = GameInstall.Detect(); Assert.NotNull(installed);
        var w = new MainWindow { ShowActivated = false }; w.Show(); Wait();
        var search = Get<TextBox>(w, "Search"); var points = Get<ListBox>(w, "PointList"); var places = Get<ListBox>(w, "PlaceList"); var pane = Get<SettingsPane>(w, "Pane");
        IReadOnlyList<SavedPoint> Saved() => new PointStore(AppFiles.Points).Load();
        var first = Get<FrameworkElement>(w, "FirstRun"); var map = Get<MapControl>(w, "Map");
        Assert.Equal(Visibility.Visible, first.Visibility); Assert.Empty(places.Items); Shoot(w, "0-empty");

        // First map creation, from the welcome panel.
        var create = Get<Button>(w, "FirstCreate"); var clock = System.Diagnostics.Stopwatch.StartNew(); Click(create);
        while (!create.IsEnabled && clock.Elapsed.TotalSeconds < 80) Wait();
        File.WriteAllText(Path.Combine(Out!, "map.txt"), $"{clock.Elapsed.TotalSeconds:0} s, {new FileInfo(AppFiles.GameMap).Length / 1e6:0.0} MB, {AppFiles.LoadSettings().GameMapBuild}");
        Assert.Equal(Visibility.Collapsed, first.Visibility); Shoot(w, "1-start");
        var known = GamePlaces.Load(AppFiles.Places)!; var jumps = known.Where(p => p.QuantumTarget).ToList();
        Assert.Equal(known.Count, places.Items.Count);   // the whole list, nothing cut off
        Assert.Equal(25, jumps.Count); Assert.Contains(jumps, p => p.Name == "Martucci's Main Site" && p.Where == "Little Tract, Holcomb Territories"); Assert.DoesNotContain(known, p => p.Name == "Little Tract");
        // Absolute position that the game writes in the same place's record.
        Assert.InRange((jumps.Single(p => p.Name == "Nam's Hub").Local - new Vec3(-211303.39, -549283.04, 808532.09)).Length, 0, 5);
        Assert.Contains($"({known.Count})", (string)Get<TabItem>(w, "PlacesTab").Header);
        Get<TabControl>(w, "Lists").SelectedItem = Get<TabItem>(w, "PlacesTab"); Wait(); places.ScrollIntoView(places.Items[^1]); Shoot(w, "1-end-of-list");
        Assert.InRange(All(places).OfType<ListBoxItem>().Count(), 1, 60);   // only visible rows are created
        Get<TabControl>(w, "Lists").SelectedIndex = 0;

        search.Text = "402.0586 / 646.1315 / -648.8553"; Shoot(w, "2-coordinates");
        Click(Labelled(Get<StackPanel>(w, "PastedPanel"), "I am here")); Assert.Equal("", search.Text);
        Assert.NotEqual("Unknown position", Get<TextBlock>(w, "PositionState").Text);
        Assert.Contains("-40.452° / 58.108°", Get<TextBlock>(w, "PositionDetail").Text);   // same format whatever the Windows region

        points.SelectedIndex = 1; Click(Get<ToggleButton>(w, "LayersToggle")); Shoot(w, "3-target-layers");
        Click(Get<Button>(w, "EditTarget")); Get<TextBox>(w, "EditName").Text = "Edited ore"; Shoot(w, "4-editor");
        Click(Get<Button>(w, "OpenSettings"));   // opening the settings keeps the edit
        Assert.Contains(Saved(), p => p.Name == "Edited ore"); Assert.Equal("Edited ore", Get<TextBlock>(w, "TargetName").Text);
        var grid = Get<DataGrid>(pane, "Points"); var rows = grid.Items.Cast<PointRow>().ToList(); Assert.Equal(3, rows.Count);
        rows[0].Selected = rows[1].Selected = true; Shoot(w, "5-my-points");
        Get<ComboBox>(pane, "BulkCategory").Text = "Loot"; Click(Get<Button>(pane, "ApplyCategory"));
        Assert.Equal(2, Saved().Count(p => p.Category == "Loot"));
        Get<TextBox>(pane, "PointFilter").Text = "zzz"; Assert.False(Get<Button>(pane, "Delete").IsEnabled); Assert.All(rows, r => Assert.False(r.Selected));
        Get<TextBox>(pane, "PointFilter").Text = ""; Wait();

        // Marking while a table cell is being edited must neither crash nor lose the text.
        grid.CurrentCell = new(grid.Items[0], grid.Columns[3]); grid.Focus(); Assert.True(grid.BeginEdit()); Wait();
        All(grid).OfType<TextBox>().First().Text = "unfinished note";
        Click(Get<Button>(w, "MarkMe")); Wait();
        Assert.Equal(4, Saved().Count); Assert.Contains(Saved(), p => p.Note == "unfinished note"); Assert.Equal(4, grid.Items.Count);
        Shoot(w, "6-marked-from-settings");
        for (var i = 1; i < 6; i++) { Get<ListBox>(pane, "Nav").SelectedIndex = i; if (i is 1 or 2 or 4) Shoot(w, $"7-page-{i}"); }
        Get<ListBox>(pane, "Nav").SelectedIndex = 0;
        places.SelectedIndex = 0; Assert.Equal(Visibility.Collapsed, pane.Visibility);

        search.Text = "martucci"; Assert.Equal(2, places.Items.Count); places.SelectedIndex = 0; Shoot(w, "8-martucci"); places.SelectedIndex = 1; map.CenterOn(jumps.Single(p => p.Name == "Martucci's Main Site").Local, 40); Shoot(w, "8-crosshair"); Click(Get<Button>(w, "ClearSearch")); Assert.Equal("", search.Text);
        search.Text = "keern"; Assert.Same(Get<TabItem>(w, "PlacesTab"), Get<TabControl>(w, "Lists").SelectedItem); Shoot(w, "8-search");
        search.Text = "";
        var layer = All(Get<StackPanel>(w, "Categories")).OfType<CheckBox>().First(); Assert.Contains("(25)", (string)layer.Content);
        Click(layer); Assert.Equal(["quantum"], AppFiles.LoadSettings().HiddenPlaces!); Assert.Equal(known.Count - 25, places.Items.Count); Click(layer); w.Width = 960; w.Height = 700; Get<TabControl>(w, "Lists").SelectedIndex = 0; points.SelectedIndex = 0; Shoot(w, "9-small");
        Click(Get<Button>(w, "OpenSettings")); Shoot(w, "9-small-settings");

        {
            w.Width = 1400; w.Height = 860; Get<ListBox>(pane, "Nav").SelectedIndex = 4;
            var locate = Get<Button>(pane, "LocateGame"); Click(locate); clock.Restart(); while (!locate.IsEnabled && clock.Elapsed.TotalSeconds < 40) Wait(); Assert.Equal(installed, AppFiles.LoadSettings().GameFolder); Assert.StartsWith(installed!, Get<TextBlock>(pane, "GameFolderState").Text);
            Assert.Contains("25 quantum targets", Get<TextBlock>(pane, "GameMapState").Text); Shoot(w, "11-map-created");
            Click(Get<Button>(w, "OpenSettings")); map.CenterOn(new(1, 0, 0), 3); Shoot(w, "12-game-map");
            var me = new Vec3(402058.6, 646131.5, -648855.3);
            map.CenterOn(me, 14); Shoot(w, "13-map-zoom"); map.CenterOn(me, MapView.MaxZoom); Shoot(w, "14-map-zoom-max");
            map.CenterOn(Geo.ToLocal(new(0, 179, 1e6)), 4); Shoot(w, "15-map-edge");
            Assert.Contains("Without weather", Get<TextBlock>(w, "TargetDetail").Text);
            map.CenterOn(Geo.ToLocal(new(-48.7, -112.1, 1e6)), 14); Shoot(w, "17-arctic");
            map.CenterOn(Geo.ToLocal(new(0, 0, 1e6)), 3); Shoot(w, "18-biomes");
            foreach (var box in All(Get<WrapPanel>(w, "GameBiomes")).OfType<CheckBox>().Skip(1).ToList()) Click(box);
            Assert.Equal(5, AppFiles.LoadSettings().HiddenGameBiomes!.Count); Shoot(w, "19-snow-only");
            Click(Get<CheckBox>(w, "ShowGameBiomes")); Assert.False(AppFiles.LoadSettings().ShowGameBiomes); Shoot(w, "20-terrain-only");
        }
        w.Close();
        if (File.Exists(AppFiles.GameMap))
        {
            // Map from an older version, without places, and game moved: the image stays, and the welcome panel offers to recreate it.
            File.Delete(AppFiles.Places); AppFiles.Save(AppFiles.LoadSettings() with { GameFolder = Path.Combine(AppFiles.Folder, "missing") });
            w = new MainWindow { ShowActivated = false }; w.Show(); Wait(); pane = Get<SettingsPane>(w, "Pane");
            Assert.Equal(Visibility.Visible, Get<FrameworkElement>(w, "FirstRun").Visibility); Assert.StartsWith("Recreate", Get<TextBlock>(w, "FirstTitle").Text); Assert.Contains("recreate it", Get<TextBlock>(pane, "GameMapState").Text);
            Assert.Contains("no longer in", Get<TextBlock>(pane, "GameFolderState").Text); Shoot(w, "21-old-map");
            w.Close();
        }
        app.Shutdown();
    }
}
