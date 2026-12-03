using System.Text.RegularExpressions;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Forms;

public sealed record GeneratedForm(DecObjFile Document, string FormId, int Fields, int Buttons, int Inputs, string Folder);

/// <summary>
/// Generates a Decisions v10 form from a <see cref="FormSpec"/> by copying controls out of a
/// Studio-exported template form. Every form, layout, control and declaration gets a fresh ULID.
/// <para>
/// Several details reproduce what Studio writes, on purpose. Check a real Studio export before
/// changing them: requiredOnOutputs/optionalOnOutputs are string arrays or null, text-area output
/// declarations are never marked required, and declarations are numbered inputs first, then each
/// outcome's outputs followed by the outcome itself.
/// </para>
/// </summary>
public sealed partial class FormGenerator
{
    private const string TextBox = "SilverTextBox", TextArea = "SilverTextArea", Button = "SilverButton";

    private readonly Func<DateTimeOffset> _clock;

    public FormGenerator(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.Now);

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex Identifier();

    public GeneratedForm Generate(FormSpec spec, string templatePath) => Generate(spec, DecObjFile.Load(templatePath));

    public GeneratedForm Generate(FormSpec spec, DecObjFile template)
    {
        if (string.IsNullOrWhiteSpace(spec.Name)) throw new SpecException("Spec is missing 'name'");
        if (!template.PlatformVersion.StartsWith("10.")) throw new SpecException($"Template must be a v10 export (got {template.PlatformVersion})");

        var doc = template.Clone();
        var tplExport = ElementExport.From(doc);
        var store = tplExport.Store;
        var tplReg = tplExport.Registration;
        var surface = JsonTree.ParseObject(tplExport.SurfaceJson ?? throw new SpecException("Template is not a form (no jsonConfigData)"));
        NewtonsoftRefs.Resolve(surface);
        var shared = NewtonsoftRefs.NewSharedSet();
        if (surface["FormFont"] is JObj font) shared.Add(font); // the one object every control shares

        // ------------------------------------------------------------ locate templates
        // First layout holding a text box or text area = fields layout; first holding a button = buttons layout.
        var root = surface.Obj("RootContainer");
        JObj? fieldsLayout = null, buttonsLayout = null;
        var tpl = new Dictionary<string, JObj>();
        var buttonTemplates = new List<JObj>();
        foreach (var ci in root.Objects("ChildrenInfo"))
        {
            var layout = ci.Obj("Child");
            foreach (var inner in layout.Objects("ChildrenInfo"))
            {
                var t = ShortType(inner.Obj("Child").Str("$type"));
                tpl.TryAdd(t, inner);
                if (t == Button) buttonTemplates.Add(inner);
                if (t is TextBox or TextArea) fieldsLayout ??= layout;
                if (t == Button) buttonsLayout ??= layout;
            }
        }
        foreach (var need in new[] { TextBox, TextArea, Button })
            if (!tpl.ContainsKey(need)) throw new SpecException($"Template has no {need} to copy from");
        if (ReferenceEquals(fieldsLayout, buttonsLayout)) throw new SpecException("Template must keep fields and buttons in separate Flex Layouts");
        // The template's outline-styled button is "secondary", the plain one "primary".
        bool IsOutline(JObj b) => (b.Obj("Child").Str("CssClass") ?? "").Contains("outline", StringComparison.OrdinalIgnoreCase);
        var secondaryTpl = buttonTemplates.FirstOrDefault(IsOutline) ?? buttonTemplates[0];
        var primaryTpl = buttonTemplates.FirstOrDefault(b => !IsOutline(b)) ?? buttonTemplates[0];

        // ------------------------------------------------------------ outcomes
        var buttons = spec.Buttons.Select(b =>
        {
            var returns = b.ReturnsData ?? true;
            var style = b.Style ?? (returns ? "primary" : "secondary");
            if (style is not ("primary" or "secondary")) throw new SpecException($"Button '{b.Text}': style must be primary or secondary");
            return new Outcome(b.Text, b.Outcome ?? b.Text, returns, b.Confirm, style, b.Validate ?? true);
        }).ToList();
        var dataOutcomes = buttons.Where(b => b.Returns).Select(b => b.Name).ToList();
        var validatedOutcomes = buttons.Where(b => b.Returns && b.Validate).Select(b => b.Name).ToList();
        var unvalidatedOutcomes = buttons.Where(b => b.Returns && !b.Validate).Select(b => b.Name).ToList();
        var defaultOutcome = spec.DefaultOutcome ?? dataOutcomes.FirstOrDefault() ?? "";

        // ------------------------------------------------------------ controls
        var fieldCols = spec.FieldColumns ?? 4;
        int tab = 1;
        var fieldInfos = new List<object?>();
        var fields = new List<Field>();
        foreach (var f in spec.Fields)
        {
            if (!Identifier().IsMatch(f.Name ?? "")) throw new SpecException($"Field name '{f.Name}' must be a simple identifier");
            var type = f.Type ?? "text";
            var tname = type switch { "text" => TextBox, "textarea" => TextArea, _ => throw new SpecException($"Unsupported field type '{type}' (text|textarea)") };
            var ci = NewtonsoftRefs.Copy(tpl[tname], shared);
            var c = ci.Obj("Child");
            var id = Ulid.New();
            ci["ComponentId"] = id; c["ComponentId"] = id;
            c["DataName"] = f.Name; c["ComponentName"] = f.Name; c["VariableName"] = $"{f.Name} required";
            var reqList = f.Required ? validatedOutcomes : new List<string>();
            var optList = f.Required ? unvalidatedOutcomes : dataOutcomes;
            c["requiredOnOutputs"] = StringArrayOrNull(reqList);
            c["optionalOnOutputs"] = StringArrayOrNull(optList);
            c.Obj("AttachedLabelProvider")["Label"] = f.Label ?? f.Name;
            c["FlexColumns"] = f.Columns ?? fieldCols;
            if (c.ContainsKey("Text")) c["Text"] = "";
            c["TabOrder"] = tab++;
            fieldInfos.Add(ci);
            fields.Add(new Field(f.Name!, f.Required, f.Input, type));
        }
        var buttonInfos = new List<object?>();
        foreach (var b in buttons)
        {
            var ci = NewtonsoftRefs.Copy(b.Style == "primary" ? primaryTpl : secondaryTpl, shared);
            var c = ci.Obj("Child");
            var id = Ulid.New();
            ci["ComponentId"] = id; c["ComponentId"] = id;
            c["Text"] = b.Text; c["DisplayText"] = b.Text; c["OutcomePathName"] = b.Name; c["ComponentName"] = $"{b.Text} [Button]";
            c["NeedsConfirm"] = b.Confirm is { Length: > 0 };
            c["ConfirmationMessage"] = b.Confirm ?? "";
            c["TabOrder"] = tab++;
            buttonInfos.Add(ci);
        }
        fieldsLayout!["ChildrenInfo"] = fieldInfos;
        buttonsLayout!["ChildrenInfo"] = buttonInfos;
        // Layouts get fresh IDs too: they're per-form component IDs.
        foreach (var ci in root.Objects("ChildrenInfo")) { var id = Ulid.New(); ci["ComponentId"] = id; ci.Obj("Child")["ComponentId"] = id; }
        root["ComponentId"] = Ulid.New();

        // ------------------------------------------------------------ form-level settings
        var formId = string.IsNullOrEmpty(spec.Id) ? Ulid.New() : spec.Id;
        surface["FormTitle"] = spec.Title ?? spec.Name;
        surface["RegistrationId"] = formId;
        surface["DefaultOutcome"] = defaultOutcome;
        var surfaceJson = JsonTree.Write(NewtonsoftRefs.ToNewtonsoft(surface));

        // ------------------------------------------------------------ registration
        var folderId = spec.Folder?.Id is { Length: > 0 } fid ? fid : doc.Get("ParentFolderId") ?? "";
        var folderPath = spec.Folder?.Path is { Length: > 0 } fp ? fp : doc.Get("ParentFolderPath") ?? "";
        var now = _clock();
        var ticks = now.UtcDateTime.Ticks.ToString();
        var reg = new JObj();
        foreach (var (k, v) in tplReg) reg[k] = v;
        reg["jsonConfigDataId"] = formId; reg["componentRegistrationId"] = formId;
        reg["jsonConfigData"] = surfaceJson;
        reg["entityName"] = spec.Name; reg["entityFolderID"] = folderId;
        reg["historyFolderID"] = Ulid.New();
        reg["createdOnDate"] = ticks; reg["modifiedDate"] = ticks;
        var inputs = fields.Where(f => f.Input).ToList();
        if (inputs.Count > 0) { reg["anchorDataName"] = inputs[0].Name; reg["anchorDataType"] = "System.String"; reg["anchorDataIsList"] = "f"; }
        else foreach (var p in new[] { "anchorDataName", "anchorDataType", "anchorDataIsList" }) reg.Remove(p);

        var typeSuffix = (tplReg.Str("_TYPENAME") ?? "").Split(',', 2) is { Length: 2 } parts ? parts[1] : throw new SpecException("Template registration has no _TYPENAME");
        var declType = $"DecisionsFramework.ServiceLayer.Services.ConfigurationStorage.DataDeclaration,{typeSuffix}";
        var scenType = $"DecisionsFramework.ServiceLayer.Services.ConfigurationStorage.OutputScenario,{typeSuffix}";

        var output = new JObj { ["0"] = store["0"] };
        int next = 1;
        int Add(JObj v) { var id = next++; output[id.ToString()] = new JObj { ["V"] = v, ["Id"] = id }; return id; }
        int AddDecl(string name, bool required) => Add(new JObj
        {
            ["_TYPENAME"] = declType, ["dataDeclarationId"] = Ulid.New(), ["dataType"] = "System.String", ["index"] = "0",
            ["isEditCopy"] = "f", ["isList"] = "f", ["isRequired"] = required ? "t" : "f", ["name"] = name,
        });
        var regId = Add(reg);
        store.Obj("0").Obj("V")["topObject"] = regId;
        var inIds = inputs.Select(f => AddDecl(f.Name, f.Required)).ToList();
        var scenIds = new List<int>();
        foreach (var b in buttons)
        {
            // Studio declares text-area outputs as not required even when the control is required on the outcome.
            var declIds = b.Returns ? fields.Select(f => AddDecl(f.Name, f.Required && f.Type == "text" && b.Validate)).ToList() : new List<int>();
            scenIds.Add(Add(new JObj
            {
                ["_TYPENAME"] = scenType, ["dataOutputs"] = KeyList(declIds), ["isEditCopy"] = "f", ["name"] = b.Name, ["outputScenarioId"] = Ulid.New(),
            }));
        }
        reg["inputs"] = KeyList(inIds);
        reg["outputs"] = scenIds.Count > 0 ? string.Join(",", scenIds) : "";
        var data = JsonStorage.Write(JsonTree.Write(output));

        // ------------------------------------------------------------ export wrapper
        doc.Set("Name", spec.Name); doc.Set("Id", formId);
        doc.Set("ParentFolderId", folderId); doc.Set("ParentFolderPath", folderPath);
        if (spec.Project is { } p2) { doc.Set("ProjectId", p2.Id ?? ""); doc.Set("ProjectName", p2.Name ?? ""); }
        var stamp = now.ToString("yyyy-MM-ddTHH:mm:ss.fffffffzzz");
        doc.Set("ExportedOn", stamp); doc.Set("ModifiedOn", stamp);
        doc.Data = data;

        return new GeneratedForm(doc, formId, fields.Count, buttons.Count, inputs.Count, folderPath);
    }

    private static string ShortType(string? type) => (type ?? "").Split(',')[0].Split('.')[^1];

    /// <summary>Studio stores these as string[] (null when empty), never as comma-separated strings.</summary>
    private static List<object?>? StringArrayOrNull(List<string> values) => values.Count > 0 ? values.Cast<object?>().ToList() : null;

    private static string KeyList(List<int> ids) => ids.Count > 0 ? string.Join(",", ids) : ",";

    private sealed record Outcome(string Text, string Name, bool Returns, string? Confirm, string Style, bool Validate);
    private sealed record Field(string Name, bool Required, bool Input, string Type);
}
