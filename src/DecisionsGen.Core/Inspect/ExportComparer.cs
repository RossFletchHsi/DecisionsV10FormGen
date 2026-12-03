using System.Text.RegularExpressions;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Inspect;

public sealed record CompareResult(string Summary, IReadOnlyList<string> Differences, bool Truncated);

/// <summary>
/// Structural diff of two exports of the same kind: registration (or data-structure root), designer surface of a
/// form or flow, declarations flattened by name, nested child stores, and the key XML metadata. ULIDs and GUIDs are
/// masked first, so freshly generated IDs don't show as differences.
/// </summary>
public static class ExportComparer
{
    private static readonly string[] XmlFields = { "Name", "Id", "ParentFolderId", "ParentFolderPath", "ShortTypeName", "TypeName", "PlatformVersion", "ProjectId", "ProjectName", "RelatedIds" };

    public static CompareResult Compare(string pathA, string pathB, int max = 60) => Compare(DecObjFile.Load(pathA), DecObjFile.Load(pathB), max);

    public static CompareResult Compare(DecObjFile a, DecObjFile b, int max = 60)
    {
        var fa = Read(a);
        var fb = Read(b);
        var diffs = new List<string>();
        CompareNode(fa.Surface, fb.Surface, "surface", diffs, max);
        CompareNode(fa.Reg, fb.Reg, "registration", diffs, max);
        CompareNode(fa.Decl, fb.Decl, "declarations", diffs, max);
        CompareNode(fa.Children, fb.Children, "children", diffs, max);
        foreach (var n in XmlFields)
        {
            if (diffs.Count >= max) break;
            var (va, vb) = (Mask(a.Get(n) ?? ""), Mask(b.Get(n) ?? ""));
            if (va != vb) diffs.Add($"xml.{n} : '{va}' -> '{vb}'");
        }
        var summary = $"surface $id/$ref counts: A {fa.Ids}/{fa.Refs}   B {fb.Ids}/{fb.Refs}";
        return new CompareResult(summary, diffs, diffs.Count >= max);
    }

    private sealed record Form(JObj Reg, JObj Decl, object? Surface, int Ids, int Refs, JObj Children);

    private static readonly Regex Guid = new(@"\b[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\b");

    /// <summary>Replaces generated IDs (ULIDs and GUIDs) with placeholders.</summary>
    private static string Mask(string text) => Guid.Replace(Ulid.Pattern().Replace(text, "ULID"), "GUID");

    private static Form Read(DecObjFile file)
    {
        var entries = JsonStorage.ReadEntries(file.Data);
        var text = Mask(System.Text.Encoding.UTF8.GetString(entries.First(e => e.Name == JsonStorage.EntryName).Bytes));
        var store = JsonTree.ParseObject(text);
        // Forms point at the registration via topObject; flows and data structures keep it in entry "0".
        var reg = store.Obj(store.Obj("0").Obj("V").Str("topObject") ?? "0").Obj("V");
        var surfaceText = reg.Str("jsonConfigData");
        reg["jsonConfigData"] = "(surface)";

        string Describe(string? keyList) => string.Join("; ", (keyList ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(k =>
        {
            var d = store.Obj(k).Obj("V");
            return $"{d.Str("name")}/{d.Str("dataType")}/req={d.Str("isRequired")}";
        }));
        // Declarations are flattened by name so their store numbering doesn't matter.
        var decl = new JObj();
        foreach (var (_, entry) in store)
            if (entry is JObj { } e && e["V"] is JObj v && (v.Str("_TYPENAME") ?? "").Contains("OutputScenario"))
                decl[$"outcome:{v.Str("name")}"] = Describe(v.Str("dataOutputs"));
        decl["inputs"] = Describe(reg.Str("inputs"));

        object? surface = surfaceText is { Length: > 0 } ? JsonTree.Parse(surfaceText) : null;
        int Count(string pattern) => surfaceText is null ? 0 : Regex.Matches(surfaceText, pattern).Count;

        // Nested stores (data-structure members, folder extensions) compare as JSON; other entries (PNG previews) by size.
        var children = new JObj();
        foreach (var (name, bytes, _) in entries.Where(e => e.Name != JsonStorage.EntryName))
            children[name] = JsonStorage.IsJsonStorage(bytes) ? JsonTree.Parse(Mask(JsonStorage.Read(bytes))) : $"(binary, {bytes.Length} bytes)";
        return new Form(reg, decl, surface, Count("\"\\$id\""), Count("\"\\$ref\""), children);
    }

    private static void CompareNode(object? a, object? b, string path, List<string> diffs, int max)
    {
        if (diffs.Count >= max) return;
        if (a is JObj da && b is JObj db)
        {
            foreach (var k in da.Keys.Union(db.Keys).OrderBy(k => k, StringComparer.OrdinalIgnoreCase))
            {
                if (!da.ContainsKey(k)) diffs.Add($"{path}.{k} : only in B");
                else if (!db.ContainsKey(k)) diffs.Add($"{path}.{k} : only in A");
                else CompareNode(da[k], db[k], $"{path}.{k}", diffs, max);
                if (diffs.Count >= max) return;
            }
        }
        else if (a is List<object?> la && b is List<object?> lb)
        {
            if (la.Count != lb.Count) diffs.Add($"{path} : length {la.Count} vs {lb.Count}");
            for (int i = 0; i < Math.Min(la.Count, lb.Count); i++) CompareNode(la[i], lb[i], $"{path}[{i}]", diffs, max);
        }
        else if (Kind(a) != Kind(b) && (a is JObj || b is JObj || a is List<object?> || b is List<object?> || a is null || b is null))
        {
            diffs.Add($"{path} : type {Kind(a)} -> {Kind(b)}");
        }
        else if (!string.Equals(JsonTree.AsText(a), JsonTree.AsText(b), StringComparison.Ordinal))
        {
            diffs.Add($"{path} : '{JsonTree.AsText(a)}' -> '{JsonTree.AsText(b)}'");
        }
    }

    private static string Kind(object? v) => v switch
    {
        null => "null",
        JObj => "Object",
        List<object?> => "Array",
        string => "String",
        bool => "Boolean",
        _ => "Number",
    };
}
