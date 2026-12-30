using System.IO;
using System.Windows.Media.Imaging;
using Meridian.App;
using Meridian.Core;
namespace Meridian.Tests;

public class OverlayReaderTests
{
    internal static PixelImage Load(string path) =>
        OverlayReader.Decode(BitmapFrame.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad));
    internal static string Fixture(string n) => Path.Combine(AppContext.BaseDirectory, "fixtures", n);

    [Fact] public void Real_screenshot_is_read_exactly()
    {
        var reader = new OverlayReader();
        var r = reader.Read(Load(Fixture("golem-rain-2000px.png")), Bodies.NyxI);
        Assert.True(r is { Local: not null, System: not null }, string.Join("\n", reader.LastLines));
        Assert.InRange((r.Local!.Value - new Vec3(402058.6, 646131.5, -648855.3)).Length, 0, 0.2);
        Assert.InRange((r.System!.Value - new Vec3(6469415158.9, -3795182681.4, -648855.3)).Length, 0, 0.2);
    }
    [Fact] public void Empty_image_gives_nothing()
    {
        var r = new OverlayReader().Read(new(new byte[600 * 68 * 4], 600, 68), Bodies.NyxI);
        Assert.Null(r.Local); Assert.Null(r.System);
    }
    [Fact] public void Crop()
    {
        var c = new PixelImage([1, 1, 1, 255, 9, 9, 9, 255, 1, 1, 1, 255, 9, 9, 9, 255], 2, 2).Crop(1, 0, 1, 2);
        Assert.Equal((1, 2, 9), (c.Width, c.Height, (int)c.Bgra[0]));
    }
}
