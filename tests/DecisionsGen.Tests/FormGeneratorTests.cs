using DecisionsGen.Core;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Forms;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Tests;

public class FormGeneratorTests
{
    private static readonly string Template = TestRepo.Path("templates", "ApprovalForm.decObj");

    private static GeneratedForm Generate(string specJson) => new FormGenerator(TestRepo.Clock).Generate(FormSpec.Parse(specJson), Template);

    private static GeneratedForm GenerateExample() =>
        new FormGenerator(TestRepo.Clock).Generate(FormSpec.Load(TestRepo.Path("examples", "leave-request.json")), Template);

    /// <summary>All controls in the generated surface, keyed by ComponentName.</summary>
    private static Dictionary<string, JObj> Controls(DecObjFile doc) =>
        TestRepo.Surface(doc).Obj("RootContainer").Objects("ChildrenInfo")
            .SelectMany(l => l.Obj("Child").Objects("ChildrenInfo")).Select(ci => ci.Obj("Child"))
            .ToDictionary(c => c.Str("ComponentName")!);

    /// <summary>"name/req" for each declaration of each outcome.</summary>
    private static Dictionary<string, string> Outcomes(DecObjFile doc)
    {
        var x = ElementExport.From(doc);
        return x.Entries(x.Registration.Str("outputs")).ToDictionary(
            s => s.Str("name")!,
            s => string.Join(" ", x.Entries(s.Str("dataOutputs")).Select(d => $"{d.Str("name")}/{d.Str("isRequired")}")));
    }

    [Fact]
    public void RegeneratingTheExample_MatchesTheCommittedOutput()
    {
        var diffs = TestRepo.MeaningfulDiffs(DecObjFile.Load(TestRepo.Path("examples", "LeaveRequestForm.decObj")), GenerateExample().Document);
        Assert.Empty(diffs);
    }

    [Fact]
    public void Output_IsAnImportableV10Export()
    {
        var doc = DecObjFile.Parse(GenerateExample().Document.ToString());
        Assert.Equal("Leave Request Form", doc.Name);
        Assert.Equal("01M8WBE9GPKJNC4E1MZW5FTTF8", doc.Id);
        Assert.StartsWith("10.", doc.PlatformVersion);
        Assert.Equal(doc.Data.Length.ToString(), doc.Get("Size"));
        Assert.Equal("2026-12-02T12:00:00.0000000-07:00", doc.Get("ExportedOn"));
    }

    [Fact]
    public void EveryControlAndLayout_GetsAFreshId()
    {
        var template = TestRepo.Surface(DecObjFile.Load(Template));
        var generated = TestRepo.Surface(GenerateExample().Document);
        static IEnumerable<string> Ids(JObj surface) => surface.Obj("RootContainer").Objects("ChildrenInfo")
            .SelectMany(l => l.Obj("Child").Objects("ChildrenInfo").Select(c => c.Str("ComponentId")!).Append(l.Str("ComponentId")!))
            .Append(surface.Obj("RootContainer").Str("ComponentId")!);
        var ids = Ids(generated).ToList();
        Assert.All(ids, id => Assert.True(Ulid.IsValid(id)));
        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.Empty(ids.Intersect(Ids(template)));
    }

    [Fact]
    public void RequiredAndOptionalOutcomes_FollowButtonSettings()
    {
        var c = Controls(GenerateExample().Document);
        // Required field: required on Submit (validates), optional on SaveDraft (validate:false). Cancel returns no data.
        Assert.Equal(new object?[] { "Submit" }, c["EmployeeName"].Arr("requiredOnOutputs"));
        Assert.Equal(new object?[] { "SaveDraft" }, c["EmployeeName"].Arr("optionalOnOutputs"));
        // Optional field: optional on every outcome that returns data; requiredOnOutputs is null, not empty.
        Assert.Null(c["Notes"]["requiredOnOutputs"]);
        Assert.Equal(new object?[] { "SaveDraft", "Submit" }, c["Notes"].Arr("optionalOnOutputs"));
    }

    [Fact]
    public void Declarations_ReproduceStudio_TextAreasNeverRequired()
    {
        var o = Outcomes(GenerateExample().Document);
        Assert.Equal("", o["Cancel"]);
        Assert.Equal("EmployeeName/f StartDate/f EndDate/f Reason/f Notes/f", o["SaveDraft"]);
        Assert.Equal("EmployeeName/t StartDate/t EndDate/t Reason/f Notes/f", o["Submit"]);
    }

    [Fact]
    public void Buttons_GetStyleOutcomeAndConfirmation()
    {
        var c = Controls(GenerateExample().Document);
        Assert.Equal("SaveDraft", c["Save Draft [Button]"].Str("OutcomePathName"));
        Assert.Contains("outline", c["Cancel [Button]"].Str("CssClass") ?? "");
        Assert.DoesNotContain("outline", c["Submit [Button]"].Str("CssClass") ?? "");
        Assert.Equal(true, c["Submit [Button]"]["NeedsConfirm"]);
        Assert.Equal("Submit this leave request for approval?", c["Submit [Button]"].Str("ConfirmationMessage"));
    }

    [Fact]
    public void SingleRequiredOutcome_IsStillAnArray()
    {
        // The PowerShell version had to work around a one-item array collapsing to a string.
        var r = Generate("""{"name":"F","fields":[{"name":"A","required":true}],"buttons":[{"text":"OK"}]}""");
        Assert.Equal(new object?[] { "OK" }, Controls(r.Document)["A"].Arr("requiredOnOutputs"));
    }

    [Fact]
    public void InputFields_BecomeInputs_AndSetTheAnchor()
    {
        var r = Generate("""{"name":"F","fields":[{"name":"A"},{"name":"B","input":true,"required":true}],"buttons":[{"text":"OK"}]}""");
        var x = ElementExport.From(r.Document);
        Assert.Equal(1, r.Inputs);
        Assert.Equal("B/t", string.Join(" ", x.Entries(x.Registration.Str("inputs")).Select(d => $"{d.Str("name")}/{d.Str("isRequired")}")));
        Assert.Equal("B", x.Registration.Str("anchorDataName"));
    }

    [Fact]
    public void WithoutInputs_TheAnchorIsRemoved_AndInputsIsEmptyList()
    {
        var x = ElementExport.From(GenerateExample().Document);
        Assert.False(x.Registration.ContainsKey("anchorDataName"));
        Assert.Equal(",", x.Registration.Str("inputs"));
    }

    [Fact]
    public void SpecId_IsReused_OtherwiseANewUlid()
    {
        Assert.Equal("01M8WBE9GPKJNC4E1MZW5FTTF8", GenerateExample().FormId);
        var r = Generate("""{"name":"F","fields":[{"name":"A"}],"buttons":[{"text":"OK"}]}""");
        Assert.True(Ulid.IsValid(r.FormId));
        Assert.Equal(r.FormId, r.Document.Id);
        Assert.Equal(r.FormId, TestRepo.Surface(r.Document).Str("RegistrationId"));
    }

    [Fact]
    public void FolderAndProject_OverrideTheTemplates()
    {
        var r = Generate("""{"name":"F","folder":{"id":"FOLDER1","path":"Projects/P/Forms"},"project":{"id":"PROJ1","name":"P"},"fields":[{"name":"A"}],"buttons":[{"text":"OK"}]}""");
        Assert.Equal("FOLDER1", r.Document.Get("ParentFolderId"));
        Assert.Equal("Projects/P/Forms", r.Document.Get("ParentFolderPath"));
        Assert.Equal("PROJ1", r.Document.Get("ProjectId"));
        Assert.Equal("FOLDER1", ElementExport.From(r.Document).Registration.Str("entityFolderID"));
    }

    [Fact]
    public void FieldWidthAndLabel_DefaultSensibly()
    {
        var c = Controls(Generate("""{"name":"F","fieldColumns":6,"fields":[{"name":"A"},{"name":"B","label":"Bee","columns":12}],"buttons":[{"text":"OK"}]}""").Document);
        Assert.Equal("6", c["A"].Str("FlexColumns"));
        Assert.Equal("A", c["A"].Obj("AttachedLabelProvider").Str("Label"));
        Assert.Equal("12", c["B"].Str("FlexColumns"));
        Assert.Equal("Bee", c["B"].Obj("AttachedLabelProvider").Str("Label"));
    }

    [Theory]
    [InlineData("""{"fields":[],"buttons":[]}""", "Spec is missing 'name'")]
    [InlineData("""{"name":"F","buttons":[]}""", "Spec is missing 'fields'")]
    [InlineData("""{"name":"F","fields":[{"name":"1bad"}],"buttons":[]}""", "must be a simple identifier")]
    [InlineData("""{"name":"F","fields":[{"name":"A","type":"dropdown"}],"buttons":[]}""", "Unsupported field type 'dropdown'")]
    [InlineData("""{"name":"F","fields":[],"buttons":[{"text":"X","style":"fancy"}]}""", "style must be primary or secondary")]
    public void InvalidSpecs_FailWithAClearMessage(string spec, string message)
    {
        var e = Assert.Throws<SpecException>(() => Generate(spec));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void NonV10Template_IsRejected()
    {
        var t = DecObjFile.Load(Template);
        t.Set("PlatformVersion", "8.9.0.1");
        var e = Assert.Throws<SpecException>(() => new FormGenerator().Generate(FormSpec.Parse("""{"name":"F","fields":[],"buttons":[]}"""), t));
        Assert.Contains("v10", e.Message);
    }
}
