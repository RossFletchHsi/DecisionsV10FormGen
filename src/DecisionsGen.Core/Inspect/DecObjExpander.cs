using System.Text;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Inspect;

/// <summary>
/// Unpacks a .decObj into readable files:
/// <c>root\JsonStorage.json</c> (the raw store; nested stores become *.store folders, embedded PNGs .png files)
/// and, for forms, <c>surface.json</c> (the registration's jsonConfigData).
/// </summary>
public static class DecObjExpander
{
    /// <returns>One line per file written, with paths relative to <paramref name="outDir"/>.</returns>
    public static IReadOnlyList<string> Expand(string decObjPath, string outDir)
    {
        outDir = Path.GetFullPath(outDir);
        Directory.CreateDirectory(outDir);
        var file = DecObjFile.Load(decObjPath);
        var lines = new List<string>();
        ExpandStore(file.Data, Path.Combine(outDir, "root"), outDir, lines);

        if (ElementExport.From(file) is { SurfaceJson: { } surface } export)
        {
            File.WriteAllText(Path.Combine(outDir, "surface.json"), Pretty(surface), new UTF8Encoding(false));
            lines.Add($"\\surface.json  designer surface of {export.TypeName.Split('.')[^1]} '{export.Registration.Str("entityName")}'");
        }
        return lines;
    }

    // Indented for reading. Our parser keeps keys that differ only by case (Decisions has many), which ConvertFrom-Json rejects.
    private static string Pretty(string json) => JsonTree.Write(JsonTree.Parse(json), indented: true);

    private static void ExpandStore(byte[] store, string dir, string outDir, List<string> lines)
    {
        Directory.CreateDirectory(dir);
        foreach (var (name, bytes, compressed) in JsonStorage.ReadEntries(store))
        {
            lines.Add($"{dir[outDir.Length..]}\\{name}  {bytes.Length} bytes  (compressed {compressed})");
            if (JsonStorage.IsJsonStorage(bytes)) ExpandStore(bytes, Path.Combine(dir, name + ".store"), outDir, lines);
            else if (bytes.Length > 4 && bytes[0] == 0x89 && bytes[1] == 0x50) File.WriteAllBytes(Path.Combine(dir, name + ".png"), bytes);
            else File.WriteAllText(Path.Combine(dir, name + ".json"), Pretty(Encoding.UTF8.GetString(bytes)), new UTF8Encoding(false));
        }
    }
}
