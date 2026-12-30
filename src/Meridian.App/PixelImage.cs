namespace Meridian.App;

/// <summary>8-bit BGRA image in memory.</summary>
public sealed record PixelImage(byte[] Bgra, int Width, int Height)
{
    public PixelImage Crop(int x, int y, int width, int height)
    {
        var o = new byte[width * height * 4];
        for (var r = 0; r < height; r++) Buffer.BlockCopy(Bgra, ((y + r) * Width + x) * 4, o, r * width * 4, width * 4);
        return new(o, width, height);
    }
}
