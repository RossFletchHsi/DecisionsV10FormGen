namespace DecisionsGen.Core.DataStructures;

/// <summary>
/// The JSON spec a data structure is generated from. With a simple-structure template it produces one
/// Simple Data Structure; with a case-structure template folder it produces a Case Data Structure plus its
/// Entity Configuration folder and one Expected Folder State per case state.
/// </summary>
public sealed class DataStructureSpec
{
    /// <summary>Type name; must be a simple identifier.</summary>
    public string Name { get; set; } = "";
    /// <summary>Type namespace. Defaults to the template's (Studio uses the project name without spaces).</summary>
    public string? Namespace { get; set; }
    public FolderRef? Folder { get; set; }
    public ProjectRef? Project { get; set; }
    public List<MemberSpec> Fields { get; set; } = new();
    /// <summary>Case options. Only used with a case-structure template.</summary>
    public CaseSpec? Case { get; set; }

    public static DataStructureSpec Load(string path) => Parse(File.ReadAllText(path));

    public static DataStructureSpec Parse(string json) => SpecJson.Parse<DataStructureSpec>(json, "name", "fields");
}

public sealed class MemberSpec
{
    public string Name { get; set; } = "";
    /// <summary>string (default), datetime, int, long, decimal, double, bool, guid, or a full .NET type name such as System.Int32.</summary>
    public string? Type { get; set; }
    public bool Required { get; set; }
    public bool IsList { get; set; }
}

public sealed class CaseSpec
{
    /// <summary>Case number prefix, e.g. "C" gives C000001. Defaults to the template's.</summary>
    public string? Prefix { get; set; }
    /// <summary>Digits in the case number. Defaults to the template's.</summary>
    public int? PrefixLength { get; set; }
    /// <summary>Case states in order. Defaults to Started, Completed (closed).</summary>
    public List<CaseStateSpec>? States { get; set; }
}

public sealed class CaseStateSpec
{
    public string Name { get; set; } = "";
    /// <summary>Cases in this state are closed.</summary>
    public bool Closed { get; set; }
    /// <summary>New cases start in this state.</summary>
    public bool Start { get; set; }
}
