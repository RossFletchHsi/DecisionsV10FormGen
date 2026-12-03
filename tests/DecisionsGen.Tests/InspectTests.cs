using DecisionsGen.Core.Export;
using DecisionsGen.Core.Inspect;

namespace DecisionsGen.Tests;

public class InspectTests
{
    [Fact]
    public void Compare_SameFile_HasNoDifferences()
    {
        var path = TestRepo.Path("templates", "TestFlowA.decObj");
        var r = ExportComparer.Compare(path, path);
        Assert.Empty(r.Differences);
        Assert.False(r.Truncated);
    }

    [Fact]
    public void Compare_ReportsRealDifferences_AndTruncates()
    {
        var a = TestRepo.Path("templates", "ApprovalForm.decObj");
        var b = TestRepo.Path("examples", "LeaveRequestForm.decObj");
        Assert.Contains(ExportComparer.Compare(a, b, max: 1000).Differences, d => d.StartsWith("xml.Name"));
        var r = ExportComparer.Compare(a, b, max: 3);
        Assert.Equal(3, r.Differences.Count);
        Assert.True(r.Truncated);
    }

    [Fact]
    public void FormTree_ShowsLayoutsFieldsAndButtons()
    {
        var lines = FormTree.FromFile(TestRepo.Path("examples", "LeaveRequestForm.decObj"));
        Assert.Contains(lines, l => l.Contains("SilverTextBox") && l.Contains("DataName=EmployeeName"));
        Assert.Contains(lines, l => l.Contains("SilverButton") && l.Contains("OutcomePathName=SaveDraft"));
        Assert.Contains(lines, l => l.Contains("ChildType=SilverTextArea"));
    }

    [Fact]
    public void Tree_OnAFlow_ShowsStepsAndConnections()
    {
        var lines = FormTree.FromFile(TestRepo.Path("templates", "TestFlowA.decObj"));
        Assert.Equal("Flow 'TestFlowA'", lines[0]);
        Assert.Contains(lines, l => l.Contains("[CreateDataStep] Create Data - FirstName") && l.Contains("FirstName = \"Rosssss\""));
        Assert.Contains("    StartStep --done--> Create Data - FirstName", lines);
        Assert.Contains("    Create Data - FirstName --Done--> EndStep", lines);
    }

    [Fact]
    public void Expand_Form_WritesStoreAndSurface()
    {
        var dir = TestRepo.TempDir();
        DecObjExpander.Expand(TestRepo.Path("examples", "LeaveRequestForm.decObj"), dir);
        Assert.True(File.Exists(Path.Combine(dir, "root", "JsonStorage.json")));
        Assert.Contains("SilverTextBox", File.ReadAllText(Path.Combine(dir, "surface.json")));
        // surface.json is readable by the tree command
        Assert.Contains(FormTree.FromFile(Path.Combine(dir, "surface.json")), l => l.Contains("DataName=Reason"));
    }

    [Fact]
    public void Expand_DataStructure_WritesMemberStores_AndFlowWritesPreviews()
    {
        var ds = TestRepo.TempDir();
        DecObjExpander.Expand(TestRepo.Path("templates", "SimpleDataStructure.decObj"), ds);
        Assert.Contains("\"relationshipName\": \"HireDate\"", File.ReadAllText(Path.Combine(ds, "root", "3.store", "JsonStorage.json")));
        Assert.False(File.Exists(Path.Combine(ds, "surface.json")));

        var flow = TestRepo.TempDir();
        DecObjExpander.Expand(TestRepo.Path("templates", "TestFlowA.decObj"), flow);
        Assert.True(File.Exists(Path.Combine(flow, "root", "2.png")));
        Assert.True(File.Exists(Path.Combine(flow, "surface.json")));
    }

    [Fact]
    public void ProjectFileName_MatchesStudioNaming()
    {
        var f = DecObjFile.Load(TestRepo.Path("templates", "TestFlowA.decObj"));
        Assert.Equal("ElementRegistration__[01M8WNPETCR8DKZF1SYQ1M6BMQ]__TestFlowA.decObj", ElementExport.ProjectFileName(f));
    }
}
