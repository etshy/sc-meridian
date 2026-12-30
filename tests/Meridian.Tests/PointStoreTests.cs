using System.IO;
using Meridian.Core;
namespace Meridian.Tests;

public sealed class PointStoreTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("meridian-test").FullName;
    string File1 => Path.Combine(_dir, "points.json");
    string Backup => Path.Combine(_dir, "points.bak.json");
    static SavedPoint P(string n) => new(Guid.NewGuid(), n, "swamp", "note é", new(1.5, 2, -3), true, new(2026, 12, 30, 1, 2, 3, TimeSpan.Zero));
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact] public void Round_trip() { var p = P("Swamp 1"); new PointStore(File1).Save([p]); Assert.Equal(p, Assert.Single(new PointStore(File1).Load())); }
    [Fact] public void Missing_file() => Assert.Empty(new PointStore(File1).Load());
    [Fact] public void Creates_the_folder() { var f = Path.Combine(_dir, "a", "points.json"); new PointStore(f).Save([P("x")]); Assert.Single(new PointStore(f).Load()); }
    [Fact] public void Truncated_file_falls_back_to_the_copy()
    {
        var s = new PointStore(File1); s.Save([P("old")]); s.Save([P("old"), P("new")]);
        File.WriteAllText(File1, "[{\"Id\":");
        var again = new PointStore(File1);
        Assert.Equal("old", Assert.Single(again.Load()).Name); Assert.True(again.RestoredFromBackup);
        again.Save([P("next")]);                       // the good copy is not replaced by the damaged file
        File.WriteAllText(File1, "x");
        Assert.Equal("old", Assert.Single(new PointStore(File1).Load()).Name);
    }
    [Fact] public void Two_damaged_files_are_left_untouched()
    {
        File.WriteAllText(File1, "x"); File.WriteAllText(Backup, "y");
        Assert.Throws<InvalidDataException>(() => new PointStore(File1).Load());
        Assert.Equal(("x", "y"), (File.ReadAllText(File1), File.ReadAllText(Backup)));
    }
}
