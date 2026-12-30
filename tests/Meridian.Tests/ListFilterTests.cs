using System.IO;
using Meridian.App;
using Meridian.Core;
namespace Meridian.Tests;

public class ListFilterTests
{
    static readonly Vec3 At = new(1_000_000, 0, 0);
    static readonly Place[] Places = [new("Café", "cave", "Keern Region", false, At), new("Fort", "outpost", null, true, At)];
    static SavedPoint P(string name, string category = "", string note = "") => new(Guid.NewGuid(), name, category, note, At, false, DateTimeOffset.UnixEpoch);

    [Theory, InlineData("", "Fort"), InlineData("  ", "Fort"), InlineData("cafe", "Café"), InlineData("keern", "Café"), InlineData("zzz", null)]
    public void Layers_without_text_otherwise_search_everywhere(string text, string? expected) =>
        Assert.Equal(expected, ListFilter.Places(Places, text, new HashSet<string> { "cave" }).SingleOrDefault()?.Name);

    [Theory, InlineData("ore"), InlineData("quantainium"), InlineData("north")]
    public void Point_found_by_name_category_or_note(string text) =>
        Assert.Single(ListFilter.Points([P("North", "Ore", "Quantainium"), P("something else")], text, new HashSet<string>()));

    [Fact] public void Points_without_a_category_can_be_hidden() =>
        Assert.Equal("b", Assert.Single(ListFilter.Points([P("a"), P("b", "x")], "", new HashSet<string> { "" })).Name);

    [Fact] public void Refused_edit_goes_back_to_the_previous_value()
    {
        var p = P("a"); var ok = false; var row = new PointRow(p, _ => ok);
        row.Name = "b"; Assert.Equal("a", row.Name);
        ok = true; row.Name = "  "; Assert.Equal("a", row.Name);
        row.Name = " b "; Assert.Equal("b", row.Name);
    }

    [Fact] public void Layers_are_kept_in_the_settings_and_unknown_fields_are_ignored()
    {
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, """{"HotKey":"Ctrl+K","ReadScreen":false,"Follow":true,"HiddenBiomes":["snow"],"GameBackground":false}""");
            Assert.Equal("Ctrl+K", AppFiles.LoadSettings(file).HotKey); Assert.Null(AppFiles.LoadSettings(file).HiddenPlaces);
            File.WriteAllText(file, System.Text.Json.JsonSerializer.Serialize(new Settings(HiddenPlaces: ["mine"])));
            Assert.Equal(["mine"], AppFiles.LoadSettings(file).HiddenPlaces!);
        }
        finally { File.Delete(file); }
    }
}
