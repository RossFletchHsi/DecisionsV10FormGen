using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Inspect;

/// <summary>Renders a flow definition as its steps (with constant inputs) and the connections between them.</summary>
public static class FlowOutline
{
    public static bool IsFlow(string surfaceJson) => surfaceJson.Contains("\"DecisionsFramework.Design.Flow.Flow\"", StringComparison.Ordinal);

    public static IReadOnlyList<string> Render(string surfaceJson)
    {
        var flow = JsonTree.ParseObject(surfaceJson);
        NewtonsoftRefs.Resolve(flow);
        string Kind(JObj s) => (s.Obj("wrappedStep").Str("$type") ?? "").Split(',')[0].Split('.')[^1];
        string Label(JObj s) => s.Str("name") is { Length: > 0 } n ? n : Kind(s);

        var lines = new List<string> { $"Flow '{flow.Str("name")}'", "  steps:" };
        foreach (var s in flow.Objects("steps"))
        {
            var detail = string.Join(", ", s.Objects("inputMappings").Select(m =>
                m["JsonHolder"] is JObj h ? $"{m.Str("InputDataName")} = \"{h.Str("Value")}\"" : $"{m.Str("InputDataName")} ({m.Str("$type")?.Split('.')[^1]})"));
            if (Kind(s) == "EndStep") detail = $"outcome {s.Obj("wrappedStep").Str("outcomeName")}";
            lines.Add($"    [{Kind(s)}] {Label(s)}  @({s.Str("x")},{s.Str("y")})  {detail}".TrimEnd());
        }
        lines.Add("  connections:");
        foreach (var c in flow.Objects("connections"))
            lines.Add($"    {Label((JObj)c["FromStep"]!)} --{c.Str("FromOutcomeName")}--> {Label((JObj)c["ToStep"]!)}");
        return lines;
    }
}
