using System.Globalization;
using Meridian.Core;
namespace Meridian.Tests;

public class ParserTests
{
    public ParserTests() => CultureInfo.CurrentCulture = new("fr-FR");

    [Fact] public void Real_showlocation()
    {
        Assert.True(ShowLocationParser.TryParse("Coordinates: x:-18930539540.39 y:-2610297698.26 z:1300.05", out var v));
        Assert.Equal(new Vec3(-18930539540.39, -2610297698.26, 1300.05), v);
    }
    [Theory, InlineData(null), InlineData(""), InlineData("some password"),
     InlineData("Coordinates: x:1 y:2 z:3 and more"), InlineData("Coordinates: x:1 y:2")]
    public void Showlocation_refused(string? t) => Assert.False(ShowLocationParser.TryParse(t, out _));
    [Fact] public void Showlocation_refuses_long_text() =>
        Assert.False(ShowLocationParser.TryParse("Coordinates: x:1 y:2 z:3" + new string(' ', 200), out _));

    [Theory, InlineData("Zone: nyx1 Pos: 402.0586km 646.1315km -648.8553km"),
     InlineData("402.0586 / 646.1315 / -648.8553"), InlineData("402058.6m 646131.5m -648855.3m")]
    public void Local_position(string t)
    {
        Assert.True(LocalPositionParser.TryParse(t, Bodies.NyxI, out var v));
        Assert.Equal(402058.6, v.X, 1); Assert.Equal(646131.5, v.Y, 1); Assert.Equal(-648855.3, v.Z, 1);
    }
    [Theory, InlineData("Zone: Root Pos: 6469415.1589km -3795182.6814km -648.8553km"),
     InlineData("Zone: Root Pos: 402.0586km 646.1315km -648.8553km"),
     InlineData("100 / 100 / 100"), InlineData("2000 / 0 / 0"), InlineData("402.0586 / 646.1315"), InlineData(null)]
    public void Local_position_refused(string? t) => Assert.False(LocalPositionParser.TryParse(t, Bodies.NyxI, out _));
}
