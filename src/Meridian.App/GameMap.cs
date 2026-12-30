using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Meridian.App;

/// <summary>Map of Nyx I taken from the game files. Sea, terrain, soils and places come from them; vegetation and snow are estimated from the climate.</summary>
public static class GameMap
{
    public const int Width = 4096, Height = 2048;
    const ushort SeaLevel = GameSurface.SeaLevel;
    const int DdsHeader = 128, LongHeader = 148;
    const string Folder = @"Data\Textures\planets\global\nyx\nyx1\";
    static readonly (string, int?)[] Files =
    [
        (Folder + "nyx1_elev.dds", DdsHeader + Width * Height * 2),
        (Folder + "nyx1_hum_temp.dds.7", Width * Height),          // BC5: humidity then temperature
        (Folder + "nyx1_soil_color.dds.6", Width * Height / 8),    // BC1, half size
        (Folder + "nyx1_splat.dds", LongHeader + Width * Height),  // terrain shape in the top 4 bits
        (@"Data\ObjectContainers\PU\system\nyx\nyx1.socpak", null)
    ];

    /// <summary>Reads the archive, writes the image, the ground data and the places, first column at longitude 0. An unreadable archive changes nothing.</summary>
    /// <exception cref="InvalidDataException">Unreadable archive or changed format.</exception>
    public static void Create(string archive, string output, string surface, string places, CancellationToken stop = default)
    {
        var data = GameArchive.Read(archive, Files, stop);
        var found = GamePlaces.Read(data[4], Meridian.Core.Bodies.NyxI);
        var elevation = MemoryMarshal.Cast<byte, ushort>(data[0].AsSpan(DdsHeader)).ToArray();
        byte[] humidity = Blocks.Bc4(data[1], 0, 16, Width, Height), temperature = Blocks.Bc4(data[1], 8, 16, Width, Height), biomes = new byte[Width * Height];
        Parallel.For(0, biomes.Length, i => biomes[i] = (byte)GameSurface.Classify(elevation[i], humidity[i], temperature[i], data[3][LongHeader + i] >> 4));
        var pixels = Render(elevation, humidity, temperature, Blocks.Bc1(data[2], Width / 2, Height / 2), Width, Height);
        stop.ThrowIfCancellationRequested();
        var e = new JpegBitmapEncoder { QualityLevel = 92 };
        e.Frames.Add(BitmapFrame.Create(BitmapSource.Create(Width, Height, 96, 96, PixelFormats.Bgr24, null, pixels, Width * 3)));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        GamePlaces.Save(places, found);
        new GameSurface(Width, Height, elevation, humidity, temperature, biomes).Save(surface);
        using (var s = File.Create(output + ".tmp")) e.Save(s);
        File.Move(output + ".tmp", output, overwrite: true);
    }

    /// <summary>Loads the image, or null if it is missing or damaged.</summary>
    public static BitmapSource? Load(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            using var s = File.OpenRead(file);
            var b = BitmapFrame.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or FormatException or ArgumentException or COMException) { return null; }
    }

    /// <summary>BGR image. The soils (RGB) are half the width and height.</summary>
    internal static byte[] Render(ushort[] elevation, byte[] humidity, byte[] temperature, byte[] soil, int width, int height)
    {
        var pixels = new byte[width * height * 3];
        Parallel.For(0, height, y =>
        {
            // A column covers less ground near the poles: the slope is steeper there for the same difference.
            var stretch = 1 / Math.Max(0.2, Math.Cos((0.5 - (y + 0.5) / height) * Math.PI));
            for (var x = 0; x < width; x++)
            {
                var i = y * width + x; var h = elevation[i];
                double r, g, b;
                if (h < SeaLevel) { var depth = Math.Min(1, (SeaLevel - h) / 18000.0); (r, g, b) = (34 - 16 * depth, 74 - 40 * depth, 104 - 48 * depth); }
                else
                {
                    var j = (y / 2 * (width / 2) + x / 2) * 3;
                    var green = 0.7 * Step(humidity[i], 90, 210) * Step(temperature[i], 70, 140);
                    var snow = 1 - Step(temperature[i], 102, 122);   // 10 to 14 °C: snow in the arctic and alpine sectors stops around 12
                    double Mix(byte ground, double plant, double white) { var c = ground + (plant - ground) * green; return c + (white - c) * snow; }
                    int west = Math.Max(SeaLevel, elevation[y * width + (x + width - 1) % width]), north = Math.Max(SeaLevel, elevation[Math.Max(0, y - 1) * width + x]);
                    var light = Math.Clamp(1 + ((h - west) * stretch + (h - north)) / 1600, 0.6, 1.35);   // sun in the north-west
                    (r, g, b) = (Mix(soil[j], 50, 226) * light, Mix(soil[j + 1], 92, 232) * light, Mix(soil[j + 2], 50, 238) * light);
                }
                pixels[i * 3] = Byte(b); pixels[i * 3 + 1] = Byte(g); pixels[i * 3 + 2] = Byte(r);
            }
        });
        return pixels;
    }
    static double Step(double v, double from, double to) => Math.Clamp((v - from) / (to - from), 0, 1);
    static byte Byte(double v) => (byte)Math.Clamp(v, 0, 255);
}

/// <summary>Decodes textures compressed in 4 × 4 pixel blocks.</summary>
static class Blocks
{
    /// <summary>One channel, 8 bytes per block. BC5 holds two of them, to be read with a stride of 16.</summary>
    public static byte[] Bc4(byte[] data, int offset, int stride, int width, int height)
    {
        var pixels = new byte[width * height];
        Parallel.For(0, height / 4, by =>
        {
            Span<int> v = stackalloc int[8];
            for (var bx = 0; bx < width / 4; bx++)
            {
                var p = offset + (by * (width / 4) + bx) * stride;
                int a = data[p], b = data[p + 1];
                (v[0], v[1]) = (a, b);
                if (a > b) for (var i = 1; i < 7; i++) v[i + 1] = ((7 - i) * a + i * b) / 7;
                else { for (var i = 1; i < 5; i++) v[i + 1] = ((5 - i) * a + i * b) / 5; (v[6], v[7]) = (0, 255); }
                ulong bits = 0;
                for (var i = 0; i < 6; i++) bits |= (ulong)data[p + 2 + i] << (8 * i);
                for (var i = 0; i < 16; i++) pixels[(by * 4 + i / 4) * width + bx * 4 + i % 4] = (byte)v[(int)(bits >> (3 * i)) & 7];
            }
        });
        return pixels;
    }

    /// <summary>RGB colours, 8 bytes per block.</summary>
    public static byte[] Bc1(byte[] data, int width, int height)
    {
        var pixels = new byte[width * height * 3];
        Parallel.For(0, height / 4, by =>
        {
            Span<int> c = stackalloc int[12];
            for (var bx = 0; bx < width / 4; bx++)
            {
                var p = (by * (width / 4) + bx) * 8;
                int a = data[p] | data[p + 1] << 8, b = data[p + 2] | data[p + 3] << 8;
                (c[0], c[1], c[2]) = ((a >> 11) * 255 / 31, (a >> 5 & 63) * 255 / 63, (a & 31) * 255 / 31);
                (c[3], c[4], c[5]) = ((b >> 11) * 255 / 31, (b >> 5 & 63) * 255 / 63, (b & 31) * 255 / 31);
                for (var i = 0; i < 3; i++) (c[6 + i], c[9 + i]) = a > b ? ((2 * c[i] + c[3 + i]) / 3, (c[i] + 2 * c[3 + i]) / 3) : ((c[i] + c[3 + i]) / 2, 0);
                var bits = BitConverter.ToUInt32(data, p + 4);
                for (var i = 0; i < 16; i++) c.Slice((int)(bits >> (2 * i) & 3) * 3, 3).ToRgb(pixels, ((by * 4 + i / 4) * width + bx * 4 + i % 4) * 3);
            }
        });
        return pixels;
    }
    static void ToRgb(this Span<int> c, byte[] pixels, int at) => (pixels[at], pixels[at + 1], pixels[at + 2]) = ((byte)c[0], (byte)c[1], (byte)c[2]);
}
