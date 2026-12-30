using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Meridian.Core;
namespace Meridian.App;

public partial class MainWindow : Window
{
    sealed record Row<T>(T Item, string Text, string Side, string Detail) { public override string ToString() => $"{Text} {Side} {Detail}"; }

    const string MapPoint = "Point on the map", TypedPoint = "Typed coordinates";
    readonly Body _body = Bodies.NyxI;
    readonly PointStore _store = new(AppFiles.Points);
    readonly OverlayReader _reader = new();
    readonly Session _session;
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    readonly HashSet<string> _hiddenCategories, _hiddenPoints;
    Settings _settings = AppFiles.LoadSettings();
    ClipboardWatcher? _clipboard; HotKey? _hotKey; GameCapture? _capture;
    readonly CancellationTokenSource _closing = new();
    readonly TelemetryClient _telemetry = new();
    readonly SecretStore _secret = new(AppFiles.Passphrase);
    TelemetryStatus _telemetryStatus = TelemetryStatus.Off;
    List<SavedPoint> _points = [];
    IReadOnlyList<Place> _places = [];
    GameSurface? _surface; string? _gameFolder;
    bool _mapReady, _canSave = true, _updatingLists, _centered, _editing;
    (Vec3 Local, string Name, string Detail, SavedPoint? Mine)? _target;
    Vec3? _sortedFrom;   // position used to sort the list of places
    Vec3? _pasted;       // coordinates typed in the search box
    DateTimeOffset _savedAt = DateTimeOffset.UtcNow;
    DateTimeOffset _lastRead; CaptureStatus _captureStatus = CaptureStatus.GameNotFound;

    public MainWindow()
    {
        InitializeComponent();
        _gameFolder = _settings.GameFolder is { } chosen ? GameInstall.Resolve(chosen) : GameInstall.FromLauncher();
        _session = new(_body, AppFiles.State, GameInstall.Build(_gameFolder));
        _hiddenCategories = [.. _settings.HiddenPlaces ?? []]; _hiddenPoints = [.. _settings.HiddenPoints ?? []];
        Map.HiddenGameBiomes.UnionWith(_settings.HiddenGameBiomes ?? []); ShowGameBiomes.IsChecked = Map.ShowGameBiomes = GameBiomes.IsEnabled = _settings.ShowGameBiomes;
        BuildToggles(GameBiomes, MapControl.GameBiomes.Select(b => (b.ToString(), MapControl.BiomeName(b), (Brush?)MapControl.BiomeBrush(b))), Map.HiddenGameBiomes, () => { SaveLayers(); Map.PaintBiomes(); });
        Map.Body = _body;
        Pane.CloseRequested += () => ShowSettings(false);
        Pane.ReadScreenChanged += SetReadScreen;
        Pane.HotKeyRequested += SetHotKey;
        Pane.ConnectRequested += Connect;
        Pane.ForgetRequested += Forget;
        Pane.GameMapRequested += CreateGameMap;
        Pane.LocateGameRequested += LocateGame;
        Pane.ChooseGameRequested += () => ChooseGame();
        Pane.SavePoints = changed => { var byId = changed.ToDictionary(p => p.Id); return Persist(_points.Select(p => byId.GetValueOrDefault(p.Id, p)).ToList()); };
        Pane.DeletePoints = Delete;
        Map.MapClicked += g => SetTarget(Geo.ToLocal(g), MapPoint, "");
        Map.PlaceClicked += SelectPlace;
        Map.PointClicked += SelectPoint;
        Map.Panned += () => SetFollow(false);
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control && Pane.Visibility != Visibility.Visible) { Search.Focus(); Search.SelectAll(); e.Handled = true; } };
        Loaded += OnLoaded;
        Closed += (_, _) => { _closing.Cancel(); Pane.CommitEdits(); KeepEdits(); _capture?.Dispose(); _clipboard?.Dispose(); _hotKey?.Dispose(); _ = _telemetry.StopAsync(); SaveState(); };
    }

    void OnLoaded(object sender, RoutedEventArgs e)
    {
        try
        {
            _points = [.. _store.Load()];
            if (_store.RestoredFromBackup) Say("Your points were damaged: the previous copy was restored.");
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        { _canSave = false; Say($"Your points are unreadable or locked, and were not changed. Restart Meridian after checking {AppFiles.Points}"); }
        LoadMap();
        RefreshPoints();
        Follow.IsChecked = _settings.Follow; Pane.ReadScreen.IsChecked = _settings.ReadScreen; Pane.HotKeyText.Text = _settings.HotKey;
        _clipboard = new(); _clipboard.LocationCopied += OnShowLocation;
        _hotKey = new(); _hotKey.Pressed += () => MarkPosition();
        if (!_hotKey.Register(_settings.HotKey)) Say($"{Message.Text} The shortcut {_settings.HotKey} is already taken. Choose another one in the settings.".Trim());
        if (_settings.ReadScreen) StartCapture();
        _telemetry.Sample += _session.OnTelemetry;
        _telemetry.StatusChanged += s => Dispatcher.BeginInvoke(() => { _telemetryStatus = s; ShowTelemetry(); });
        if (_secret.Load() is { } known) _telemetry.Start(known);
        ShowTelemetry();
        Map.CenterOn(new(1, 0, 0));
        _timer.Tick += (_, _) => Tick(); _timer.Start(); Tick();
    }

    void SaveState()
    {
        _savedAt = DateTimeOffset.UtcNow;
        try { _session.SaveState(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // --- Map taken from the game
    void LoadMap()
    {
        var image = GameMap.Load(AppFiles.GameMap);
        _surface = GameSurface.Load(AppFiles.GameSurface); _places = GamePlaces.Load(AppFiles.Places) ?? [];
        _mapReady = image is not null && _surface is not null && _places.Count > 0;
        Map.SetBackground(image, _surface);
        FirstRun.Visibility = _mapReady ? Visibility.Collapsed : Visibility.Visible;
        FirstTitle.Text = image is null ? "Create your map from the game" : "Recreate your map to get the places";
        GameBiomeLayers.Visibility = image is not null && _surface is not null ? Visibility.Visible : Visibility.Collapsed;
        BuildToggles(Categories, _places.GroupBy(p => p.Category).OrderByDescending(g => g.Any(p => p.QuantumTarget)).ThenByDescending(g => g.Count()).Select(g => (g.Key, $"{GamePlaces.CategoryName(g.Key)} ({g.Count()})", (Brush?)null)), _hiddenCategories, () => { SaveLayers(); RefreshPlaces(); });
        RefreshPlaces();
        ShowGameMapState();
    }
    void FirstCreate_Click(object sender, RoutedEventArgs e) => CreateGameMap();

    void ShowGameBiomes_Click(object sender, RoutedEventArgs e) { Map.ShowGameBiomes = GameBiomes.IsEnabled = ShowGameBiomes.IsChecked == true; SaveSettings(_settings with { ShowGameBiomes = Map.ShowGameBiomes }); Map.PaintBiomes(); }

    void ShowGameMapState()
    {
        Pane.GameFolderState.Text = _gameFolder is { } f ? $"{f}\nVersion {GameInstall.Build(f)}" : _settings.GameFolder is { } lost ? $"Data.p4k is no longer in {lost}" : "Not located yet.";
        var build = GameInstall.Build(_gameFolder);
        Pane.CreateGameMap.Content = _mapReady ? "Recreate map" : "Create map";
        Pane.GameMapState.Text = !_mapReady ? File.Exists(AppFiles.GameMap) ? "Incomplete, or made by an earlier version of Meridian: recreate it." : "Not created yet."
            : _settings.GameMapBuild is { } old && build != GameInstall.UnknownBuild && old != build ? "The game version has changed since: recreate the map to match the current planet."
            : $"Created on {File.GetLastWriteTime(AppFiles.GameMap):yyyy-MM-dd}: {_places.Count} places, including {_places.Count(p => p.QuantumTarget)} quantum targets.";
    }

    void SetGameFolder(string folder) { _gameFolder = folder; SaveSettings(_settings with { GameFolder = folder }); ShowGameMapState(); }

    async void LocateGame() => await FindGame();

    async Task<bool> FindGame()
    {
        Pane.LocateGame.IsEnabled = Pane.ChooseGame.IsEnabled = Pane.CreateGameMap.IsEnabled = FirstCreate.IsEnabled = false;
        Say("Looking for Star Citizen on your drives…");
        try
        {
            if (await Task.Run(() => GameInstall.Detect(_closing.Token)) is not { } found) { Say("Game not found. Choose its folder in the settings, on the Data page."); return false; }
            SetGameFolder(found); Say($"Game found: {found}");
            return true;
        }
        catch (OperationCanceledException) { return false; }
        finally { Pane.LocateGame.IsEnabled = Pane.ChooseGame.IsEnabled = Pane.CreateGameMap.IsEnabled = FirstCreate.IsEnabled = true; }
    }

    bool ChooseGame()
    {
        var ask = new Microsoft.Win32.OpenFolderDialog { Title = "Star Citizen folder (the one that contains LIVE, or LIVE itself)" };
        if (_gameFolder is not null) ask.InitialDirectory = _gameFolder;
        if (ask.ShowDialog(this) != true) return false;
        if (GameInstall.Resolve(ask.FolderName) is not { } found) { Say($"Data.p4k is not in {ask.FolderName}. Choose the StarCitizen or LIVE folder."); return false; }
        SetGameFolder(found); Say($"Game folder: {found}");
        return true;
    }

    async void CreateGameMap()
    {
        if (_gameFolder is null && !await FindGame() && (_closing.IsCancellationRequested || !ChooseGame())) return;
        var folder = _gameFolder!;
        FirstCreate.IsEnabled = Pane.CreateGameMap.IsEnabled = false; FirstProgress.Visibility = Pane.GameMapProgress.Visibility = Visibility.Visible;
        Say("Reading Data.p4k…");
        try
        {
            await Task.Run(() => GameMap.Create(Path.Combine(folder, GameInstall.Archive), AppFiles.GameMap, AppFiles.GameSurface, AppFiles.Places, _closing.Token));
            SaveSettings(_settings with { GameMapBuild = GameInstall.ReadBuild(folder) });
            LoadMap(); Tick();
            Say($"Map created: {_places.Count} places, including {_places.Count(p => p.QuantumTarget)} quantum targets.");
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException) { Say($"Map not created. {ex.Message}"); }
        finally { FirstCreate.IsEnabled = Pane.CreateGameMap.IsEnabled = true; FirstProgress.Visibility = Pane.GameMapProgress.Visibility = Visibility.Collapsed; }
    }

    static void BuildToggles(Panel panel, IEnumerable<(string Key, string Text, Brush? Color)> items, ISet<string> hidden, Action changed)
    {
        panel.Children.Clear();
        foreach (var (key, text, color) in items)
        {
            object content = text;
            if (color is not null)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new Border { Width = 12, Height = 12, CornerRadius = new(2), Background = color, Margin = new(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = text });
                content = row;
            }
            var box = new CheckBox { Content = content, IsChecked = !hidden.Contains(key), Margin = new(0, 0, 14, 4) };
            box.Click += (_, _) => { if (box.IsChecked == true) hidden.Remove(key); else hidden.Add(key); changed(); };
            panel.Children.Add(box);
        }
    }


    void RefreshPlaces()
    {
        var shown = ListFilter.Places(_places, _pasted is null ? Search.Text : "", _hiddenCategories).ToList();
        Map.Places = shown;
        var me = _session.Current(DateTimeOffset.UtcNow).Local;
        _sortedFrom = me;
        _updatingLists = true;
        // Closest first; without a position, quantum targets and then alphabetical order.
        PlaceList.ItemsSource = shown.Select(p => (Place: p, D: me is { } m ? Geo.DistanceM(m, p.Local, _body.RadiusM) : p.QuantumTarget ? 0 : 1)).OrderBy(t => t.D).ThenBy(t => t.Place.Name)
            .Select(t => new Row<Place>(t.Place, t.Place.Name, me is null ? "" : Km(t.D), (t.Place.QuantumTarget ? "◆ Quantum target · " : "") + (t.Place.Where ?? GamePlaces.CategoryName(t.Place.Category)))).ToList();
        _updatingLists = false;
        PlacesTab.Header = $"Places ({Count(shown.Count, _places.Count)})";
        NoPlaces.Text = _places.Count == 0 ? "Create the map to get the places." : Search.Text.Trim().Length > 0 ? "No place found." : "Places are hidden in Layers.";
        NoPlaces.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Map.InvalidateVisual();
    }
    static string Count(int shown, int all) => shown == all ? $"{all}" : $"{shown}/{all}";
    void ClearSearch_Click(object sender, RoutedEventArgs e) { Search.Clear(); Search.Focus(); }
    void Search_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) { Search.Clear(); e.Handled = true; } }
    void Search_Changed(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = Search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearSearch.Visibility = Search.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        _pasted = LocalPositionParser.TryParse(Search.Text.Trim(), _body, out var p) ? p : null;
        if (_pasted is not null) PastedDetail.Text = Join(Coordinates(p), Ground(p));
        RefreshPlaces(); RefreshPoints();
        // Show the tab that has results.
        if (Search.Text.Trim().Length > 0 && _pasted is null)
        {
            if (Lists.SelectedItem == PointsTab && PointList.Items.Count == 0 && PlaceList.Items.Count > 0) Lists.SelectedItem = PlacesTab;
            else if (Lists.SelectedItem == PlacesTab && PlaceList.Items.Count == 0 && PointList.Items.Count > 0) Lists.SelectedItem = PointsTab;
        }
        KeepEdits(); ShowBottom();
    }
    void SaveLayers() => SaveSettings(_settings with { HiddenPlaces = [.. _hiddenCategories], HiddenPoints = [.. _hiddenPoints], HiddenGameBiomes = [.. Map.HiddenGameBiomes] });
    void Layers_Click(object sender, RoutedEventArgs e) => Layers.Visibility = LayersToggle.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>The bottom of the sidebar shows one thing at a time: editor, pasted coordinates or lists.</summary>
    void ShowBottom()
    {
        if (_target?.Mine is null) _editing = false;
        Editor.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
        PastedPanel.Visibility = !_editing && _pasted is not null ? Visibility.Visible : Visibility.Collapsed;
        Lists.Visibility = !_editing && _pasted is null ? Visibility.Visible : Visibility.Collapsed;
    }

    void Settings_Click(object sender, RoutedEventArgs e) => ShowSettings(Pane.Visibility != Visibility.Visible);
    void ShowSettings(bool on)
    {
        if (on) { KeepEdits(); ShowBottom(); } else Pane.CommitEdits();
        Pane.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (on) Pane.Focus(); else OpenSettings.Focus();
    }

    // --- Position sources
    void StartCapture()
    {
        _capture = new();
        _capture.StatusChanged += s => Dispatcher.BeginInvoke(() => _captureStatus = s);
        _capture.Corner += (image, at) =>
        {
            var r = _reader.Read(image, _body);
            if (r.Local is null && r.System is null) return;
            if (_session.OnReading(r, at)) Dispatcher.BeginInvoke(() => _lastRead = at);
        };
        _capture.Start();
    }

    void OnShowLocation(Vec3 system, DateTimeOffset at)
    {
        var problem = _session.OnShowLocation(system, at);
        Say(problem ?? (_session.Current(at).Approximate ? "Position received, approximate: show r_DisplayInfo 1 for a moment to realign the rotation." : "Position received from /showlocation."));
        SaveState();
        Tick();
    }

    void SetReadScreen(bool on)
    {
        _capture?.Dispose(); _capture = null; _captureStatus = CaptureStatus.GameNotFound;
        SaveSettings(_settings with { ReadScreen = on });
        if (_settings.ReadScreen) StartCapture();
    }

    // --- Telemetry
    async void Connect(string pass)
    {
        if (!SecretStore.IsValid(pass)) { Say("Invalid passphrase: copy it from the game options."); return; }
        try { _secret.Save(pass); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException) { Say("Passphrase not saved: you will have to enter it again next time."); }
        Pane.Passphrase.Clear();
        await RestartTelemetry(pass);
    }

    async void Forget()
    {
        try { _secret.Clear(); Say("Passphrase forgotten."); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Say("The saved passphrase could not be deleted, try again."); return; }
        await RestartTelemetry(null);
    }

    async Task RestartTelemetry(string? pass)
    {
        Pane.TelemetrySetup.IsEnabled = Pane.Forget.IsEnabled = false;
        await _telemetry.StopAsync();
        if (pass is not null) _telemetry.Start(pass);
        Pane.TelemetrySetup.IsEnabled = Pane.Forget.IsEnabled = true;
    }

    void ShowTelemetry()
    {
        Pane.TelemetryState.Text = _telemetryStatus switch
        {
            TelemetryStatus.Connected => "Connected", TelemetryStatus.Connecting => "Connecting…",
            TelemetryStatus.WrongPassphrase => "Passphrase refused by the game: copy the new one and reconnect.",
            TelemetryStatus.Unavailable => "The game is not responding. Check that it is running and that Game Telemetry is set to Yes. Retrying every 5 s.",
            _ => "Not connected"
        };
        Pane.TelemetrySetup.Visibility = _telemetryStatus is TelemetryStatus.Off or TelemetryStatus.WrongPassphrase ? Visibility.Visible : Visibility.Collapsed;
        Pane.Forget.Visibility = _telemetryStatus == TelemetryStatus.Off ? Visibility.Collapsed : Visibility.Visible;
    }

    // --- Display
    void Tick()
    {
        var now = DateTimeOffset.UtcNow;
        var v = _session.Current(now);
        Map.Position = v;
        if (now - _savedAt > TimeSpan.FromMinutes(1)) SaveState();
        PositionState.Text = v.State switch
        {
            FixState.Measured => v.Approximate ? "Approximate position" : "Measured position", FixState.Estimated => "Estimated position", FixState.Old => $"Old fix, {Age(now - v.MeasuredAt!.Value)} ago", _ => "Unknown position"
        };
        PositionDetail.Text = v.Local is { } p
            ? $"{Coordinates(p)}\n{Ground(p)}" + (v.Approximate ? "\nRotation measured more than 24 h ago: show r_DisplayInfo 1 for an accurate position." : "") + (v.State == FixState.Estimated ? $"\nUncertainty: about {Km(v.UncertaintyM)}, last fix {Age(now - v.MeasuredAt!.Value)} ago" : "")
            : "In game, type r_DisplayInfo 1 in the console, or /showlocation in the chat.";
        MarkMe.IsEnabled = v.Local is not null && _canSave;
        ScreenStatus.Text = !_settings.ReadScreen ? "Screen reading off" : _captureStatus switch
        {
            CaptureStatus.GameNotFound => "Star Citizen is not running", CaptureStatus.Minimized => "Star Citizen is minimised", CaptureStatus.Failed => "Screen capture failed",
            _ => now - _lastRead < TimeSpan.FromSeconds(5) ? "Screen reading active" : "r_DisplayInfo not read"
        };
        if (v.Local is { } me && _settings.Follow) { Map.CenterOn(me, _centered ? null : 14); _centered = true; }
        if (v.Local is { } here && (_sortedFrom is not { } from || (here - from).Length > 5000) && !PlaceList.IsMouseOver) RefreshPlaces();   // do not re-sort under the mouse
        ShowTarget(v);
        Map.InvalidateVisual();
    }

    void ShowTarget(PositionView v)
    {
        TargetPanel.Visibility = _target is null ? Visibility.Collapsed : Visibility.Visible;
        Map.Target = _target?.Local;
        if (_target is not { } t) return;
        TargetName.Text = t.Name;
        TargetRoute.Text = v.Local is { } me ? $"{Km(Geo.DistanceM(me, t.Local, _body.RadiusM))}   heading {Math.Round(Geo.BearingDeg(me, t.Local)) % 360:000}°" : "Distance unknown";
        TargetDetail.Text = Join(t.Detail, Coordinates(t.Local).Split('\n')[0], Ground(t.Local));
        CopyTarget.ToolTip = $"Copy {Xyz(t.Local)}";
        MarkTarget.Visibility = t.Mine is null ? Visibility.Visible : Visibility.Collapsed;
        MarkTarget.IsEnabled = _canSave;
        EditTarget.Visibility = t.Mine is null || _editing ? Visibility.Collapsed : Visibility.Visible;
    }

    string Coordinates(Vec3 p) { var g = Geo.ToGeo(p); return FormattableString.Invariant($"{g.LatDeg:0.000}° / {g.LonDeg:0.000}°\nX/Y/Z: {Xyz(p)} km"); }
    /// <summary>Ground at that spot, empty until the map is created.</summary>
    string Ground(Vec3 p)
    {
        if (_surface is null) return "";
        var g = Geo.ToGeo(p);
        var s = _surface.At(g.LatDeg, g.LonDeg);
        return s.Biome == GameBiome.Sea ? "Sea or shore"
            : FormattableString.Invariant($"{MapControl.BiomeName(s.Biome)}, ground at about {Math.Round(s.AltitudeM / 10) * 10:N0} m\nWithout weather: {s.TemperatureC:0} °C, {Math.Round(s.RainMm / 10) * 10:N0} mm rain/year");
    }
    string BiomeAt(Vec3 p)
    {
        var g = Geo.ToGeo(p);
        return _surface is null ? "Point" : MapControl.BiomeName(_surface.At(g.LatDeg, g.LonDeg).Biome);
    }
    static string Join(params string[] lines) => string.Join("\n", lines.Where(s => s.Length > 0));
    static string Xyz(Vec3 p) => string.Join(" / ", new[] { p.X, p.Y, p.Z }.Select(v => (v / 1000).ToString("0.0000", CultureInfo.InvariantCulture)));
    static string Km(double m) => m < 1000 ? FormattableString.Invariant($"{m:0} m") : m < 100_000 ? FormattableString.Invariant($"{m / 1000:0.0} km") : FormattableString.Invariant($"{m / 1000:0} km");
    static string Age(TimeSpan t) => t.TotalSeconds < 60 ? $"{t.TotalSeconds:0} s" : t.TotalMinutes < 60 ? $"{t.TotalMinutes:0} min" : $"{t.TotalHours:0} h";
    void Say(string text) => Message.Text = text;

    // --- Target and points
    void SetTarget(Vec3 p, string name, string detail, SavedPoint? mine = null)
    {
        KeepEdits();
        _target = (p, name, detail, mine);
        ShowBottom(); Tick();
    }
    void Edit_Click(object sender, RoutedEventArgs e) => StartEdit();
    void StartEdit()
    {
        if (_target?.Mine is not { } mine) return;
        (EditName.Text, EditCategory.Text, EditNote.Text) = (mine.Name, mine.Category, mine.Note);
        _editing = true; ShowBottom(); Tick();
        EditName.Focus(); EditName.SelectAll();
    }
    void CancelEdit_Click(object sender, RoutedEventArgs e) { _editing = false; ShowBottom(); Tick(); }

    /// <summary>Saves an edit in progress before changing target: the shortcut may fire in the middle of a note.</summary>
    void KeepEdits()
    {
        if (!_editing || _target?.Mine is not { } old) return;
        _editing = false;
        var name = EditName.Text.Trim();
        var edited = old with { Name = name.Length > 0 ? name : old.Name, Category = EditCategory.Text.Trim(), Note = EditNote.Text.Trim() };
        if (edited == old) return;
        if (!Persist(_points.Select(p => p.Id == old.Id ? edited : p).ToList())) _editing = true;   // do not lose what was typed
    }
    void SelectPlace(Place p) => SetTarget(p.Local, p.Name, string.Join(" · ", new[] { p.QuantumTarget ? "Quantum target" : GamePlaces.CategoryName(p.Category), p.Where }.Where(s => s is not null)));
    void SelectPoint(SavedPoint p) => SetTarget(p.Local, p.Name, (p.Estimated ? "Estimated position when marked · " : "") + $"marked on {p.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}", p);

    void MarkMe_Click(object sender, RoutedEventArgs e) { if (MarkPosition()) StartEdit(); }
    bool MarkPosition()
    {
        var v = _session.Current(DateTimeOffset.UtcNow);
        if (v.Local is not { } p) { Say("Cannot mark: your position is unknown."); System.Media.SystemSounds.Hand.Play(); return false; }
        return Add(p, v.State != FixState.Measured || v.Approximate);
    }
    void MarkTarget_Click(object sender, RoutedEventArgs e) { if (_target is { } t && Add(t.Local, false, t.Name is MapPoint or TypedPoint ? null : t.Name)) StartEdit(); }

    bool Add(Vec3 p, bool estimated, string? name = null)
    {
        var point = new SavedPoint(Guid.NewGuid(), name ?? $"{BiomeAt(p)} {_points.Count + 1}", "", "", p, estimated, DateTimeOffset.UtcNow);
        if (!Persist([.. _points, point])) return false;
        SelectPoint(point);
        Say(estimated ? $"\"{point.Name}\" marked with an estimated, old or approximate position." : $"\"{point.Name}\" marked.");
        return true;
    }

    bool Persist(List<SavedPoint> points)
    {
        if (!_canSave) { Say($"Saving is blocked: {AppFiles.Points} is unreadable."); return false; }
        try { _store.Save(points); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Point not saved: {e.Message}"); return false; }
        _points = points;
        // The target follows its point, whether edited from the sidebar or the settings.
        if (_target is { Mine: { } mine } t)
        {
            if (points.Find(p => p.Id == mine.Id) is { } now) _target = t with { Name = now.Name, Mine = now };
            else { _target = null; ShowBottom(); }
        }
        RefreshPoints(); Tick();
        return true;
    }

    void RefreshPoints()
    {
        var categories = _points.GroupBy(p => p.Category).OrderBy(g => g.Key).Select(g => (g.Key, $"{(g.Key.Length > 0 ? g.Key : "No category")} ({g.Count()})", (Brush?)null));
        BuildToggles(PointCategories, categories, _hiddenPoints, () => { SaveLayers(); RefreshPoints(); });
        Map.Points = ListFilter.Points(_points, "", _hiddenPoints).ToList();
        var shown = ListFilter.Points(_points, _pasted is null ? Search.Text : "", _hiddenPoints).OrderBy(p => p.Name).ToList();
        _updatingLists = true;
        PointList.ItemsSource = shown.Select(p => new Row<SavedPoint>(p, p.Name, p.Category, p.Note.Length > 0 ? p.Note.ReplaceLineEndings(" ") : $"marked on {p.CreatedAt.ToLocalTime():yyyy-MM-dd HH:mm}")).ToList();
        _updatingLists = false;
        PointsTab.Header = $"My points ({Count(shown.Count, _points.Count)})";
        NoPoints.Text = _points.Count == 0 ? "No points. Mark your position or click on the map." : Search.Text.Trim().Length > 0 ? "No point found." : "Your points are hidden in Layers.";
        NoPoints.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Pane.ShowPoints(_points);
        Map.InvalidateVisual();
    }

    void SavePoint_Click(object sender, RoutedEventArgs e)
    {
        if (EditName.Text.Trim().Length == 0) { Say("Give the point a name."); return; }
        KeepEdits(); ShowBottom(); Tick();
        if (!_editing) Say("Point saved.");
    }
    void DeletePoint_Click(object sender, RoutedEventArgs e) { if (_target?.Mine is { } p) Delete([p]); }
    void Delete(IReadOnlyList<SavedPoint> gone)
    {
        if (gone.Count == 0) return;
        var what = gone.Count == 1 ? $"\"{gone[0].Name}\"" : $"{gone.Count} points";
        if (MessageBox.Show(this, $"Delete {what}?", "Meridian", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        var ids = gone.Select(p => p.Id).ToHashSet();
        if (Persist(_points.Where(p => !ids.Contains(p.Id)).ToList())) Say(gone.Count == 1 ? "Point deleted." : $"{gone.Count} points deleted.");
    }

    void PointList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_updatingLists && PointList.SelectedItem is Row<SavedPoint> r) { SelectPoint(r.Item); Look(r.Item.Local); } }
    void PlaceList_SelectionChanged(object sender, SelectionChangedEventArgs e) { if (!_updatingLists && PlaceList.SelectedItem is Row<Place> r) { SelectPlace(r.Item); Look(r.Item.Local); } }
    void Look(Vec3 p) { if (Pane.Visibility == Visibility.Visible) ShowSettings(false); SetFollow(false); Map.CenterOn(p); }
    void ClearTarget_Click(object sender, RoutedEventArgs e)
    {
        KeepEdits(); _target = null;
        PointList.SelectedItem = null; PlaceList.SelectedItem = null;   // so that the same one can be clicked again
        ShowBottom();
        Tick();
    }
    void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (_target is not { } t) return;
        try { Clipboard.SetText(Xyz(t.Local)); Say("Coordinates copied."); }
        catch (COMException) { Say("The clipboard is busy, try again."); }
    }

    // --- Typed input and settings
    void PasteTarget_Click(object sender, RoutedEventArgs e) { if (_pasted is { } p) { Search.Clear(); SetTarget(p, TypedPoint, ""); Look(p); } }
    void PasteMe_Click(object sender, RoutedEventArgs e) { if (_pasted is { } p) { Search.Clear(); _session.OnManual(p, DateTimeOffset.UtcNow); Say("Position entered."); Tick(); RefreshPlaces(); } }

    void Follow_Click(object sender, RoutedEventArgs e) { SetFollow(Follow.IsChecked == true); Tick(); }
    void SetFollow(bool on) { Follow.IsChecked = on; if (_settings.Follow != on) SaveSettings(_settings with { Follow = on }); }

    void SetHotKey(string text)
    {
        if (_hotKey!.Register(text)) { SaveSettings(_settings with { HotKey = text }); Say($"Active shortcut: {text}"); return; }
        _hotKey.Register(_settings.HotKey);
        Say($"\"{text}\" is invalid or already taken. {_settings.HotKey} stays active.");
    }

    void SaveSettings(Settings s)
    {
        _settings = s;
        try { AppFiles.Save(s); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Say($"Setting not saved: {e.Message}"); }
    }
}
