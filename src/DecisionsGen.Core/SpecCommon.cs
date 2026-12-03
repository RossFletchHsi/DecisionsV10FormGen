using System.Text.Json;
using DecisionsGen.Core.Export;

namespace DecisionsGen.Core;

/// <summary>Where a generated element goes. Unset values fall back to the template's.</summary>
public sealed class FolderRef
{
    public string? Id { get; set; }
    public string? Path { get; set; }
}

public sealed class ProjectRef
{
    public string? Id { get; set; }
    public string? Name { get; set; }
}

/// <summary>A generated export plus the file name Studio would give it in a project export.</summary>
public sealed record GeneratedFile(DecObjFile Document)
{
    public string FileName => ElementExport.ProjectFileName(Document);
}

internal static class SpecJson
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Deserializes a spec after checking its required top-level keys, so a missing key gets a clear message.</summary>
    public static T Parse<T>(string json, params string[] required) where T : class
    {
        using (var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }))
            foreach (var req in required)
                if (!doc.RootElement.EnumerateObject().Any(p => string.Equals(p.Name, req, StringComparison.OrdinalIgnoreCase)))
                    throw new SpecException($"Spec is missing '{req}'");
        return JsonSerializer.Deserialize<T>(json, Options) ?? throw new SpecException("Spec is empty");
    }
}

/// <summary>Helpers shared by the generators.</summary>
internal static class Gen
{
    public static readonly System.Text.RegularExpressions.Regex Identifier = new("^[A-Za-z_][A-Za-z0-9_]*$");

    public static void RequireIdentifier(string? value, string what)
    {
        if (!Identifier.IsMatch(value ?? "")) throw new SpecException($"{what} '{value}' must be a simple identifier (letters, digits, _; not starting with a digit)");
    }

    public static void RequireV10(DecObjFile template, string what)
    {
        if (!template.PlatformVersion.StartsWith("10.")) throw new SpecException($"{what} template must be a v10 export (got {template.PlatformVersion})");
    }

    /// <summary>Applies folder/project overrides to the XML wrapper and returns the folder (id, path) the element lands in.</summary>
    public static (string Id, string Path) Place(DecObjFile doc, FolderRef? folder, ProjectRef? project)
    {
        var id = folder?.Id is { Length: > 0 } fid ? fid : doc.Get("ParentFolderId") ?? "";
        var path = folder?.Path is { Length: > 0 } fp ? fp : doc.Get("ParentFolderPath") ?? "";
        doc.Set("ParentFolderId", id);
        doc.Set("ParentFolderPath", path);
        if (project is not null) { doc.Set("ProjectId", project.Id ?? ""); doc.Set("ProjectName", project.Name ?? ""); }
        return (id, path);
    }

    public static void Stamp(DecObjFile doc, DateTimeOffset now)
    {
        var stamp = now.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz");
        doc.Set("ExportedOn", stamp);
        doc.Set("ModifiedOn", stamp);
    }

    /// <summary>"FirstName" → "First Name", the way Studio titles variables.</summary>
    public static string Title(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name, "(?<=[a-z0-9])(?=[A-Z])|(?<=[A-Z])(?=[A-Z][a-z])", " ");

    /// <summary>Lower-case letters and digits only, as Decisions builds element slugs and REST URLs.</summary>
    public static string Slug(string s) => new(s.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

    public static string Ticks(DateTimeOffset now) => now.UtcDateTime.Ticks.ToString();
}
