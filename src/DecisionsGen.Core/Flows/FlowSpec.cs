namespace DecisionsGen.Core.Flows;

/// <summary>
/// The JSON spec a flow is generated from: Start → one Create Data step per entry in <see cref="Steps"/> → End.
/// </summary>
public sealed class FlowSpec
{
    /// <summary>Reuse an existing flow ID so that importing replaces that flow. Null: a new ID each run.</summary>
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public FolderRef? Folder { get; set; }
    public ProjectRef? Project { get; set; }
    /// <summary>Name of the End step's outcome. Defaults to the template's ("Done").</summary>
    public string? Outcome { get; set; }
    public List<FlowStepSpec> Steps { get; set; } = new();

    public static FlowSpec Load(string path) => Parse(File.ReadAllText(path));

    public static FlowSpec Parse(string json) => SpecJson.Parse<FlowSpec>(json, "name", "steps");
}

public sealed class FlowStepSpec
{
    /// <summary>Step kind. Only "createData" is supported: it sets a flow variable to a constant text value.</summary>
    public string? Type { get; set; }
    /// <summary>Variable name; must be a simple identifier.</summary>
    public string Name { get; set; } = "";
    /// <summary>Display name of the variable. Defaults to Name split into words ("FirstName" → "First Name").</summary>
    public string? Label { get; set; }
    /// <summary>The constant text value.</summary>
    public string Value { get; set; } = "";
}
