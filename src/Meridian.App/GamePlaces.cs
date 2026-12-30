using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using Meridian.Core;
namespace Meridian.App;

/// <summary>Places on Nyx I, read from the list of the planet's objects shipped with the game.</summary>
public static partial class GamePlaces
{
    const int MaxXml = 64 << 20;

    /// <summary>Extracts the places from the nyx1.socpak container (a ZIP).</summary>
    /// <exception cref="InvalidDataException">Unreadable container or changed format.</exception>
    public static IReadOnlyList<Place> Read(byte[] socpak, Body body)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(socpak));
            var entry = zip.Entries.FirstOrDefault(e => e.FullName.Equals(body.ZoneName + ".xml", StringComparison.OrdinalIgnoreCase));
            if (entry is null || entry.Length > MaxXml) throw new InvalidDataException("The list of places is missing from this version of the game.");
            using var s = entry.Open();
            var places = Parse(s, body);
            return places.Count > 0 ? places : throw new InvalidDataException("No place found: the format has changed in this version of the game.");
        }
        catch (Exception e) when (e is XmlException or FormatException) { throw new InvalidDataException("Unreadable list of places in the game.", e); }
    }

    sealed record Node(int Depth, Vec3 At, Turn Rot, string? Sector, string? Zone, int Place);

    /// <summary>Each object is placed relative to the one that contains it: sector, zone, place, building.</summary>
    internal static List<Place> Parse(Stream xml, Body body)
    {
        var places = new List<Place>(); var parents = new Stack<Node>();
        using var r = XmlReader.Create(xml);
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element || r.Name != "Child") continue;
            while (parents.Count > 0 && parents.Peek().Depth >= r.Depth) parents.Pop();
            var up = parents.Count > 0 ? parents.Peek() : new(-1, default, new(1, 0, 0, 0), null, null, -1);
            var id = r.GetAttribute("entityName") ?? "";
            // The game does not mark its quantum targets. Only the large sites announced by CIG have a "guildhall".
            if (up.Place >= 0 && id.StartsWith("tile_ht_a_guildhall", StringComparison.Ordinal)) places[up.Place] = places[up.Place] with { QuantumTarget = true, Category = "quantum" };
            var place = Read(up); if (place is not null) places.Add(place);
            if (r.IsEmptyElement) continue;
            var (at, rot) = Frame(up);
            parents.Push(new(r.Depth, at, rot, id.StartsWith("sector_") ? Title(id) : up.Sector, id.StartsWith("cluster_") ? Title(id) : up.Zone, place is not null ? places.Count - 1 : up.Place));

            (Vec3, Turn) Frame(Node n)
            {
                var p = Numbers(r.GetAttribute("pos"), 3) ?? [0, 0, 0]; var q = Numbers(r.GetAttribute("rot"), 4) ?? [1, 0, 0, 0];
                return (n.At + n.Rot.Apply(new(p[0], p[1], p[2])), n.Rot.Then(new(q[0], q[1], q[2], q[3])));
            }
            Place? Read(Node n)
            {
                if (r.GetAttribute("class") is not ("MissionLocationTemplate" or "LocationObjectContainer") || Describe(id) is not var (name, category)) return null;
                var local = Frame(n).Item1;
                if (!(local.Length >= 0.9 * body.RadiusM && local.Length <= 1.1 * body.RadiusM)) return null;
                return new(name, category, string.Join(", ", new[] { n.Zone, n.Sector }.Where(t => t is not null)) is { Length: > 0 } where ? where : null, false, local);
            }
        }
        return places;
    }

    /// <summary>Name and category from the game's identifier; null for anything that does not help with orientation (probes, meteorites, empty zones).</summary>
    internal static (string Name, string Category)? Describe(string id)
    {
        if (Kind().Match(id) is not { Success: true } m) return null;
        var number = Number().Match(id) is { Success: true } n ? " " + int.Parse(n.Groups[1].Value, CultureInfo.InvariantCulture) : "";
        var title = Title(id);
        return m.Groups[1].Value switch
        {
            "cave" => ((title ?? (id.Contains("_sand_") ? "Sand cave" : "Rock cave")) + number, "cave"),
            "terraformer" => ("Terraformer" + number, "terraformer"),
            "game" or "encounter" or "probe" or "meteorite" => null,
            _ when title is null => null,
            "campsite" => (title + number + (id.Contains("_xs_") ? " (small)" : ""), "campsite"),
            "communications" => (title + number, "survey"),
            "surveyance" => (title, "survey"),
            "agriculture" or "moisture" => (title, "agriculture"),
            "habitation" => (title, "habitation"),
            "extraction" => (title, "mine"),
            "construction" => (title, "construction"),
            "logistics" => (title, "logistics"),
            "science" => (title, "laboratory"),
            "securitypost" => (title, "security"),
            "compound" => (title, "fort"),
            "outlaw" => (title, "outlaw"),
            _ => (title, "other")
        };
    }

    public static string CategoryName(string c) => c switch
    {
        "quantum" => "Quantum targets", "cave" => "Caves", "terraformer" => "Terraformers", "campsite" => "Campsites", "survey" => "Survey stations",
        "agriculture" => "Farms", "habitation" => "Habitations", "mine" => "Mines", "construction" => "Construction sites", "logistics" => "Logistics", "laboratory" => "Laboratories",
        "security" => "Security posts", "fort" => "Forts", "outlaw" => "Outlaw hideouts", _ => "Other"
    };

    /// <summary>The name shown in game is in parentheses, sometimes followed by a number.</summary>
    static string? Title(string id) => Parentheses().Match(id) is { Success: true } m ? m.Groups[1].Value : null;
    [GeneratedRegex(@"\((.+)\)(?:-\d+)?$")] private static partial Regex Parentheses();
    [GeneratedRegex(@"^(?:location_(?:(?:ht|org)_a_)?|ht_a_(?=terraformer))([a-z]+)")] private static partial Regex Kind();
    [GeneratedRegex(@"[-_](\d+)$")] private static partial Regex Number();

    static double[]? Numbers(string? text, int count)
    {
        if (text is null) return null;
        var n = text.Split(',').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
        return n.Length == count && n.All(double.IsFinite) ? n : throw new FormatException("Invalid position.");
    }

    /// <summary>Rotation (quaternion, real part first).</summary>
    internal readonly record struct Turn(double W, double X, double Y, double Z)
    {
        public Vec3 Apply(Vec3 v) { var u = new Vec3(X, Y, Z); var t = 2 * u.Cross(v); return v + W * t + u.Cross(t); }
        public Turn Then(Turn b) => new(W * b.W - X * b.X - Y * b.Y - Z * b.Z, W * b.X + X * b.W + Y * b.Z - Z * b.Y, W * b.Y - X * b.Z + Y * b.W + Z * b.X, W * b.Z + X * b.Y - Y * b.X + Z * b.W);
    }

    public static void Save(string file, IReadOnlyList<Place> places) => AppFiles.WriteText(file, JsonSerializer.Serialize(places));

    /// <summary>Reads back the saved places, or null if the file is missing or damaged.</summary>
    public static IReadOnlyList<Place>? Load(string file)
    {
        try { return File.Exists(file) && JsonSerializer.Deserialize<List<Place>>(File.ReadAllText(file)) is { Count: > 0 } p && p.All(x => x is { Name: not null, Category: not null }) ? p : null; }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException) { return null; }
    }
}
