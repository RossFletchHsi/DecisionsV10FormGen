
namespace DecisionsGen.Core.Forms;

/// <summary>The JSON spec a form is generated from. See README.md for every option.</summary>
public sealed class FormSpec
{
    /// <summary>Reuse an existing form ID so that importing replaces that form. Null: a new ID each run.</summary>
    public string? Id { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Form title shown to users. Defaults to Name.</summary>
    public string? Title { get; set; }
    public FolderRef? Folder { get; set; }
    public ProjectRef? Project { get; set; }
    /// <summary>Default field width out of 12.</summary>
    public int? FieldColumns { get; set; }
    public List<FieldSpec> Fields { get; set; } = new();
    public List<ButtonSpec> Buttons { get; set; } = new();
    /// <summary>Defaults to the first button that returns data.</summary>
    public string? DefaultOutcome { get; set; }

    public static FormSpec Load(string path) => Parse(File.ReadAllText(path));

    public static FormSpec Parse(string json) => SpecJson.Parse<FormSpec>(json, "name", "fields", "buttons");
}

public sealed class FieldSpec
{
    /// <summary>Data name; must be a simple identifier.</summary>
    public string Name { get; set; } = "";
    /// <summary>Defaults to Name.</summary>
    public string? Label { get; set; }
    /// <summary>"text" (Text Box, the default) or "textarea" (Text Area).</summary>
    public string? Type { get; set; }
    /// <summary>Required on outcomes that return data and validate.</summary>
    public bool Required { get; set; }
    /// <summary>The form also accepts this value as an input.</summary>
    public bool Input { get; set; }
    /// <summary>Width out of 12; defaults to the spec's FieldColumns.</summary>
    public int? Columns { get; set; }
}

public sealed class ButtonSpec
{
    public string Text { get; set; } = "";
    /// <summary>Outcome path name. Defaults to Text.</summary>
    public string? Outcome { get; set; }
    /// <summary>False: the outcome returns no field values (Cancel). Default true.</summary>
    public bool? ReturnsData { get; set; }
    /// <summary>Confirmation message shown before the outcome runs.</summary>
    public string? Confirm { get; set; }
    /// <summary>"primary" or "secondary". Default: primary if it returns data, otherwise secondary.</summary>
    public string? Style { get; set; }
    /// <summary>False makes required fields optional on this outcome (Save Draft). Default true.</summary>
    public bool? Validate { get; set; }
}
