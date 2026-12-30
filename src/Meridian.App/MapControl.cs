using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Meridian.Core;
using Rotation = Meridian.Core.Rotation;
namespace Meridian.App;

/// <summary>Flat map: game background, biomes, grid, places, points, position and route to the target.</summary>
public sealed class MapControl : FrameworkElement
{
    static readonly Dictionary<GameBiome, (string Name, Color Color)> GameBiomeStyles = new()
    {
        [GameBiome.Snow] = ("Snow", C(0xEB, 0xF2, 0xFA)), [GameBiome.Forest] = ("Forest", C(0x1E, 0x78, 0x32)), [GameBiome.Grass] = ("Grassland", C(0xA0, 0xBE, 0x46)), [GameBiome.Swamp] = ("Swamp", C(0x28, 0xB4, 0xAA)),
        [GameBiome.Desert] = ("Desert", C(0xE6, 0xAA, 0x46)), [GameBiome.Mountain] = ("High mountains", C(0x96, 0x78, 0x82))
    };
    static readonly Brush Empty = B(C(0x16, 0x26, 0x33)), Ink = B(C(0xE8, 0xEC, 0xEE)), Soft = B(C(0xA9, 0xB4, 0xBA)),
        Accent = B(C(0xFF, 0xB2, 0x4A)), Mine = B(C(0x7C, 0xC8, 0xFF)), Shade = B(Color.FromArgb(0xB0, 0x0D, 0x14, 0x1A)), Halo = B(Color.FromArgb(0x30, 0x7C, 0xC8, 0xFF));
    static readonly Pen Grid = P(B(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF)), 1), Route = P(Accent, 2, 6, 4), HaloPen = P(Mine, 1), Outline = P(B(C(0x0D, 0x14, 0x1A)), 1.5), Aim = P(Accent, 2), AimEdge = P(B(C(0x0D, 0x14, 0x1A)), 5);
    static readonly Typeface Face = new("Segoe UI");

    MapView _view = new(0, 0, 3, 1, 1);
    BitmapSource? _background, _backgroundSmall, _biomes, _biomesSmall;
    GameSurface? _surface;
    Point? _pressed; Point _lastMouse; bool _dragged;

    public Body Body { get; set; } = Bodies.NyxI;
    public IReadOnlyList<Place> Places { get; set; } = [];
    public IReadOnlyList<SavedPoint> Points { get; set; } = [];
    public PositionView? Position { get; set; }
    public Vec3? Target { get; set; }
    /// <summary>Biomes derived from the climate, drawn over the game background. Call <see cref="PaintBiomes"/> after a change.</summary>
    public bool ShowGameBiomes { get; set; }
    public ISet<string> HiddenGameBiomes { get; } = new HashSet<string>();

    public event Action<GeoPoint>? MapClicked;
    public event Action<Place>? PlaceClicked;
    public event Action<SavedPoint>? PointClicked;
    /// <summary>The user moved the map by hand.</summary>
    public event Action? Panned;

    public MapControl() { RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.Linear); ClipToBounds = true; Focusable = true; Cursor = Cursors.Cross; }

    public static IReadOnlyCollection<GameBiome> GameBiomes => GameBiomeStyles.Keys;
    public static string BiomeName(GameBiome biome) => GameBiomeStyles.TryGetValue(biome, out var s) ? s.Name : "Shore";
    public static Brush BiomeBrush(GameBiome biome) => B(GameBiomeStyles[biome].Color);

    /// <summary>Image taken from the game, first column at longitude 0; null until it is created.</summary>
    public void SetBackground(BitmapSource? image, GameSurface? surface)
    {
        _surface = surface;
        _background = image; _backgroundSmall = null;
        if (image is not null)
        {
            // From afar, a half-size image avoids flickering.
            _backgroundSmall = new CachedBitmap(new TransformedBitmap(image, new ScaleTransform(0.5, 0.5)), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            _backgroundSmall.Freeze();
        }
        PaintBiomes();
    }

    /// <summary>Recolours the biomes: a palette image in which the sea and hidden biomes are transparent.</summary>
    public void PaintBiomes()
    {
        _biomes = _biomesSmall = null;
        if (ShowGameBiomes && _background is not null && _surface is { } s)
        {
            var palette = new BitmapPalette([.. Enum.GetValues<GameBiome>().Select(b => GameBiomeStyles.TryGetValue(b, out var x) && !HiddenGameBiomes.Contains(b.ToString()) ? Color.FromArgb(0x90, x.Color.R, x.Color.G, x.Color.B) : Colors.Transparent)]);
            int w = s.Width / 2, h = s.Height / 2; var half = new byte[w * h];
            Parallel.For(0, h, y => { for (var x = 0; x < w; x++) half[y * w + x] = s.Biomes[y * 2 * s.Width + x * 2]; });
            _biomes = BitmapSource.Create(s.Width, s.Height, 96, 96, PixelFormats.Indexed8, palette, s.Biomes, s.Width); _biomes.Freeze();
            _biomesSmall = BitmapSource.Create(w, h, 96, 96, PixelFormats.Indexed8, palette, half, w); _biomesSmall.Freeze();
        }
        InvalidateVisual();
    }

    public void CenterOn(Vec3 p, double? pixelsPerDegree = null)
    {
        var g = Geo.ToGeo(p);
        _view = (_view with { CenterLat = g.LatDeg, CenterLon = g.LonDeg, PixelsPerDegree = pixelsPerDegree ?? _view.PixelsPerDegree }).Resize(ActualWidth, ActualHeight);
        InvalidateVisual();
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo i) { _view = _view.Resize(ActualWidth, ActualHeight); InvalidateVisual(); }

    protected override void OnMouseWheel(MouseWheelEventArgs e) { _view = _view.ZoomAt(e.GetPosition(this), Math.Pow(1.2, e.Delta / 120.0)); InvalidateVisual(); }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); _pressed = _lastMouse = e.GetPosition(this); _dragged = false; CaptureMouse(); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (_pressed is not { } start) return;
        var p = e.GetPosition(this);
        if (!_dragged && (p - start).Length < 4) return;
        _dragged = true; _view = _view.Pan(p - _lastMouse); _lastMouse = p;
        Panned?.Invoke(); InvalidateVisual();
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_pressed is null || _dragged) { _pressed = null; return; }
        _pressed = null;
        var p = e.GetPosition(this);
        if (Nearest(Points, x => x.Local, p) is { } mine) PointClicked?.Invoke(mine);
        else if (Nearest(Places.Where(Visible), x => x.Local, p) is { } place) PlaceClicked?.Invoke(place);
        else MapClicked?.Invoke(_view.FromScreen(p, Body.RadiusM));
    }
    T? Nearest<T>(IEnumerable<T> items, Func<T, Vec3> at, Point p) where T : class =>
        items.Select(i => (Item: i, D: (Screen(at(i)) - p).Length)).Where(t => t.D < 10).OrderBy(t => t.D).FirstOrDefault().Item;

    /// <summary>From afar, only the quantum targets: a thousand places would be unreadable.</summary>
    bool Visible(Place p) => p.QuantumTarget || _view.PixelsPerDegree >= 14 || p.Local == Target;

    Point Screen(Vec3 p) { var g = Geo.ToGeo(p); return _view.ToScreen(g.LatDeg, g.LonDeg); }
    bool OnMap(Point p) => p.X > -20 && p.Y > -20 && p.X < ActualWidth + 20 && p.Y < ActualHeight + 20;

    protected override void OnRender(DrawingContext d)
    {
        var all = new Rect(0, 0, ActualWidth, ActualHeight);
        d.DrawRectangle(B(C(0x0D, 0x14, 0x1A)), null, all);
        DrawBackground(d);
        DrawGrid(d);
        var labels = new List<Rect>();
        if (Target is { } t && Position?.Local is { } me) DrawRoute(d, me, t);
        if (Position is { Local: { } p }) DrawPosition(d, Position, Screen(p), labels);
        var places = Places.Where(Visible).Select(x => (Place: x, At: Screen(x.Local))).Where(t => OnMap(t.At)).OrderByDescending(t => t.Place.QuantumTarget).ToList();
        foreach (var (x, at) in places.AsEnumerable().Reverse())   // quantum targets on top
            if (x.QuantumTarget) DrawJump(d, at); else d.DrawEllipse(Soft, Outline, at, 2.2, 2.2);
        var mine = Points.Select(x => (Point: x, At: Screen(x.Local))).Where(t => OnMap(t.At)).ToList();
        foreach (var (_, at) in mine) d.DrawEllipse(Mine, Outline, at, 5.5, 5.5);
        if (Target is { } target) DrawAim(d, Screen(target));
        // Names come after all the symbols, to stay readable.
        foreach (var (x, at) in mine) AddLabel(d, x.Name, at, Mine, labels);
        foreach (var (x, at) in places) if (x.QuantumTarget || _view.PixelsPerDegree >= 60) AddLabel(d, x.Name, at, x.QuantumTarget ? Ink : Soft, labels);
        if (_background is not null) Label(d, _biomes is null ? "Sea, terrain and soils from the game. Vegetation and snow estimated." : "Sea, terrain and soils from the game. Biomes, vegetation and snow derived from its climate.", new(10, ActualHeight - 24), Soft, null);
    }

    /// <summary>Diamond for quantum targets.</summary>
    static void DrawJump(DrawingContext d, Point s)
    {
        d.PushTransform(new RotateTransform(45, s.X, s.Y));
        d.DrawRectangle(Ink, Outline, new(s.X - 4, s.Y - 4, 8, 8));
        d.Pop();
    }

    /// <summary>Crosshair: the centre dot is the exact spot, and the lines stop short so as not to hide it.</summary>
    static void DrawAim(DrawingContext d, Point s)
    {
        foreach (var pen in new[] { AimEdge, Aim })
        {
            d.DrawEllipse(null, pen, s, 14, 14);
            foreach (var v in new Vector[] { new(0, -1), new(1, 0), new(0, 1), new(-1, 0) }) d.DrawLine(pen, s + 9 * v, s + 22 * v);
        }
        d.DrawEllipse(Accent, Outline, s, 3, 3);
    }

    void DrawBackground(DrawingContext d)
    {
        var k = _view.PixelsPerDegree;
        if (_background is not null)
        {
            var small = 360 * k * VisualTreeHelper.GetDpi(this).DpiScaleX <= _backgroundSmall!.PixelWidth;
            for (var west = -720; west <= 360; west += 360)
            {
                var r = new Rect(ActualWidth / 2 + (west - _view.CenterLon) * k, ActualHeight / 2 + (_view.CenterLat - 90) * k, 360 * k, 180 * k);
                if (r.Right <= 0 || r.Left >= ActualWidth) continue;
                d.DrawImage(small ? _backgroundSmall : _background, r);
                if (_biomes is not null) d.DrawImage(small ? _biomesSmall : _biomes, r);
            }
            return;
        }
        var top = _view.ToScreen(90, 0).Y; var bottom = _view.ToScreen(-90, 0).Y;
        d.DrawRectangle(Empty, null, new(new Point(0, Math.Max(0, top)), new Point(ActualWidth, Math.Max(Math.Max(0, top), Math.Min(ActualHeight, bottom)))));
    }

    void DrawGrid(DrawingContext d)
    {
        var step = new[] { 0.1, 0.25, 0.5, 1, 2, 5, 10, 15, 30, 45 }.FirstOrDefault(s => s * _view.PixelsPerDegree >= 90, 45);
        var half = ActualWidth / 2 / _view.PixelsPerDegree;
        for (var lon = Math.Ceiling((_view.CenterLon - half) / step) * step; lon <= _view.CenterLon + half; lon += step)
        {
            var x = ActualWidth / 2 + (lon - _view.CenterLon) * _view.PixelsPerDegree;
            d.DrawLine(Grid, new(x, 0), new(x, ActualHeight));
            d.DrawText(Text(FormattableString.Invariant($"{Rotation.Wrap(lon):0.##}°"), Soft, 10.5), new(x + 3, 2));
        }
        var up = ActualHeight / 2 / _view.PixelsPerDegree;
        for (var lat = Math.Ceiling(Math.Max(-90, _view.CenterLat - up) / step) * step; lat <= Math.Min(90, _view.CenterLat + up); lat += step)
        {
            var y = _view.ToScreen(lat, 0).Y;
            d.DrawLine(Grid, new(0, y), new(ActualWidth, y));
            if (y > 18) d.DrawText(Text(FormattableString.Invariant($"{lat:0.##}°"), Soft, 10.5), new(3, y + 1));
        }
    }

    void DrawRoute(DrawingContext d, Vec3 from, Vec3 to)
    {
        var pts = Geo.GreatCircle(from, to, 96).Select(g => _view.ToScreen(g.LatDeg, g.LonDeg)).ToList();
        for (var i = 1; i < pts.Count; i++)
            if (Math.Abs(pts[i].X - pts[i - 1].X) < 180 * _view.PixelsPerDegree) d.DrawLine(Route, pts[i - 1], pts[i]);   // otherwise: crossing the edge
    }

    void DrawPosition(DrawingContext d, PositionView v, Point s, List<Rect> labels)
    {
        var fresh = v.State is FixState.Measured or FixState.Estimated;
        var color = v.State == FixState.Measured && !v.Approximate ? Accent : v.State == FixState.Estimated ? Mine : Soft;
        // Uncertainty in degrees of latitude; longitude stretches towards the poles.
        var ry = v.UncertaintyM / Body.RadiusM * 180 / Math.PI * _view.PixelsPerDegree;
        var rx = ry / Math.Max(0.05, Math.Cos(Geo.ToGeo(v.Local!.Value).LatDeg * Math.PI / 180));
        if (ry > 8) d.DrawEllipse(Halo, HaloPen, s, rx, ry);
        if (fresh && v.HeadingDeg is { } h)
        {
            d.PushTransform(new RotateTransform(h, s.X, s.Y));
            d.DrawGeometry(color, Outline, Geometry.Parse(FormattableString.Invariant($"M {s.X},{s.Y - 13} L {s.X + 8},{s.Y + 9} L {s.X},{s.Y + 4} L {s.X - 8},{s.Y + 9} Z")));
            d.Pop();
        }
        else d.DrawEllipse(color, Outline, s, 7, 7);
        var text = v.State switch { FixState.Measured => v.Approximate ? "You (approximate)" : "You", FixState.Estimated => "You (estimated)", _ => "You (old fix)" };
        labels.Add(Label(d, text, new(s.X + 13, s.Y - 9), color, null));
    }

    void AddLabel(DrawingContext d, string name, Point s, Brush brush, List<Rect> labels)
    {
        var gap = Target is { } t && (Screen(t) - s).Length < 1 ? 28 : 11;   // beside the crosshair, not on top of it
        if (Label(d, name, new(s.X + gap, s.Y - 8), brush, labels) is { IsEmpty: false } r) labels.Add(r);
    }

    /// <summary>Draws a label, unless it overlaps one already placed.</summary>
    Rect Label(DrawingContext d, string text, Point at, Brush brush, List<Rect>? placed)
    {
        var t = Text(text, brush, 12);
        var r = new Rect(at.X - 3, at.Y - 1, t.Width + 6, t.Height + 2);
        if (placed is not null && placed.Any(o => o.IntersectsWith(r))) return Rect.Empty;
        d.DrawRoundedRectangle(Shade, null, r, 3, 3);
        d.DrawText(t, at);
        return r;
    }

    FormattedText Text(string s, Brush b, double size) => new(s, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Face, size, b, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);
    static Brush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen P(Brush b, double w, params double[] dash) { var p = new Pen(b, w); if (dash.Length > 0) p.DashStyle = new(dash, 0); p.Freeze(); return p; }
}
