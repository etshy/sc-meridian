using System.IO;
using System.IO.Compression;
using System.Text;
using Meridian.App;
using Meridian.Core;
namespace Meridian.Tests;

public class PlacesTests
{
    const string Location = "class=\"MissionLocationTemplate\"";
    static string Xml(string children) => $"<ObjectContainer><ChildObjectContainers>{children}</ChildObjectContainers></ObjectContainer>";
    /// <summary>A sector turned a quarter turn around Z, a zone, then the places.</summary>
    static string Nested(string places) => Xml($"""
        <Child entityName="sector_ht_a_swamp_001 (Holcomb Territories)" class="BaseLocationTemplate" pos="1000000,0,0" rot="0.70710678,0,0,0.70710678"><ChildObjectContainers>
        <Child entityName="cluster_ht_a_agriculture_l_003 (Little Tract)" class="BaseLocationTemplate" pos="100,0,0" rot="1,0,0,0"><ChildObjectContainers>{places}</ChildObjectContainers></Child></ChildObjectContainers></Child>
        """);
    static List<Place> Parse(string xml) => GamePlaces.Parse(new MemoryStream(Encoding.UTF8.GetBytes(xml)), Bodies.NyxI);
    static byte[] Zip(string name, string text)
    {
        var m = new MemoryStream();
        using (var z = new ZipArchive(m, ZipArchiveMode.Create, true)) { using var w = new StreamWriter(z.CreateEntry(name).Open()); w.Write(text); }
        return m.ToArray();
    }

    [Fact] public void Positions_are_composed_and_quantum_target_is_recognised()
    {
        var p = Parse(Nested($"""
            <Child entityName="location_ht_a_agriculture_m_002_hubremote (Martucci&apos;s Main Site)" {Location} pos="0,50,7" rot="1,0,0,0"><ChildObjectContainers><Child entityName="tile_ht_a_guildhall_100m_001" class="ObjectContainer" pos="1,1,1"/></ChildObjectContainers></Child>
            <Child entityName="location_ht_a_securitypost_s_001 (Molinari&apos;s Security)" {Location} pos="10,0,0"/>
            """));
        Assert.Equal(2, p.Count);
        Assert.Equal(("Martucci's Main Site", "quantum", true, "Little Tract, Holcomb Territories"), (p[0].Name, p[0].Category, p[0].QuantumTarget, p[0].Where));
        Assert.InRange((p[0].Local - new Vec3(999_950, 100, 7)).Length, 0, 0.01);
        Assert.Equal(("Molinari's Security", "security", false), (p[1].Name, p[1].Category, p[1].QuantumTarget));
        Assert.InRange((p[1].Local - new Vec3(1_000_000, 110, 0)).Length, 0, 0.01);
    }

    [Theory]
    [InlineData("location_ht_a_campsite_xs_001 (Campsite)-018", "Campsite 18 (small)", "campsite")]
    [InlineData("location_ht_a_campsite_s_001 (Campsite)-018", "Campsite 18", "campsite")]
    [InlineData("location_ht_a_cave_remote_xs_002 (Cave)-002", "Cave 2", "cave")]
    [InlineData("location_org_a_cave_rock_xs_013", "Rock cave 13", "cave")]
    [InlineData("ht_a_terraformer_med_a-076", "Terraformer 76", "terraformer")]
    [InlineData("location_ht_a_agriculture_remote_ xs_001 (Kilmer's Orchard)", "Kilmer's Orchard", "agriculture")]
    [InlineData("location_ht_a_outlaw_supplycache_m_001d_criminals (Tango's Depot)", "Tango's Depot", "outlaw")]
    public void Name_and_category(string id, string name, string category) => Assert.Equal((name, category), GamePlaces.Describe(id));

    [Theory, InlineData("location_ht_a_game_logic_xs_003_closehub (Unoccupied Territory)-021"), InlineData("location_ht_a_probe_xs_001"), InlineData("location_org_a_meteorite_s_004"),
     InlineData("location_encounter_easteregg_nyx1_memorial_001"), InlineData("tile_ht_a_cover_005m_001"), InlineData("shipgraveyard_004"), InlineData("")]
    public void Of_no_interest_for_the_map(string id) => Assert.Null(GamePlaces.Describe(id));

    [Fact] public void Far_from_the_ground_is_ignored() => Assert.Empty(Parse(Xml($"<Child entityName=\"location_ht_a_science_xs_001 (Lab)\" {Location} pos=\"5000000,0,0\"/>")));

    [Fact] public void Container_is_read_saved_and_reloaded()
    {
        var read = GamePlaces.Read(Zip("nyx1.xml", Nested($"<Child entityName=\"location_ht_a_science_xs_001 (Lab)\" {Location} pos=\"0,0,0\"/>")), Bodies.NyxI);
        var file = Path.GetTempFileName();
        try
        {
            GamePlaces.Save(file, read); Assert.Equal(read, GamePlaces.Load(file)!);
            foreach (var bad in new[] { "", "[]", "{", "[null]", "[{}]" }) { File.WriteAllText(file, bad); Assert.Null(GamePlaces.Load(file)); }
        }
        finally { File.Delete(file); }
        Assert.Null(GamePlaces.Load(file));
    }

    [Theory, InlineData("other.xml", "<a/>"), InlineData("nyx1.xml", "not xml"), InlineData("nyx1.xml", "<a/>"),
     InlineData("nyx1.xml", "<a><Child entityName=\"location_ht_a_science_xs_001 (Lab)\" class=\"MissionLocationTemplate\" pos=\"1,x,0\"/></a>")]
    public void Changed_format_is_reported(string name, string text) => Assert.Throws<InvalidDataException>(() => GamePlaces.Read(Zip(name, text), Bodies.NyxI));
    [Fact] public void Damaged_container() => Assert.Throws<InvalidDataException>(() => GamePlaces.Read([1, 2, 3], Bodies.NyxI));
}
