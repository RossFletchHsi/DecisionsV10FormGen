using System.Text.RegularExpressions;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Inspect;

/// <summary>Renders the control tree of a v10 form surface (FlexLayout containers and their controls), one line per node.</summary>
public static class FormTree
{
    private static readonly string[] Shown = { "Text", "DataName", "OutcomePathName", "FlexColumns", "Columns" };
    private static readonly string[] ShownIfNotZero = { "InitiallyVisibleSource", "InitiallyEnabledSource" };

    /// <summary>Accepts a .decObj form or flow export, or a surface.json file. Flows are rendered by <see cref="FlowOutline"/>.</summary>
    public static IReadOnlyList<string> FromFile(string path)
    {
        string surface = Path.GetExtension(path).Equals(".decObj", StringComparison.OrdinalIgnoreCase)
            ? ElementExport.Load(path).SurfaceJson ?? throw new SpecException($"{path} is not a form or flow export (no jsonConfigData)")
            : File.ReadAllText(path);
        return FlowOutline.IsFlow(surface) ? FlowOutline.Render(surface) : Render(surface);
    }

    public static IReadOnlyList<string> Render(string surfaceJson)
    {
        var lines = new List<string>();
        Show(JsonTree.ParseObject(surfaceJson).Obj("RootContainer"), 0, "", lines);
        return lines;
    }

    private static string ShortType(string? t) => (t ?? "").Split(',')[0].Split('.')[^1];

    private static void Show(JObj n, int depth, string info, List<string> lines)
    {
        var extra = new List<string>();
        foreach (var p in Shown) if (n.Str(p) is { Length: > 0 } v) extra.Add($"{p}={v}");
        foreach (var p in ShownIfNotZero) if (n.ContainsKey(p) && n.Str(p) != "0") extra.Add($"{p}={n.Str(p)}");
        var text = string.Join(" | ", extra);
        if (text.Length > 120) text = text[..120] + "...";
        lines.Add($"{new string(' ', depth * 2)}[{n.Str("$id")}] {ShortType(n.Str("$type"))} {info}  '{n.Str("ComponentName")}'  {text}".TrimEnd());

        foreach (var ci in n.Objects("ChildrenInfo"))
        {
            JObj? child = null;
            var meta = new List<string>();
            foreach (var (k, v) in ci)
            {
                if (v is JObj o && Regex.IsMatch(o.Str("$type") ?? "", @"Silverdark|Decisions\."))
                {
                    if (child is null && o.ContainsKey("ComponentName")) child = o;
                }
                else if (v is not JObj && k is not ("$id" or "$type"))
                {
                    // Show type names short: the full assembly-qualified name drowns the line.
                    meta.Add(k == "ChildType" ? $"{k}={ShortType(JsonTree.AsText(v))}" : $"{k}={JsonTree.AsText(v)}");
                }
            }
            if (child is not null) Show(child, depth + 1, "{" + string.Join(",", meta) + "}", lines);
            else lines.Add($"{new string(' ', (depth + 1) * 2)}?? ChildrenInfo keys: {string.Join(",", ci.Keys)}");
        }
    }
}
