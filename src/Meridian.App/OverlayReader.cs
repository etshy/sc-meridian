using System.Windows.Media;
using System.Windows.Media.Imaging;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Reads the r_DisplayInfo position lines in the top right corner of the game.</summary>
public sealed class OverlayReader
{
    /// <summary>Share of the game image to read, in width and height.</summary>
    public const double CornerWidth = 0.30, CornerHeight = 0.0604;
    const double WorkWidth = 1536, Right = 1524;

    // Exact text of Assets/glyphs.png, used as the model ('?': character to ignore).
    static readonly (string, double)[] Model = [
        ("Zone: DRAK?Golem?OX?????????????? Pos: -0.00m 6.61m 0.31m", 45.3),
        ("Zone: nyx1 Pos: 402.0586km 646.1315km -648.8553km", 71.3),
        ("Zone: SolarSystem????????????? Pos: 6469415.1589km -3795182.6814km -648.8553km", 96.8),
        ("Zone: Root Pos: 6469415.1589km -3795182.6814km -648.8553km", 122.9)];

    readonly GlyphReader _glyphs = new();

    public OverlayReader()
    {
        using var s = typeof(OverlayReader).Assembly.GetManifestResourceStream("glyphs.png")!;
        _glyphs.Learn(Gray(Decode(BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad))), Right, Model);
    }

    /// <summary>Last recognised text, for diagnostics.</summary>
    public IReadOnlyList<string> LastLines { get; private set; } = [];

    public OverlayReading Read(PixelImage corner, Body body)
    {
        LastLines = _glyphs.ReadRows(Gray(corner), Right);
        return OverlayParser.Parse(LastLines, body);
    }

    static GrayImage Gray(PixelImage corner) => GrayImage.From(corner, WorkWidth / corner.Width);

    internal static PixelImage Decode(BitmapSource source)
    {
        var f = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
        var px = new byte[f.PixelWidth * f.PixelHeight * 4];
        f.CopyPixels(px, f.PixelWidth * 4, 0);
        return new(px, f.PixelWidth, f.PixelHeight);
    }
}
