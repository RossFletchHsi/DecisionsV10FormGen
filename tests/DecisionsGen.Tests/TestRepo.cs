using DecisionsGen.Core.Export;
using DecisionsGen.Core.Inspect;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Tests;

/// <summary>Paths into the repository (templates/, examples/) and shared assertions.</summary>
internal static class TestRepo
{
    public static readonly string Root = FindRoot();

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(System.IO.Path.Combine(dir.FullName, "DecisionsGen.slnx"))) return dir.FullName;
        throw new InvalidOperationException("Could not find the repository root (DecisionsGen.slnx).");
    }

    public static string Path(params string[] parts) => System.IO.Path.Combine(new[] { Root }.Concat(parts).ToArray());

    public static readonly DateTimeOffset FixedNow = new(2026, 12, 2, 12, 0, 0, TimeSpan.FromHours(-7));
    public static Func<DateTimeOffset> Clock => () => FixedNow;

    /// <summary>Differences between two exports, ignoring the creation/modification timestamps that always change.</summary>
    public static List<string> MeaningfulDiffs(DecObjFile expected, DecObjFile actual) =>
        ExportComparer.Compare(expected, actual, max: 500).Differences
            .Where(d => !d.StartsWith("registration.createdOnDate") && !d.StartsWith("registration.modifiedDate"))
            .ToList();

    /// <summary>A form or flow's designer graph with $ref stubs resolved to shared instances.</summary>
    public static JObj Surface(DecObjFile file)
    {
        var s = JsonTree.ParseObject(ElementExport.From(file).SurfaceJson!);
        NewtonsoftRefs.Resolve(s);
        return s;
    }

    public static string TempDir()
    {
        var d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "decgen-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }
}
