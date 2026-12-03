using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Core.Flows;

public sealed record GeneratedFlow(GeneratedFile File, string FlowId, int Steps, string Outcome, string Folder);

/// <summary>
/// Generates a Decisions v10 flow from a <see cref="FlowSpec"/> by copying steps out of a Studio-exported template flow.
/// The template must hold a Start step, an End step and a Create Data step that sets one constant value.
/// <para>
/// Store layout: entry "0" is the ElementRegistration itself (no topObject pointer) with the flow definition in
/// jsonConfigData; "outputs" names one OutputScenario per End outcome; zip entries named by preview_image_data and
/// thumbnail_data are PNG previews. The flow definition is a Newtonsoft graph: "connections" hold the steps inline on
/// first visit, "steps" lists them again by $ref, and every step and wrapped step points back at the flow.
/// </para>
/// <para>
/// Generated flows keep the template's preview images until they are saved in Studio. The template's recycle bin is cleared.
/// </para>
/// </summary>
public sealed class FlowGenerator
{
    private const string StartStep = "StartStep", EndStep = "EndStep", CreateDataStep = "CreateDataStep";
    private const int StepSpacing = 250;

    private readonly Func<DateTimeOffset> _clock;

    public FlowGenerator(Func<DateTimeOffset>? clock = null) => _clock = clock ?? (() => DateTimeOffset.Now);

    public GeneratedFlow Generate(FlowSpec spec, string templatePath) => Generate(spec, DecObjFile.Load(templatePath));

    public GeneratedFlow Generate(FlowSpec spec, DecObjFile template)
    {
        Gen.RequireV10(template, "Flow");
        if (string.IsNullOrWhiteSpace(spec.Name)) throw new SpecException("Spec is missing 'name'");
        var slug = Gen.Slug(spec.Name);
        if (slug.Length == 0) throw new SpecException($"Flow name '{spec.Name}' needs at least one letter or digit");
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in spec.Steps)
        {
            if ((s.Type ?? "createData") != "createData") throw new SpecException($"Unsupported step type '{s.Type}' (only createData)");
            Gen.RequireIdentifier(s.Name, "Variable name");
            if (!seen.Add(s.Name)) throw new SpecException($"Variable '{s.Name}' is created more than once");
        }

        var now = _clock();
        var doc = template.Clone();
        var tx = ElementExport.From(doc);
        var reg = tx.Registration;
        if (reg.Str("className") != "DecisionsFramework.Design.Flow.Flow") throw new SpecException("Template is not a flow");
        var flow = JsonTree.ParseObject(tx.SurfaceJson ?? throw new SpecException("Template flow has no definition (jsonConfigData)"));
        NewtonsoftRefs.Resolve(flow);

        // ------------------------------------------------------------ locate template steps
        var steps = flow.Objects("steps").ToList();
        JObj Single(string kind) => steps.Where(s => Kind(s) == kind).ToList() is { Count: 1 } l ? l[0]
            : throw new SpecException($"Template flow must have exactly one {kind}");
        var start = Single(StartStep);
        var end = Single(EndStep);
        var dataTpl = Single(CreateDataStep);
        var connections = flow.Objects("connections").ToList();
        var toDataTpl = connections.FirstOrDefault(c => ReferenceEquals(c["ToStep"], dataTpl)) ?? throw new SpecException("Template flow has no connection into its Create Data step");
        var toEndTpl = connections.FirstOrDefault(c => ReferenceEquals(c["ToStep"], end)) ?? throw new SpecException("Template flow has no connection into its End step");
        if (dataTpl.Arr("outputMappings").Count != 1 || dataTpl.Arr("inputMappings").Count != 1)
            throw new SpecException("Template Create Data step must set exactly one value");

        // ------------------------------------------------------------ steps
        var shared = NewtonsoftRefs.NewSharedSet();
        shared.Add(flow);
        var outcome = spec.Outcome ?? end.Obj("wrappedStep").Str("outcomeName") ?? "Done";
        var baseX = Num(dataTpl, "x");
        var endOffset = Num(end, "x") - baseX;
        var created = new List<JObj>();
        for (int i = 0; i < spec.Steps.Count; i++)
        {
            var s = spec.Steps[i];
            var label = s.Label ?? Gen.Title(s.Name);
            var step = NewtonsoftRefs.Copy(dataTpl, shared);
            step["id"] = Ulid.New();
            step["name"] = $"Create Data - {s.Name}";
            step["x"] = baseX + i * StepSpacing;
            var output = (JObj)step.Arr("outputMappings")[0]!;
            output["DataName"] = s.Name; output["OutputDataName"] = s.Name;
            var described = output.Obj("linkedData");
            described["Name"] = s.Name; described["name"] = s.Name;
            described["DisplayName"] = label; described["displayName"] = label; described["Title"] = label;
            var input = (JObj)step.Arr("inputMappings")[0]!;
            input.Obj("JsonHolder")["Value"] = s.Value;
            input["InputDataName"] = s.Name;
            foreach (var diagram in step.Obj("wrappedStep").Obj("dataSurface").Objects("Diagrams"))
            {
                diagram["Id"] = Ulid.New();
                diagram["DataName"] = s.Name;
            }
            created.Add(step);
        }
        // Start and End keep their template shape; they get fresh IDs in the GUID form Studio gives them.
        start["id"] = Guid.NewGuid().ToString();
        end["id"] = Guid.NewGuid().ToString();
        end.Obj("wrappedStep")["outcomeName"] = outcome;
        end["x"] = baseX + Math.Max(created.Count - 1, 0) * StepSpacing + endOffset;

        // ------------------------------------------------------------ connections: Start → steps → End
        foreach (var s in created) shared.Add(s);
        shared.Add(start); shared.Add(end); shared.Add(dataTpl);
        var chain = new List<JObj> { start };
        chain.AddRange(created);
        chain.Add(end);
        var newConnections = new List<object?>();
        for (int i = 0; i + 1 < chain.Count; i++)
        {
            var (from, to) = (chain[i], chain[i + 1]);
            var c = NewtonsoftRefs.Copy(ReferenceEquals(to, end) ? toEndTpl : toDataTpl, shared);
            c["Id"] = Ulid.New();
            c["FromStep"] = from;
            c["ToStep"] = to;
            // Start's outcome is "done"; a Create Data step's is "Done".
            c["FromOutcomeName"] = ReferenceEquals(from, start) ? toDataTpl["FromOutcomeName"] : toEndTpl["FromOutcomeName"];
            newConnections.Add(c);
        }
        flow["connections"] = newConnections;
        var allSteps = new List<JObj> { start, end };
        allSteps.AddRange(created);
        flow["steps"] = allSteps.Cast<object?>().ToList();
        flow["recycledItems"] = new List<object?>();

        var flowId = string.IsNullOrEmpty(spec.Id) ? Ulid.New() : spec.Id;
        flow["id"] = flowId;
        flow["name"] = spec.Name;
        flow["elementSlug"] = slug;

        // ------------------------------------------------------------ registration
        var folder = Gen.Place(doc, spec.Folder, spec.Project);
        reg["jsonConfigDataId"] = flowId; reg["componentRegistrationId"] = flowId;
        reg["jsonConfigData"] = JsonTree.Write(NewtonsoftRefs.ToNewtonsoft(flow));
        reg["entityName"] = spec.Name;
        reg["entityDescription"] = spec.Description ?? "";
        reg["entityFolderID"] = folder.Id;
        reg["historyFolderID"] = Ulid.New();
        reg["createdOnDate"] = reg["modifiedDate"] = Gen.Ticks(now);
        reg["elementSlug"] = slug;
        reg["_generatedServiceMethod"] = "Run" + new string(spec.Name.Where(char.IsLetterOrDigit).ToArray());
        if (reg.Str("projectServiceUrl") is { } url && url.Split('/') is { Length: 4 } parts) // restapi/{project}/flows/{flow}
        {
            if (spec.Project?.Name is { Length: > 0 } projectName) parts[1] = Gen.Slug(projectName);
            parts[3] = slug;
            reg["projectServiceUrl"] = string.Join("/", parts);
        }
        var scenarios = tx.Entries(reg.Str("outputs")).ToList();
        if (scenarios.Count != 1) throw new SpecException("Template flow must have exactly one outcome");
        scenarios[0]["name"] = outcome;
        scenarios[0]["outputScenarioId"] = Ulid.New();

        doc.Data = JsonStorage.Write(JsonTree.Write(tx.Store), tx.Children);
        doc.Set("Name", spec.Name);
        doc.Set("Id", flowId);
        doc.Set("RelatedIds", string.Join(",", allSteps.Select(s => s.Str("id"))));
        Gen.Stamp(doc, now);
        return new GeneratedFlow(new GeneratedFile(doc), flowId, created.Count, outcome, folder.Path);
    }

    private static string Kind(JObj step) => (step.Obj("wrappedStep").Str("$type") ?? "").Split(',')[0].Split('.')[^1];

    private static int Num(JObj o, string key) => int.TryParse(o.Str(key), out var v) ? v : 0;
}
