using System.IO;
using System.Text;
using Meridian.App;
using ZstdSharp;
namespace Meridian.Tests;

public sealed class GameMapTests : IDisposable
{
    readonly string _file = Path.GetTempFileName();
    public void Dispose() => File.Delete(_file);

    /// <summary>Small archive in the game's format: entries, index, ZIP64 end.</summary>
    void Write(params (string Name, byte[] Packed, int Size)[] files)
    {
        using var w = new BinaryWriter(File.Create(_file));
        var index = new MemoryStream(); var x = new BinaryWriter(index);
        foreach (var (name, packed, size) in files)
        {
            var n = Encoding.UTF8.GetBytes(name); var at = w.BaseStream.Position;
            w.Write(0x14034B50); w.Write(new byte[22]); w.Write((ushort)n.Length); w.Write((ushort)5); w.Write(n); w.Write(new byte[5]); w.Write(packed);
            x.Write(0x02014B50); x.Write(new byte[24]); x.Write((ushort)n.Length); x.Write((ushort)28); x.Write((ushort)3); x.Write(new byte[12]);
            x.Write(n); x.Write((ushort)1); x.Write((ushort)24); x.Write((long)size); x.Write((long)packed.Length); x.Write(at); x.Write(new byte[3]);
        }
        var start = w.BaseStream.Position; w.Write(index.ToArray());
        w.Write(0x06064B50); w.Write(new byte[28]); w.Write((long)files.Length); w.Write(index.Length); w.Write(start); w.Write(new byte[42]);
    }
    static byte[] Pack(byte[] b) { using var z = new Compressor(); return z.Wrap(b).ToArray(); }
    static readonly byte[] A = [.. Enumerable.Range(0, 500).Select(i => (byte)i)], B = [7, 8, 9];

    [Fact] public void Reads_files_in_the_requested_order()
    {
        Write((@"Data\a.dds", Pack(A), 500), (@"Data\other.dds", Pack(B), 3), (@"Data\B.dds", Pack(B), 3));
        var r = GameArchive.Read(_file, [(@"data\b.dds", 3), (@"Data\a.dds", 500)]);
        Assert.Equal(B, r[0]); Assert.Equal(A, r[1]);
    }

    [Fact] public void Reads_an_archive_the_game_has_open()
    {
        Write((@"Data\a.dds", Pack(A), 500));
        using var game = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.Equal(A, GameArchive.Read(_file, [(@"Data\a.dds", 500)])[0]);
    }

    [Fact] public void Reads_an_uncompressed_container_of_any_size()
    {
        byte[] zip = [0x50, 0x4B, 3, 4, .. A];
        Write((@"Data\n.socpak", zip, zip.Length), (@"Data\a.dds", Pack(A), 500));
        var r = GameArchive.Read(_file, [(@"Data\n.socpak", null), (@"Data\a.dds", null)]);
        Assert.Equal(zip, r[0]); Assert.Equal(A, r[1]);
    }

    [Theory] [InlineData(499)] [InlineData(501)] public void Refuses_an_unexpected_size(int size)
    {
        Write((@"Data\a.dds", Pack(A), 500));
        Assert.Throws<InvalidDataException>(() => GameArchive.Read(_file, [(@"Data\a.dds", size)]));
    }

    [Fact] public void Refuses_a_missing_or_encrypted_file()
    {
        Write((@"Data\a.dds", [1, 2, 3, 4, 5, 6], 500));
        Assert.Contains("encrypted", Assert.Throws<InvalidDataException>(() => GameArchive.Read(_file, [(@"Data\a.dds", 500)])).Message);
        Assert.Contains("missing", Assert.Throws<InvalidDataException>(() => GameArchive.Read(_file, [(@"Data\z.dds", 500)])).Message);
    }

    [Fact] public void Refuses_an_empty_or_truncated_archive()
    {
        Assert.Throws<InvalidDataException>(() => GameArchive.Read(_file, [("a", 1)]));
        Write((@"Data\a.dds", Pack(A), 500));
        var all = File.ReadAllBytes(_file); File.WriteAllBytes(_file, all[60..]);   // the positions in the index are now wrong
        Assert.Throws<InvalidDataException>(() => GameArchive.Read(_file, [(@"Data\a.dds", 500)]));
    }

    [Fact] public void A_failure_keeps_the_previous_map()
    {
        var output = _file + ".jpg"; File.WriteAllText(output, "old");
        try { Assert.Throws<InvalidDataException>(() => GameMap.Create(_file, output, output + ".bin", output + ".json")); Assert.False(File.Exists(output + ".json")); Assert.Equal("old", File.ReadAllText(output)); Assert.Null(GameMap.Load(output)); Assert.False(File.Exists(output + ".bin")); }
        finally { File.Delete(output); }
    }

    [Fact] public void Decodes_one_channel()
    {
        // Pixel 0: first value, pixel 1: second, pixel 2: (6 × 210 + 0) / 7.
        var p = Blocks.Bc4([210, 0, 0b10_001_000, 0, 0, 0, 0, 0], 0, 8, 4, 4);
        Assert.Equal([210, 0, 180, 210], p[..4]);
        // Smaller first value: 6 and 7 mean 0 and 255.
        Assert.Equal([0, 255], Blocks.Bc4([10, 20, 0b00_111_110, 0, 0, 0, 0, 0], 0, 8, 4, 4)[..2]);
    }

    [Fact] public void Decodes_colours()
    {
        var p = Blocks.Bc1([0x00, 0xF8, 0x1F, 0x00, 0b11_10_01_00, 0, 0, 0], 4, 4);   // red, blue
        Assert.Equal([255, 0, 0, 0, 0, 255, 170, 0, 85, 85, 0, 170], p[..12]);
    }

    [Fact] public void Draws_sea_vegetation_and_snow()
    {
        byte[] Pixel(ushort h, byte humidity, byte temperature)
        {
            byte[] Fill(byte v) => Enumerable.Repeat(v, 16).ToArray();
            return GameMap.Render(Enumerable.Repeat(h, 16).ToArray(), Fill(humidity), Fill(temperature), Enumerable.Repeat((byte)100, 12).ToArray(), 4, 4)[15..18];   // blue, green, red
        }
        var sea = Pixel(20000, 255, 255); Assert.True(sea[0] > sea[1] && sea[1] > sea[2]);
        Assert.Equal([100, 100, 100], Pixel(32767, 0, 255));    // sea level: dry land, bare soil
        var wet = Pixel(40000, 255, 255); Assert.True(wet[1] > wet[0] && wet[1] > wet[2]);
        Assert.All(Pixel(40000, 255, 0), c => Assert.True(c > 220));
        Assert.All(Pixel(40000, 255, 100), c => Assert.True(c > 220));    // 9.6 °C: the arctic sector is snow-covered
    }

    /// <summary>Climate read in the sectors whose biome was announced by CIG.</summary>
    [Theory]
    [InlineData(5291, 9.2, 980, 0, GameBiome.Snow)]        // Amity Range, arctic
    [InlineData(4473, 8.0, 1578, 9, GameBiome.Snow)]       // Lone Ridge, alpine
    [InlineData(2350, 36.3, 10, 0, GameBiome.Desert)]      // Rising Park
    [InlineData(3649, 19.6, 882, 8, GameBiome.Forest)]     // Vera Rest
    [InlineData(1, 27.8, 1529, 4, GameBiome.Swamp)]        // Little Tract
    [InlineData(448, 31.2, 1686, 2, GameBiome.Grass)]      // Rocky Hold
    [InlineData(4416, 29.2, 1255, 1, GameBiome.Mountain)]  // Happy Crest
    [InlineData(-50, 5, 1000, 4, GameBiome.Sea)]
    public void Classifies_the_announced_sectors(double altitude, double temperature, double rain, int ecosystem, GameBiome expected) =>
        Assert.Equal(expected, GameSurface.Classify((ushort)(32767 + Math.Round(altitude * 65535 / 12000)), (byte)Math.Round(rain * 255 / 2500), (byte)Math.Round((temperature + 10) * 255 / 50), ecosystem));

    [Fact] public void Saves_and_reloads_the_ground()
    {
        // 4 columns of 90° starting at longitude 0, 2 rows: north then south.
        var s = new GameSurface(4, 2, [32767, 38228, 0, 0, 0, 0, 0, 32767], [0, 255, 0, 0, 0, 0, 0, 102], [0, 255, 0, 0, 0, 0, 0, 51], [0, 3, 0, 0, 0, 0, 0, 1]);
        s.Save(_file); s = GameSurface.Load(_file)!;
        var east = s.At(45, 100); Assert.Equal(1000, east.AltitudeM, 0); Assert.Equal(40, east.TemperatureC, 3); Assert.Equal(2500, east.RainMm, 3); Assert.Equal(GameBiome.Grass, east.Biome);
        var west = s.At(-90, -1); Assert.Equal(0, west.TemperatureC, 3); Assert.Equal(1000, west.RainMm, 3); Assert.Equal(GameBiome.Snow, west.Biome);
        Assert.Equal(west, s.At(-45, 359)); Assert.Equal(GameBiome.Sea, s.At(90, 180).Biome);
        var all = File.ReadAllBytes(_file);
        File.WriteAllBytes(_file, all[..^3]); Assert.Null(GameSurface.Load(_file));
        all[0]++; File.WriteAllBytes(_file, all); Assert.Null(GameSurface.Load(_file));   // other format
        Assert.Null(GameSurface.Load(_file + ".missing"));
    }
}
