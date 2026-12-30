using System.IO;
using System.Runtime.InteropServices;
using ZstdSharp;
namespace Meridian.App;

/// <summary>Biomes derived from the game's climate. The values are saved to disk: do not renumber them.</summary>
public enum GameBiome : byte { Sea, Snow, Forest, Grass, Swamp, Desert, Mountain }

/// <summary>Ground at one spot. Temperature and rain are the base climate, without time of day or weather.</summary>
public readonly record struct GroundInfo(double AltitudeM, double TemperatureC, double RainMm, GameBiome Biome);

/// <summary>Nyx I terrain and climate taken from the game, first column at longitude 0, north up.</summary>
public sealed class GameSurface(int width, int height, ushort[] elevation, byte[] humidity, byte[] temperature, byte[] biomes)
{
    /// <summary>Altitude 0 in the elevation map, checked against known places.</summary>
    public const ushort SeaLevel = 32767;
    /// <summary>Change along with the file's contents: an older map then has to be recreated.</summary>
    const uint Format = 0x3153_524D;   // "MRS1"

    public int Width => width;
    public int Height => height;
    public byte[] Biomes => biomes;

    // Ranges read from nyx1.ale: vTemperatureRange, vAnnualRainfallRange, fScaleH.
    static double Altitude(ushort v) => (v - SeaLevel) * 12000.0 / 65535;
    static double Temperature(byte v) => -10 + v * 50.0 / 255;
    static double Rain(byte v) => v * 2500.0 / 255;

    public GroundInfo At(double latDeg, double lonDeg)
    {
        var x = Math.Min(width - 1, (int)((lonDeg % 360 + 360) % 360 / 360 * width));
        var y = Math.Clamp((int)((90 - latDeg) / 180 * height), 0, height - 1);
        var i = y * width + x;
        return new(Altitude(elevation[i]), Temperature(temperature[i]), Rain(humidity[i]), (GameBiome)biomes[i]);
    }

    /// <summary>The game has no biome map: it places plants by climate. These thresholds follow its plants and the sectors announced by CIG.</summary>
    public static GameBiome Classify(ushort elevation, byte humidity, byte temperature, int ecosystem)
    {
        if (elevation < SeaLevel) return GameBiome.Sea;
        double a = Altitude(elevation), t = Temperature(temperature), r = Rain(humidity);
        if (t <= 12) return GameBiome.Snow;
        if (r < 650) return GameBiome.Desert;
        if (ecosystem == 4 && a < 100) return GameBiome.Swamp;
        if (t <= 23.5 && r <= 1600) return GameBiome.Forest;
        if (a >= 3000) return GameBiome.Mountain;
        return GameBiome.Grass;
    }

    public void Save(string file)
    {
        var data = new byte[width * height * 5];
        MemoryMarshal.AsBytes<ushort>(elevation).CopyTo(data);
        humidity.CopyTo(data, width * height * 2); temperature.CopyTo(data, width * height * 3); biomes.CopyTo(data, width * height * 4);
        using var z = new Compressor(1);
        using (var w = new BinaryWriter(File.Create(file + ".tmp"))) { w.Write(Format); w.Write(width); w.Write(height); w.Write(z.Wrap(data)); }
        File.Move(file + ".tmp", file, overwrite: true);
    }

    /// <summary>Loads the file, or null if it is missing, damaged or in an older format.</summary>
    public static GameSurface? Load(string file)
    {
        try
        {
            var all = File.ReadAllBytes(file);
            if (all.Length < 12 || BitConverter.ToUInt32(all, 0) != Format) return null;
            int w = BitConverter.ToInt32(all, 4), h = BitConverter.ToInt32(all, 8);
            if (w is < 1 or > 16384 || h is < 1 or > 8192) return null;
            var data = new byte[w * h * 5];
            using var z = new Decompressor();
            if (z.Unwrap(all.AsSpan(12), data) != data.Length) return null;
            return new(w, h, MemoryMarshal.Cast<byte, ushort>(data.AsSpan(0, w * h * 2)).ToArray(), data[(w * h * 2)..(w * h * 3)], data[(w * h * 3)..(w * h * 4)], data[(w * h * 4)..]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ZstdException) { return null; }
    }
}
