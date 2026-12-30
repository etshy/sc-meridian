using System.Numerics;
using System.Text;
namespace Meridian.App;

/// <summary>Grayscale image, brought to the working scale (5120-pixel-wide screen).</summary>
public sealed class GrayImage
{
    public int Width { get; }
    public int Height { get; }
    readonly float[] _v;
    GrayImage(float[] v, int w, int h) { _v = v; Width = w; Height = h; }

    /// <summary>The weakest channel: the text is white, so an orange or green background turns dark.</summary>
    public static GrayImage From(PixelImage img, double scale)
    {
        int w = (int)Math.Round(img.Width * scale), h = (int)Math.Round(img.Height * scale);
        var src = new float[img.Width * img.Height];
        for (var i = 0; i < src.Length; i++) src[i] = Math.Min(img.Bgra[i * 4], Math.Min(img.Bgra[i * 4 + 1], img.Bgra[i * 4 + 2]));
        var small = new GrayImage(src, img.Width, img.Height);
        var v = new float[w * h];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++) v[y * w + x] = small.At((x + .5) / scale - .5, (y + .5) / scale - .5);
        return new(v, w, h);
    }

    /// <summary>Cell interpolated at sub-pixel precision; outside the image, the edge is extended.</summary>
    public float[] Cell(double cx, double cy, int w, int h)
    {
        var o = new float[w * h];
        double l = cx - (w - 1) / 2.0, t = cy - (h - 1) / 2.0;
        int left = (int)Math.Floor(l), top = (int)Math.Floor(t);
        float fx = (float)(l - left), fy = (float)(t - top);
        for (var j = 0; j < h; j++)
        {
            int r0 = Math.Clamp(top + j, 0, Height - 1) * Width, r1 = Math.Clamp(top + j + 1, 0, Height - 1) * Width;
            for (var i = 0; i < w; i++)
            {
                int c0 = Math.Clamp(left + i, 0, Width - 1), c1 = Math.Clamp(left + i + 1, 0, Width - 1);
                o[j * w + i] = (_v[r0 + c0] * (1 - fx) + _v[r0 + c1] * fx) * (1 - fy) + (_v[r1 + c0] * (1 - fx) + _v[r1 + c1] * fx) * fy;
            }
        }
        return o;
    }

    float At(double x, double y)
    {
        x = Math.Clamp(x, 0, Width - 1); y = Math.Clamp(y, 0, Height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(x0 + 1, Width - 1), y1 = Math.Min(y0 + 1, Height - 1);
        float fx = (float)(x - x0), fy = (float)(y - y0);
        return (_v[y0 * Width + x0] * (1 - fx) + _v[y0 * Width + x1] * fx) * (1 - fy) + (_v[y1 * Width + x0] * (1 - fx) + _v[y1 * Width + x1] * fx) * fy;
    }
}

/// <summary>
/// Recognises the monospaced, right-aligned r_DisplayInfo text. Each cell is compared
/// with models learned from a labelled screenshot. An ambiguous cell gives '?', never a guess.
/// </summary>
public sealed class GlyphReader
{
    public const double Pitch = 14.98; public const double RowPitch = 25.93;
    const int CellW = 15, CellH = 22;
    const string Numeric = "0123456789.-km";
    const double MinScore = 0.70, MinMargin = 0.02, MinContrast = 6;
    // Blank if the contrast is far below that of the line. A fixed threshold would erase "-" on light backgrounds.
    const double BlankRatio = 0.22;

    readonly Dictionary<char, List<float[]>> _glyphs = [];

    /// <param name="right">Right edge of the text.</param>
    /// <param name="rows">Text and vertical middle of each row; '?': character to ignore.</param>
    public void Learn(GrayImage img, double right, IEnumerable<(string Text, double Y)> rows)
    {
        foreach (var (text, y) in rows)
            for (var i = 0; i < text.Length; i++)
            {
                var ch = text[text.Length - 1 - i];
                if (ch is ' ' or '?' || Patch(img, right - (i + .5) * Pitch, y, MinContrast) is not { } p) continue;
                (_glyphs.TryGetValue(ch, out var known) ? known : _glyphs[ch] = []).Add(p);
            }
    }

    /// <summary>Every row that ends with the unit "m", from top to bottom.</summary>
    public IReadOnlyList<string> ReadRows(GrayImage img, double expectedRight)
    {
        var found = new List<(double Score, double X, double Y)>();
        for (double y = CellH / 2; y < img.Height - CellH / 2; y++)
        {
            var best = (Score: 0.0, X: 0.0, Y: y);
            for (var dx = -6.0; dx <= 6; dx += 1)
                if (Score(img, 'm', expectedRight + dx - Pitch / 2, y) is var s && s > best.Score) best = (s, expectedRight + dx, y);
            if (best.Score > MinScore) found.Add(best);
        }
        var rows = new List<(double Score, double X, double Y)>();
        foreach (var f in found.OrderByDescending(f => f.Score))
            if (rows.All(r => Math.Abs(r.Y - f.Y) > RowPitch * 0.6)) rows.Add(f);
        return rows.OrderBy(r => r.Y).Select(r => Anchor(img, r.X, r.Y)).Select(a => ReadRow(img, a.X, a.Y)).ToList();
    }

    /// <summary>Refines the row's alignment on its first twelve characters, all numeric.</summary>
    (double X, double Y) Anchor(GrayImage img, double right, double y)
    {
        (double S, double X, double Y) best = (double.MinValue, right, y);
        for (var dy = -1.5; dy <= 1.5; dy += 0.5) for (var dx = -2.0; dx <= 2; dx += 0.5)
        {
            double s = 0;
            for (var i = 0; i < 12; i++)
                if (Patch(img, right + dx - (i + .5) * Pitch, y + dy, MinContrast) is { } p)
                    s += _glyphs.Where(g => Numeric.Contains(g.Key)).Max(g => Best(g.Value, p));
            if (s > best.S) best = (s, right + dx, y + dy);
        }
        return (best.X, best.Y);
    }

    string ReadRow(GrayImage img, double right, double y)
    {
        var text = new StringBuilder();
        var blankBelow = Math.Max(MinContrast, BlankRatio * Contrast(img, right - Pitch / 2, y));
        int blanks = 0, spaces = 0;
        for (var i = 0; blanks < 4; i++)
        {
            var x = right - (i + .5) * Pitch;
            if (x < Pitch) break;
            var ch = ReadCell(img, x, y, spaces < 3, blankBelow);
            blanks = ch == ' ' ? blanks + 1 : 0;
            if (ch == ' ') spaces++;
            text.Insert(0, ch);
        }
        return text.ToString().Trim();
    }

    /// <param name="numeric">Within the three numbers, only digits, sign, point and unit are possible.</param>
    char ReadCell(GrayImage img, double x, double y, bool numeric, double blankBelow)
    {
        if (Contrast(img, x, y) < blankBelow) return ' ';
        (double S, char C) first = (-1, '?'); var second = -1.0;
        var shifted = new List<float[]>(9);
        for (var dy = -1; dy <= 1; dy++) for (var dx = -1; dx <= 1; dx++)
            if (Patch(img, x + dx, y + dy, 0) is { } p) shifted.Add(p);
        foreach (var (ch, examples) in _glyphs)
        {
            if (numeric && !Numeric.Contains(ch)) continue;
            var best = shifted.Count == 0 ? -1 : shifted.Max(p => Best(examples, p));
            if (best > first.S) { second = first.S; first = (best, ch); }
            else if (best > second) second = best;
        }
        return first.S < MinScore || first.S - second < MinMargin ? '?' : first.C;
    }

    internal double Score(GrayImage img, char ch, double x, double y) =>
        _glyphs.TryGetValue(ch, out var g) && Patch(img, x, y, MinContrast) is { } p ? Best(g, p) : -1;

    /// <summary>Similarity with the closest example: averaging would erase the dot inside the zero.</summary>
    static double Best(List<float[]> examples, float[] p)
    {
        var best = -1.0;
        foreach (var e in examples) best = Math.Max(best, Dot(e, p));
        return best;
    }

    static double Dot(float[] a, float[] b)
    {
        var s = Vector<float>.Zero;
        var k = 0;
        for (; k <= a.Length - Vector<float>.Count; k += Vector<float>.Count) s += new Vector<float>(a, k) * new Vector<float>(b, k);
        var sum = Vector.Sum(s);
        for (; k < a.Length; k++) sum += a[k] * b[k];
        return sum;
    }

    /// <summary>Centred and normalised cell; null if its contrast is too low.</summary>
    static float[]? Patch(GrayImage img, double cx, double cy, double minContrast)
    {
        var p = img.Cell(cx, cy, CellW, CellH);
        var std = Center(p);
        if (std <= 0 || std < minContrast) return null;
        var inv = (float)(1 / (std * Math.Sqrt(p.Length)));
        for (var k = 0; k < p.Length; k++) p[k] *= inv;
        return p;
    }

    internal static double Contrast(GrayImage img, double cx, double cy) => Center(img.Cell(cx, cy, CellW, CellH));

    /// <summary>Subtracts the mean and returns the standard deviation.</summary>
    static double Center(float[] p)
    {
        float mean = 0, n = 0;
        foreach (var v in p) mean += v;
        mean /= p.Length;
        for (var k = 0; k < p.Length; k++) { p[k] -= mean; n += p[k] * p[k]; }
        return Math.Sqrt(n / p.Length);
    }
}
