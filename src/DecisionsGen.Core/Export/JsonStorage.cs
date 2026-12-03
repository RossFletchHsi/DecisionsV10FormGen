using System.IO.Compression;
using System.Text;

namespace DecisionsGen.Core.Export;

/// <summary>
/// Decisions' binary store format: the ASCII prefix "JsonStorage" (11 bytes) followed by a zip archive.
/// The top-level store holds one entry, also named "JsonStorage", with the element's JSON.
/// </summary>
public static class JsonStorage
{
    public const string EntryName = "JsonStorage";
    private static readonly byte[] Prefix = Encoding.ASCII.GetBytes("JsonStorage");

    public static bool IsJsonStorage(ReadOnlySpan<byte> b) =>
        b.Length >= 15 && b[..11].SequenceEqual(Prefix) && b[11] == 0x50 && b[12] == 0x4B; // "PK"

    /// <summary>Every entry in the store's zip, in archive order.</summary>
    public static IReadOnlyList<(string Name, byte[] Bytes, long CompressedLength)> ReadEntries(byte[] store)
    {
        if (!IsJsonStorage(store)) throw new InvalidDataException("Data is not a JsonStorage archive.");
        using var zip = new ZipArchive(new MemoryStream(store, 11, store.Length - 11), ZipArchiveMode.Read);
        var list = new List<(string, byte[], long)>();
        foreach (var e in zip.Entries)
        {
            using var s = e.Open();
            using var m = new MemoryStream();
            s.CopyTo(m);
            list.Add((e.FullName, m.ToArray(), e.CompressedLength));
        }
        return list;
    }

    /// <summary>The JSON text of the "JsonStorage" entry.</summary>
    public static string Read(byte[] store)
    {
        foreach (var (name, bytes, _) in ReadEntries(store))
            if (name == EntryName) return Encoding.UTF8.GetString(bytes);
        throw new InvalidDataException($"Store has no '{EntryName}' entry.");
    }

    /// <summary>A store holding only the JSON entry.</summary>
    public static byte[] Write(string json) => Write(json, Array.Empty<(string, byte[])>());

    /// <summary>
    /// A store with extra entries (nested child stores, thumbnail PNGs) written before the JSON entry,
    /// which is the order Studio uses. Store JSON refers to them as {"BinaryStoredObjectId": n} with entry name "n".
    /// </summary>
    public static byte[] Write(string json, IEnumerable<(string Name, byte[] Bytes)> children)
    {
        // Build the zip on its own stream and prepend the prefix afterwards: ZipArchive records absolute
        // stream offsets, so writing the prefix into the same stream would shift every offset by 11 bytes.
        using var zipStream = new MemoryStream();
        using (var zip = new ZipArchive(zipStream, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in children)
                using (var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open()) s.Write(bytes);
            using (var s = zip.CreateEntry(EntryName, CompressionLevel.Optimal).Open())
                s.Write(Encoding.UTF8.GetBytes(json));
        }
        return [.. Prefix, .. zipStream.ToArray()];
    }
}
