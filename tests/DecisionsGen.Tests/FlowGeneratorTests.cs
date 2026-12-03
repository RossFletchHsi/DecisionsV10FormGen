using DecisionsGen.Core;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Flows;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Tests;

public class FlowGeneratorTests
{
    private static readonly string Template = TestRepo.Path("templates", "TestFlowA.decObj");

    private static GeneratedFlow Generate(string specJson) => new FlowGenerator(TestRepo.Clock).Generate(FlowSpec.Parse(specJson), Template);

    private const string ThreeSteps = """
        { "name": "Onboard Employee", "description": "Sets up a new hire", "outcome": "Finished",
          "steps": [
            { "name": "FirstName", "value": "Ada" },
            { "name": "LastName", "value": "Lovelace" },
            { "name": "EmployeeID", "label": "Employee Number", "value": "E-1001" } ] }
        """;

    private static string Kind(JObj step) => step.Obj("wrappedStep").Str("$type")!.Split('.')[^1];

    [Fact]
    public void RegeneratingTestFlowA_MatchesTheStudioExport()
    {
        var generated = new FlowGenerator(TestRepo.Clock).Generate(FlowSpec.Load(TestRepo.Path("examples", "test-flow-a.json")), Template);
        var diffs = TestRepo.MeaningfulDiffs(DecObjFile.Load(Template), generated.File.Document);
        // Only expected differences: the template's recycle bin is cleared, so the three objects after it number one lower.
        Assert.Equal(new[]
        {
            "surface.ignoredValidations.$id : '32' -> '31'",
            "surface.inputDataDesign.$id : '30' -> '29'",
            "surface.inputDataDesign.ignoredValidations.$id : '31' -> '30'",
            "surface.recycledItems : length 1 vs 0",
        }, diffs);
    }

    [Fact]
    public void Steps_AreChainedStartToEnd_WithTheRightOutcomes()
    {
        var flow = TestRepo.Surface(Generate(ThreeSteps).File.Document);
        var connections = flow.Objects("connections").ToList();
        Assert.Equal(4, connections.Count);
        string Name(object? s) => ((JObj)s!).Str("name") is { Length: > 0 } n ? n : Kind((JObj)s!);
        Assert.Equal(new[]
        {
            "StartStep --done--> Create Data - FirstName",
            "Create Data - FirstName --Done--> Create Data - LastName",
            "Create Data - LastName --Done--> Create Data - EmployeeID",
            "Create Data - EmployeeID --Done--> EndStep",
        }, connections.Select(c => $"{Name(c["FromStep"])} --{c.Str("FromOutcomeName")}--> {Name(c["ToStep"])}"));
        // The steps list holds the same instances the connections use.
        var steps = flow.Objects("steps").ToList();
        Assert.Equal(5, steps.Count);
        Assert.All(connections, c => Assert.Contains(steps, s => ReferenceEquals(s, c["ToStep"])));
    }

    [Fact]
    public void CreateDataSteps_SetTheirVariableAndValue()
    {
        var flow = TestRepo.Surface(Generate(ThreeSteps).File.Document);
        var step = flow.Objects("steps").Single(s => s.Str("name") == "Create Data - EmployeeID");
        var input = (JObj)step.Arr("inputMappings")[0]!;
        Assert.Equal("EmployeeID", input.Str("InputDataName"));
        Assert.Equal("E-1001", input.Obj("JsonHolder").Str("Value"));
        var output = (JObj)step.Arr("outputMappings")[0]!;
        Assert.Equal("EmployeeID", output.Str("OutputDataName"));
        Assert.Equal("Employee Number", output.Obj("linkedData").Str("DisplayName"));
        var diagram = step.Obj("wrappedStep").Obj("dataSurface").Objects("Diagrams").Single();
        Assert.Equal("EmployeeID", diagram.Str("DataName"));
        // The diagram shares the step's input mapping and data description, as in Studio's graph.
        Assert.Same(input, diagram["inputMapping"]);
        Assert.Same(output["linkedData"], diagram["dataDescription"]);
    }

    [Fact]
    public void Labels_DefaultToTheNameSplitIntoWords()
    {
        var flow = TestRepo.Surface(Generate(ThreeSteps).File.Document);
        var step = flow.Objects("steps").Single(s => s.Str("name") == "Create Data - FirstName");
        Assert.Equal("First Name", ((JObj)step.Arr("outputMappings")[0]!).Obj("linkedData").Str("Title"));
    }

    [Fact]
    public void EveryStep_PointsBackAtTheFlow_AndItsWrappedStepAtItself()
    {
        var flow = TestRepo.Surface(Generate(ThreeSteps).File.Document);
        foreach (var s in flow.Objects("steps"))
        {
            Assert.Same(flow, s["flow"]);
            Assert.Same(flow, s.Obj("wrappedStep")["Flow"]);
            Assert.Same(s, s.Obj("wrappedStep")["FlowStep"]);
        }
    }

    [Fact]
    public void StepIdsAndLayout_AreFreshAndLeftToRight()
    {
        var r = Generate(ThreeSteps);
        var flow = TestRepo.Surface(r.File.Document);
        var steps = flow.Objects("steps").ToList();
        var ids = steps.Select(s => s.Str("id")!).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Equal(string.Join(",", ids), r.File.Document.Get("RelatedIds"));
        var templateIds = TestRepo.Surface(DecObjFile.Load(Template)).Objects("steps").Select(s => s.Str("id"));
        Assert.Empty(ids.Intersect(templateIds));
        var xs = flow.Objects("connections").Select(c => int.Parse(((JObj)c["ToStep"]!).Str("x")!)).ToList();
        Assert.Equal(xs.OrderBy(x => x), xs);
    }

    [Fact]
    public void Outcome_RenamesTheEndStepAndTheRegisteredOutcome()
    {
        var r = Generate(ThreeSteps);
        var end = TestRepo.Surface(r.File.Document).Objects("steps").Single(s => Kind(s) == "EndStep");
        Assert.Equal("Finished", end.Obj("wrappedStep").Str("outcomeName"));
        var x = ElementExport.From(r.File.Document);
        Assert.Equal("Finished", x.Entries(x.Registration.Str("outputs")).Single().Str("name"));
    }

    [Fact]
    public void Registration_NameSlugAndServiceUrl_FollowTheFlowName()
    {
        var r = Generate(ThreeSteps);
        var reg = ElementExport.From(r.File.Document).Registration;
        Assert.Equal("Onboard Employee", reg.Str("entityName"));
        Assert.Equal("Sets up a new hire", reg.Str("entityDescription"));
        Assert.Equal("onboardemployee", reg.Str("elementSlug"));
        Assert.Equal("RunOnboardEmployee", reg.Str("_generatedServiceMethod"));
        Assert.Equal("restapi/rfdevdecisionslocaldevtesting/flows/onboardemployee", reg.Str("projectServiceUrl"));
        Assert.True(Ulid.IsValid(r.FlowId));
        Assert.Equal(r.FlowId, reg.Str("jsonConfigDataId"));
        Assert.Equal(r.FlowId, TestRepo.Surface(r.File.Document).Str("id"));
    }

    [Fact]
    public void ProjectOverride_ChangesTheServiceUrl()
    {
        var r = Generate("""{"name":"F","project":{"id":"P1","name":"My Project"},"steps":[]}""");
        Assert.Equal("restapi/myproject/flows/f", ElementExport.From(r.File.Document).Registration.Str("projectServiceUrl"));
        Assert.Equal("P1", r.File.Document.Get("ProjectId"));
    }

    [Fact]
    public void NoSteps_ConnectsStartStraightToEnd()
    {
        var flow = TestRepo.Surface(Generate("""{"name":"Empty","steps":[]}""").File.Document);
        var c = flow.Objects("connections").Single();
        Assert.Equal("StartStep", Kind((JObj)c["FromStep"]!));
        Assert.Equal("EndStep", Kind((JObj)c["ToStep"]!));
        Assert.Equal("done", c.Str("FromOutcomeName"));
    }

    [Fact]
    public void RecycleBin_IsCleared_AndPreviewImagesAreKept()
    {
        var r = Generate(ThreeSteps);
        Assert.Empty(TestRepo.Surface(r.File.Document).Arr("recycledItems"));
        Assert.Equal(new[] { "2", "3" }, ElementExport.From(r.File.Document).Children.Select(c => c.Name));
    }

    [Theory]
    [InlineData("""{"name":"F","steps":[{"name":"bad name","value":"x"}]}""", "must be a simple identifier")]
    [InlineData("""{"name":"F","steps":[{"name":"A","value":"x"},{"name":"a","value":"y"}]}""", "created more than once")]
    [InlineData("""{"name":"F","steps":[{"type":"subflow","name":"A"}]}""", "Unsupported step type 'subflow'")]
    [InlineData("""{"name":"   ","steps":[]}""", "Spec is missing 'name'")]
    [InlineData("""{"name":"F"}""", "Spec is missing 'steps'")]
    public void InvalidSpecs_FailWithAClearMessage(string spec, string message)
    {
        var e = Assert.Throws<SpecException>(() => Generate(spec));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void NonFlowTemplate_IsRejected()
    {
        var e = Assert.Throws<SpecException>(() => new FlowGenerator().Generate(FlowSpec.Parse("""{"name":"F","steps":[]}"""), TestRepo.Path("templates", "ApprovalForm.decObj")));
        Assert.Contains("not a flow", e.Message);
    }
}
