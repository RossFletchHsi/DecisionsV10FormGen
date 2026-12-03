using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.DataStructures;

public sealed record GeneratedDataStructure(IReadOnlyList<GeneratedFile> Files, string FullName, int Fields, int States, string Folder);

/// <summary>
/// Generates Decisions v10 data structures from a <see cref="DataStructureSpec"/>, copying a Studio export.
/// <para>
/// Store layout (both kinds): entry "0" holds the structure itself (_TOPOBJECT), with
/// children_Count / children_N = {"BinaryStoredObjectId": N}. Each member is a nested JsonStorage store in zip
/// entry "N" holding one DefinedDataTypeDataMember. Child entries come before the JSON entry.
/// The export's Id is "Namespace.Name" and its Name is "Name   [Namespace]" (three spaces).
/// </para>
/// <para>
/// A case structure also needs an Entity Configuration folder (a Folder with an EntityActionsFolderExtention naming
/// the type, referenced from the structure's extensionFolderId) and its Expected Folder States, which live in that folder.
/// </para>
/// </summary>
public sealed class DataStructureGenerator
{
    private const string SimpleType = "DecisionsFramework.Design.DataStructure.SimpleDataStructure";
    private const string CaseType = "DecisionsFramework.Design.DataStructure.CaseDataStructure";
    private const string FolderType = "DecisionsFramework.ServiceLayer.Services.Folder.Folder";
    private const string StateType = "DecisionsFramework.ServiceLayer.Services.Folder.ExpectedFolderState";

    private static readonly Dictionary<string, string> TypeNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["string"] = "System.String", ["text"] = "System.String", ["datetime"] = "System.DateTime", ["date"] = "System.DateTime",
        ["int"] = "System.Int32", ["long"] = "System.Int64", ["decimal"] = "System.Decimal", ["double"] = "System.Double",
        ["bool"] = "System.Boolean", ["boolean"] = "System.Boolean", ["guid"] = "System.Guid",
    };

    private readonly Func<DateTimeOffset> _clock;

    public DataStructureGenerator(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.Now);

    /// <param name="template">A Simple Data Structure .decObj, or a folder holding a case bundle
    /// (Case Data Structure, Entity Configuration folder, at least one Expected Folder State).</param>
    public GeneratedDataStructure Generate(DataStructureSpec spec, string template)
    {
        if (Directory.Exists(template))
        {
            var files = Directory.GetFiles(template, "*.decObj").Select(DecObjFile.Load).ToList();
            DecObjFile Find(string type, string what) => files.FirstOrDefault(f => f.Get("TypeName") == type) ?? throw new SpecException($"Template folder has no {what} export");
            return GenerateCase(spec, Find(CaseType, "Case Data Structure"), Find(FolderType, "Entity Configuration folder"), Find(StateType, "Expected Folder State"));
        }
        var file = DecObjFile.Load(template);
        return file.Get("TypeName") switch
        {
            SimpleType => GenerateSimple(spec, file),
            CaseType => throw new SpecException("A case data structure template must be a folder holding the case bundle (structure, Entity Configuration folder and folder states)"),
            var t => throw new SpecException($"Template is not a data structure (TypeName {t})"),
        };
    }

    public GeneratedDataStructure GenerateSimple(DataStructureSpec spec, DecObjFile template)
    {
        if (spec.Case is not null) throw new SpecException("'case' options need a case data structure template");
        var now = _clock();
        var (doc, fullName, folder) = BuildStructure(spec, template, now, _ => { });
        return new GeneratedDataStructure(new[] { new GeneratedFile(doc) }, fullName, spec.Fields.Count, 0, folder.Path);
    }

    public GeneratedDataStructure GenerateCase(DataStructureSpec spec, DecObjFile structureTemplate, DecObjFile folderTemplate, DecObjFile stateTemplate)
    {
        var now = _clock();
        var states = spec.Case?.States ?? new List<CaseStateSpec> { new() { Name = "Started" }, new() { Name = "Completed", Closed = true } };
        if (states.Count == 0) throw new SpecException("A case data structure needs at least one state");
        foreach (var s in states) if (string.IsNullOrWhiteSpace(s.Name)) throw new SpecException("Every case state needs a name");
        var configFolderId = Ulid.New();

        var (structure, fullName, folder) = BuildStructure(spec, structureTemplate, now, root =>
        {
            if (spec.Case?.Prefix is { } prefix) root["CasePrefix"] = prefix;
            if (spec.Case?.PrefixLength is { } len) root["CasePrefixLength"] = len.ToString();
            root["extensionFolderId"] = configFolderId;
        });

        // ------------------------------------------------------------ Entity Configuration folder
        Gen.RequireV10(folderTemplate, "Entity Configuration folder");
        var folderDoc = folderTemplate.Clone();
        var fx = ElementExport.From(folderDoc);
        var configName = $"{spec.Name} Configuration";
        var configPath = $"{folder.Path}/{configName}";
        var f = fx.Registration;
        f["entityFolderID"] = folder.Id;
        f["entityName"] = configName;
        f["folderID"] = configFolderId;
        f["fullPath"] = configPath;
        f["nestingLevel"] = configPath.Split('/').Length.ToString();
        if (spec.Project?.Id is { Length: > 0 } projectId) f["securityFolderId"] = projectId;
        f["createdOnDate"] = f["modifiedDate"] = Gen.Ticks(now);
        // The folder extension appears twice: inline (store entry named by ExtensionData) and as nested store
        // "extension_data_value". Both copies get the same values.
        var extensionId = Ulid.New();
        void SetExtension(JObj e) { e["TypeName"] = fullName; e["extensionID"] = extensionId; e["entityID"] = configFolderId; }
        if (f.Str("ExtensionData") is { } inlineKey && fx.Entry(inlineKey) is { } inlineExt) SetExtension(inlineExt);
        var children = new List<(string, byte[])>();
        foreach (var (name, bytes) in fx.Children)
        {
            var childStore = JsonTree.ParseObject(JsonStorage.Read(bytes));
            SetExtension(childStore.Obj("0").Obj("V"));
            children.Add((name, JsonStorage.Write(JsonTree.Write(childStore))));
        }
        folderDoc.Data = JsonStorage.Write(JsonTree.Write(fx.Store), children);
        folderDoc.Set("Name", configName);
        folderDoc.Set("Id", configFolderId);
        Gen.Place(folderDoc, new FolderRef { Id = folder.Id, Path = folder.Path }, spec.Project);
        Gen.Stamp(folderDoc, now);

        // ------------------------------------------------------------ Expected Folder States
        Gen.RequireV10(stateTemplate, "Expected Folder State");
        var files = new List<GeneratedFile> { new(structure), new(folderDoc) };
        for (int i = 0; i < states.Count; i++)
        {
            var stateDoc = stateTemplate.Clone();
            var sx = ElementExport.From(stateDoc);
            var v = sx.Registration;
            var id = Ulid.New();
            var entityName = $"[{i + 1}] {states[i].Name}";
            v["id"] = id;
            v["order"] = (i + 1).ToString();
            v["closedState"] = states[i].Closed ? "t" : "f";
            v["startState"] = states[i].Start ? "t" : "f";
            v["stateName"] = states[i].Name;
            v["entityFolderID"] = configFolderId;
            v["entityName"] = entityName;
            v["createdOnDate"] = v["modifiedDate"] = Gen.Ticks(now);
            stateDoc.Data = JsonStorage.Write(JsonTree.Write(sx.Store), sx.Children);
            stateDoc.Set("Name", entityName);
            stateDoc.Set("Id", id);
            Gen.Place(stateDoc, new FolderRef { Id = configFolderId, Path = configPath }, spec.Project);
            Gen.Stamp(stateDoc, now);
            files.Add(new GeneratedFile(stateDoc));
        }
        return new GeneratedDataStructure(files, fullName, spec.Fields.Count, states.Count, folder.Path);
    }

    /// <summary>Builds the structure export itself (simple or case); <paramref name="customize"/> sets kind-specific keys on the root object.</summary>
    private (DecObjFile Doc, string FullName, (string Id, string Path) Folder) BuildStructure(DataStructureSpec spec, DecObjFile template, DateTimeOffset now, Action<JObj> customize)
    {
        Gen.RequireV10(template, "Data structure");
        Gen.RequireIdentifier(spec.Name, "Data structure name");
        if (spec.Fields.Count == 0) throw new SpecException("A data structure needs at least one field");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in spec.Fields)
        {
            Gen.RequireIdentifier(m.Name, "Field name");
            if (!seen.Add(m.Name)) throw new SpecException($"Field '{m.Name}' appears more than once");
        }

        var doc = template.Clone();
        var tx = ElementExport.From(doc);
        var tplRoot = tx.Registration;
        var ns = spec.Namespace ?? tplRoot.Str("dataTypeNameSpace") ?? throw new SpecException("Template has no namespace; set 'namespace' in the spec");
        Gen.RequireIdentifier(ns, "Namespace");
        var fullName = $"{ns}.{spec.Name}";
        var folder = Gen.Place(doc, spec.Folder, spec.Project);

        // Members: copy the template's first member once per field.
        var firstChild = (tplRoot["children_1"] as JObj)?.Str("BinaryStoredObjectId") ?? throw new SpecException("Template structure has no fields to copy from");
        var memberTemplate = tx.ChildObject(firstChild);
        var children = new List<(string, byte[])>();
        for (int i = 0; i < spec.Fields.Count; i++)
        {
            var f = spec.Fields[i];
            var m = NewtonsoftRefs.Copy(memberTemplate, NewtonsoftRefs.NewSharedSet());
            m["id"] = Ulid.New();
            m["relationshipName"] = f.Name;
            m["relatedToDataType"] = ResolveType(f);
            m["isList"] = f.IsList ? "t" : "f";
            m["required"] = f.Required ? "t" : "f";
            m["dataStructureName"] = fullName;
            var store = new JObj { ["0"] = new JObj { ["V"] = m, ["Id"] = 0 } };
            children.Add(((i + 1).ToString(), JsonStorage.Write(JsonTree.Write(store))));
        }

        // Root: rebuild in key order, replacing the children_* block.
        var root = new JObj();
        foreach (var (k, v) in tplRoot)
        {
            if (k == "children_Count")
            {
                root[k] = spec.Fields.Count.ToString();
                for (int i = 1; i <= spec.Fields.Count; i++) root[$"children_{i}"] = new JObj { ["Id"] = 0, ["BinaryStoredObjectId"] = i };
            }
            else if (!k.StartsWith("children_", StringComparison.Ordinal)) root[k] = v;
        }
        root["tableNameOverride"] = $"{ns}_{spec.Name}";
        root["dataTypeFullName"] = fullName;
        root["dataTypeNameSpace"] = ns;
        root["dataTypeName"] = spec.Name;
        root["entityFolderID"] = folder.Id;
        root["entityName"] = $"{spec.Name}   [{ns}]";
        root["createdOnDate"] = root["modifiedDate"] = Gen.Ticks(now);
        customize(root);
        tx.Store.Obj(tx.RegistrationKey)["V"] = root;

        doc.Data = JsonStorage.Write(JsonTree.Write(tx.Store), children);
        doc.Set("Name", root.Str("entityName")!);
        doc.Set("Id", fullName);
        Gen.Stamp(doc, now);
        return (doc, fullName, folder);
    }

    private static string ResolveType(MemberSpec f)
    {
        var t = f.Type ?? "string";
        if (TypeNames.TryGetValue(t, out var full)) return full;
        if (t.StartsWith("System.", StringComparison.Ordinal)) return t;
        throw new SpecException($"Field '{f.Name}': unsupported type '{t}' (use {string.Join(", ", TypeNames.Keys)}, or a full name such as System.Int32)");
    }
}
