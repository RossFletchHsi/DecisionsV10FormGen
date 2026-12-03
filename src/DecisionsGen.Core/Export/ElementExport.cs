using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Export;

/// <summary>
/// A decoded .decObj: the XML wrapper plus its JSON store.
/// <para>
/// The store is a dictionary keyed "0", "1", … whose entries look like <c>{ "V": {...}, "Id": n }</c>.
/// <c>store["0"].V.topObject</c> names the ElementRegistration entry. Other entries (DataDeclaration,
/// OutputScenario, …) are referenced by comma-separated key lists such as <c>inputs</c>, <c>outputs</c>
/// and <c>dataOutputs</c>; an empty list is written as ",".
/// </para>
/// </summary>
public sealed class ElementExport
{
    private ElementExport(DecObjFile file, JObj store, IReadOnlyList<(string Name, byte[] Bytes)> children)
    {
        File = file;
        Store = store;
        Children = children;
    }

    public DecObjFile File { get; }
    public JObj Store { get; }

    /// <summary>The store's other zip entries, in archive order: nested stores (data-structure members, folder extensions) and thumbnail PNGs.</summary>
    public IReadOnlyList<(string Name, byte[] Bytes)> Children { get; }

    /// <summary>The main object of a nested child store, e.g. a data-structure member.</summary>
    public JObj ChildObject(string name)
    {
        var bytes = Children.FirstOrDefault(c => c.Name == name).Bytes ?? throw new InvalidDataException($"Store has no child entry '{name}'.");
        return JsonTree.ParseObject(JsonStorage.Read(bytes)).Obj("0").Obj("V");
    }

    /// <summary>
    /// Key of the main object. Form exports point at it from entry "0" via topObject; flow and data-structure
    /// exports store it in entry "0" itself (marked with _TOPOBJECT).
    /// </summary>
    public string RegistrationKey => Store.Obj("0").Obj("V").Str("topObject") ?? "0";
    public JObj Registration => Store.Obj(RegistrationKey).Obj("V");

    /// <summary>The store entry (its "V" object) for a key, or null.</summary>
    public JObj? Entry(string key) => (Store[key] as JObj)?["V"] as JObj;

    /// <summary>Entries named by a comma-separated key list such as a registration's "inputs".</summary>
    public IEnumerable<JObj> Entries(string? keyList) =>
        (keyList ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(k => Entry(k) ?? throw new InvalidDataException($"Store has no entry '{k}'."));

    /// <summary>The main object's .NET type name, without the assembly part.</summary>
    public string TypeName => (Registration.Str("_TYPENAME") ?? "").Split(',')[0];

    /// <summary>The designer JSON (jsonConfigData) of a form or flow registration, or null for other element types.</summary>
    public string? SurfaceJson => Registration.Str("jsonConfigData") is { Length: > 0 } s ? s : null;

    public static ElementExport Load(string path) => From(DecObjFile.Load(path));

    public static ElementExport From(DecObjFile file)
    {
        var entries = JsonStorage.ReadEntries(file.Data);
        var json = entries.FirstOrDefault(e => e.Name == JsonStorage.EntryName).Bytes ?? throw new InvalidDataException("Store has no JsonStorage entry.");
        var children = entries.Where(e => e.Name != JsonStorage.EntryName).Select(e => (e.Name, e.Bytes)).ToList();
        return new(file, JsonTree.ParseObject(System.Text.Encoding.UTF8.GetString(json)), children);
    }

    /// <summary>The file name Studio gives this element in a project export: {Type}__[{Id}]__{Name}.decObj.</summary>
    public static string ProjectFileName(DecObjFile file)
    {
        static string Clean(string s, int max) { var c = new string(s.Where(char.IsLetterOrDigit).ToArray()); return c.Length > max ? c[..max] : c; }
        var type = (file.Get("TypeName") ?? "Element").Split('.')[^1];
        return $"{type}__[{Clean(file.Id, 64)}]__{Clean(file.Name, 31)}.decObj";
    }
}
