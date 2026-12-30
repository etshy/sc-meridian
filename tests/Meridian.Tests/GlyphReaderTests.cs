using Meridian.App;
using Meridian.Core;
using Xunit.Abstractions;
namespace Meridian.Tests;

public class GlyphReaderTests(ITestOutputHelper output)
{
    const double Scale = 2.56;       // from a 2000 px wide screenshot to the working scale
    const double Right = 1524;
    const string Expected = "402.0586km 646.1315km -648.8553km";
    internal static readonly (string Text, double Y)[] Rows = [
        ("Zone: DRAK?Golem?OX?????????????? Pos: -0.00m 6.61m 0.31m", 45.3),
        ("Zone: nyx1 Pos: 402.0586km 646.1315km -648.8553km", 71.3),
        ("Zone: SolarSystem????????????? Pos: 6469415.1589km -3795182.6814km -648.8553km", 96.8),
        ("Zone: Root Pos: 6469415.1589km -3795182.6814km -648.8553km", 122.9)];
    internal static PixelImage Source() => OverlayReaderTests.Load(OverlayReaderTests.Fixture("golem-rain-2000px.png"));

    /// <summary>Models learned without the nyx1 line: the test has never seen what it reads.</summary>
    internal static GlyphReader Trained()
    {
        var r = new GlyphReader();
        r.Learn(GrayImage.From(Source(), Scale), Right, [Rows[0], Rows[2], Rows[3]]);
        return r;
    }
    IReadOnlyList<string> Read(PixelImage img, double scale = Scale, double right = Right)
    {
        var rows = Trained().ReadRows(GrayImage.From(img, scale), right);
        foreach (var l in rows) output.WriteLine(l);
        return rows;
    }

    [Fact] public void Unseen_line_is_read_exactly() => Assert.Contains(Read(Source()), l => l.EndsWith(Expected));

    [Fact] public void Four_position_lines() => Assert.Equal(4, Read(Source()).Count);

    [Theory, InlineData(-4), InlineData(-2.5), InlineData(3)]
    public void Shifted_right_edge(double d) => Assert.Contains(Read(Source(), right: Right + d), l => l.EndsWith(Expected));

    /// <summary>Noise and light background: a line is read correctly or left incomplete, never wrong.</summary>
    [Theory, InlineData(0, 60, true), InlineData(10, 0, true), InlineData(20, 60, false), InlineData(0, 110, false),
     InlineData(45, 0, false), InlineData(10, 110, false), InlineData(10, 160, false), InlineData(70, 90, false)]
    public void Never_a_wrong_number(int noise, int glow, bool readable)
    {
        var src = Source(); var rnd = new Random(7); var trained = Trained(); int good = 0; var wrong = new List<string>();
        for (var n = 0; n < 6; n++)
        {
            var px = (byte[])src.Bgra.Clone();
            for (var i = 0; i < px.Length; i++) if (i % 4 != 3) px[i] = (byte)Math.Clamp(px[i] * (255 - glow) / 255 + glow + rnd.Next(-noise, noise + 1), 0, 255);
            var r = OverlayParser.Parse(trained.ReadRows(GrayImage.From(src with { Bgra = px }, Scale), Right).Select(l => l.Replace("nyX", "nyx")).ToList(), Bodies.NyxI);
            if (r.Local is { } p) { if ((p - Me).Length < 0.2) good++; else wrong.Add($"{p}"); }
            if (r.System is { } s && (s - Root).Length > 0.2) wrong.Add($"{s}");
        }
        output.WriteLine($"noise {noise} glow {glow}: {good}/6 correct");
        Assert.Empty(wrong);
        if (readable) Assert.Equal(6, good);
    }
    static readonly Vec3 Me = new(402058.6, 646131.5, -648855.3), Root = new(6469415158.9, -3795182681.4, -648855.3);
}
