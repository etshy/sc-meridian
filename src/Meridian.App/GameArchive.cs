using System.Buffers.Binary;
using System.IO;
using System.Text;
using ZstdSharp;
namespace Meridian.App;

/// <summary>Reads a few files from Data.p4k, a ZIP64 archive specific to Star Citizen. Read-only.</summary>
public static class GameArchive
{
    const int TailSize = 65_536 + 200, MaxFile = 64 << 20, Zip64Info = 28;

    /// <summary>Returns the contents of the requested files, in the same order.</summary>
    /// <param name="wanted">Path in the archive and expected size once decompressed, or null if it varies between versions.</param>
    /// <exception cref="InvalidDataException">Unreadable archive, or a file that is missing, encrypted or of an unexpected size.</exception>
    public static byte[][] Read(string path, IReadOnlyList<(string Name, int? Size)> wanted, CancellationToken stop = default)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20, FileOptions.SequentialScan);
        try
        {
            var found = Find(f, wanted, stop);
            return wanted.Select((w, i) => { stop.ThrowIfCancellationRequested(); return Extract(f, w.Name, w.Size, found[i]); }).ToArray();
        }
        catch (Exception e) when (e is EndOfStreamException or ArgumentOutOfRangeException or IndexOutOfRangeException or OverflowException)
        { throw new InvalidDataException("Unreadable game archive.", e); }
    }

    static (long Offset, long Packed, long Size)[] Find(FileStream f, IReadOnlyList<(string Name, int? Size)> wanted, CancellationToken stop)
    {
        var tail = new byte[Math.Min(TailSize, f.Length)];
        f.Seek(-tail.Length, SeekOrigin.End); f.ReadExactly(tail);
        var end = tail.AsSpan().LastIndexOf("PK\x06\x06"u8);
        if (end < 0 || end + 56 > tail.Length) throw new InvalidDataException("Unreadable game archive: index not found.");
        var count = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(end + 32));
        var start = BinaryPrimitives.ReadInt64LittleEndian(tail.AsSpan(end + 48));
        if (count < 0 || start < 0 || start >= f.Length) throw new InvalidDataException("Unreadable game archive: invalid index.");

        // The index is close to 500 MB: it is scanned without being kept in memory.
        var names = wanted.Select((w, i) => (Key: w.Name.ToLowerInvariant(), i)).ToDictionary(t => t.Key, t => t.i);
        var lengths = names.Keys.Select(Encoding.UTF8.GetByteCount).ToHashSet();
        var found = new (long, long, long)[wanted.Count]; var left = wanted.Count;
        Span<byte> head = stackalloc byte[46]; var rest = new byte[3 * ushort.MaxValue];
        f.Seek(start, SeekOrigin.Begin);
        for (long k = 0; k < count && left > 0; k++)
        {
            if (k % 10_000 == 0) stop.ThrowIfCancellationRequested();
            f.ReadExactly(head);
            if (!head.StartsWith("PK\x01\x02"u8)) throw new InvalidDataException("Unreadable game archive: invalid entry.");
            int name = BinaryPrimitives.ReadUInt16LittleEndian(head[28..]), extra = BinaryPrimitives.ReadUInt16LittleEndian(head[30..]), comment = BinaryPrimitives.ReadUInt16LittleEndian(head[32..]);
            f.ReadExactly(rest, 0, name + extra + comment);
            if (!lengths.Contains(name) || !names.Remove(Encoding.UTF8.GetString(rest, 0, name).ToLowerInvariant(), out var i)) continue;
            var x = rest.AsSpan(name, extra);
            if (extra < Zip64Info || BinaryPrimitives.ReadUInt16LittleEndian(x) != 1) throw new InvalidDataException("Game archive: unknown entry format.");
            found[i] = (BinaryPrimitives.ReadInt64LittleEndian(x[20..]), BinaryPrimitives.ReadInt64LittleEndian(x[12..]), BinaryPrimitives.ReadInt64LittleEndian(x[4..])); left--;
        }
        if (left > 0) throw new InvalidDataException($"File missing from this version of the game: {Path.GetFileName(names.Keys.First())}");
        return found;
    }

    static byte[] Extract(FileStream f, string name, int? expected, (long Offset, long Packed, long Size) at)
    {
        if (at.Size is <= 0 or > MaxFile || at.Packed is <= 0 or > MaxFile || at.Offset < 0) throw new InvalidDataException("Game archive: invalid size.");
        var size = expected ?? (int)at.Size;
        Span<byte> head = stackalloc byte[30];
        f.Seek(at.Offset, SeekOrigin.Begin); f.ReadExactly(head);
        f.Seek(BinaryPrimitives.ReadUInt16LittleEndian(head[26..]) + BinaryPrimitives.ReadUInt16LittleEndian(head[28..]), SeekOrigin.Current);
        var packed = new byte[at.Packed]; f.ReadExactly(packed);
        var file = Path.GetFileName(name);
        if (at.Packed == size && packed.AsSpan().StartsWith("PK\x03\x04"u8)) return packed;   // ZIP container, stored as is
        if (!packed.AsSpan().StartsWith((ReadOnlySpan<byte>)[0x28, 0xB5, 0x2F, 0xFD])) throw new InvalidDataException($"Game file encrypted or in an unknown format: {file}");
        var data = new byte[size];
        try
        {
            using var z = new Decompressor();
            if (z.Unwrap(packed, data) != size) throw new InvalidDataException($"The format of {file} has changed in this version of the game.");
        }
        catch (ZstdException e) { throw new InvalidDataException($"The format of {file} has changed in this version of the game.", e); }
        return data;
    }
}
