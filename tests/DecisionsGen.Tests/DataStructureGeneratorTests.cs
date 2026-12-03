using DecisionsGen.Core;
using DecisionsGen.Core.DataStructures;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Tests;

public class DataStructureGeneratorTests
{
    private static readonly string SimpleTemplate = TestRepo.Path("templates", "SimpleDataStructure.decObj");
    private static readonly string CaseTemplate = TestRepo.Path("templates", "CaseDataStructure");

    private static GeneratedDataStructure Generate(string specJson, string template) =>
        new DataStructureGenerator(TestRepo.Clock).Generate(DataStructureSpec.Parse(specJson), template);

    private static GeneratedDataStructure GenerateExample(string spec, string template) =>
        new DataStructureGenerator(TestRepo.Clock).Generate(DataStructureSpec.Load(TestRepo.Path("examples", spec)), template);

    private static List<JObj> Members(DecObjFile doc)
    {
        var x = ElementExport.From(doc);
        var count = int.Parse(x.Registration.Str("children_Count")!);
        return Enumerable.Range(1, count).Select(i => x.ChildObject(((JObj)x.Registration[$"children_{i}"]!).Str("BinaryStoredObjectId")!)).ToList();
    }

    private static DecObjFile ByType(GeneratedDataStructure r, string typeSuffix, int index = 0) =>
        r.Files.Select(f => f.Document).Where(d => d.Get("TypeName")!.EndsWith(typeSuffix)).ElementAt(index);

    // ------------------------------------------------------------ simple

    [Fact]
    public void RegeneratingTheSimpleExample_MatchesTheStudioExport()
    {
        var r = GenerateExample("database-structure-test-a.json", SimpleTemplate);
        Assert.Empty(TestRepo.MeaningfulDiffs(DecObjFile.Load(SimpleTemplate), r.Files.Single().Document));
    }

    [Fact]
    public void Simple_IdNameAndTypeNames_UseTheNamespace()
    {
        var r = Generate("""{"name":"Employee","namespace":"HR","fields":[{"name":"FirstName"}]}""", SimpleTemplate);
        var doc = r.Files.Single().Document;
        var root = ElementExport.From(doc).Registration;
        Assert.Equal("HR.Employee", r.FullName);
        Assert.Equal("HR.Employee", doc.Id);
        Assert.Equal("Employee   [HR]", doc.Name);
        Assert.Equal("HR_Employee", root.Str("tableNameOverride"));
        Assert.Equal("HR", root.Str("dataTypeNameSpace"));
        Assert.Equal("SimpleDataStructure__[HREmployee]__EmployeeHR.decObj", r.Files.Single().FileName);
    }

    [Fact]
    public void Namespace_DefaultsToTheTemplates()
    {
        var r = Generate("""{"name":"Thing","fields":[{"name":"A"}]}""", SimpleTemplate);
        Assert.Equal("RFdevDecisionslocaldevtesting.Thing", r.FullName);
    }

    [Fact]
    public void Members_AreNestedStoresInOrder_WithTypesAndFlags()
    {
        var r = Generate("""
            {"name":"T","fields":[
              {"name":"Name"},
              {"name":"Count","type":"int"},
              {"name":"Amount","type":"decimal","required":true},
              {"name":"Tags","type":"string","isList":true},
              {"name":"Ref","type":"System.Guid"} ]}
            """, SimpleTemplate);
        var doc = r.Files.Single().Document;
        Assert.Equal(new[] { "1", "2", "3", "4", "5" }, ElementExport.From(doc).Children.Select(c => c.Name));
        var m = Members(doc);
        Assert.Equal(new[] { "Name", "Count", "Amount", "Tags", "Ref" }, m.Select(x => x.Str("relationshipName")));
        Assert.Equal(new[] { "System.String", "System.Int32", "System.Decimal", "System.String", "System.Guid" }, m.Select(x => x.Str("relatedToDataType")));
        Assert.Equal("t", m[2].Str("required"));
        Assert.Equal("t", m[3].Str("isList"));
        Assert.All(m, x => Assert.Equal("RFdevDecisionslocaldevtesting.T", x.Str("dataStructureName")));
        Assert.All(m, x => Assert.True(Ulid.IsValid(x.Str("id"))));
        Assert.Equal(m.Count, m.Select(x => x.Str("id")).Distinct().Count());
    }

    [Fact]
    public void FolderOverride_MovesTheStructure()
    {
        var r = Generate("""{"name":"T","folder":{"id":"F1","path":"Projects/P/Data"},"fields":[{"name":"A"}]}""", SimpleTemplate);
        var doc = r.Files.Single().Document;
        Assert.Equal("F1", doc.Get("ParentFolderId"));
        Assert.Equal("F1", ElementExport.From(doc).Registration.Str("entityFolderID"));
    }

    [Theory]
    [InlineData("""{"name":"T","fields":[]}""", "at least one field")]
    [InlineData("""{"name":"T","fields":[{"name":"A"},{"name":"a"}]}""", "appears more than once")]
    [InlineData("""{"name":"T","fields":[{"name":"A","type":"money"}]}""", "unsupported type 'money'")]
    [InlineData("""{"name":"My Type","fields":[{"name":"A"}]}""", "must be a simple identifier")]
    [InlineData("""{"name":"T","namespace":"a.b","fields":[{"name":"A"}]}""", "Namespace 'a.b'")]
    [InlineData("""{"name":"T","fields":[{"name":"A"}],"case":{}}""", "need a case data structure template")]
    [InlineData("""{"name":"T"}""", "Spec is missing 'fields'")]
    public void InvalidSimpleSpecs_FailWithAClearMessage(string spec, string message)
    {
        var e = Assert.Throws<SpecException>(() => Generate(spec, SimpleTemplate));
        Assert.Contains(message, e.Message);
    }

    [Fact]
    public void CaseStructureFile_AsTemplate_AsksForTheFolder()
    {
        var e = Assert.Throws<SpecException>(() => Generate("""{"name":"T","fields":[{"name":"A"}]}""", Path.Combine(CaseTemplate, "CaseDataStructure.decObj")));
        Assert.Contains("must be a folder", e.Message);
    }

    // ------------------------------------------------------------ case

    [Fact]
    public void RegeneratingTheCaseExample_MatchesEveryStudioExport()
    {
        var r = GenerateExample("case-entity-test-a.json", CaseTemplate);
        Assert.Equal(4, r.Files.Count);
        Assert.Empty(TestRepo.MeaningfulDiffs(DecObjFile.Load(Path.Combine(CaseTemplate, "CaseDataStructure.decObj")), ByType(r, "CaseDataStructure")));
        Assert.Empty(TestRepo.MeaningfulDiffs(DecObjFile.Load(Path.Combine(CaseTemplate, "EntityConfigurationFolder.decObj")), ByType(r, ".Folder")));
        Assert.Empty(TestRepo.MeaningfulDiffs(DecObjFile.Load(Path.Combine(CaseTemplate, "State1Started.decObj")), ByType(r, "ExpectedFolderState", 0)));
        Assert.Empty(TestRepo.MeaningfulDiffs(DecObjFile.Load(Path.Combine(CaseTemplate, "State2Completed.decObj")), ByType(r, "ExpectedFolderState", 1)));
    }

    [Fact]
    public void CaseBundle_IsLinkedTogetherByTheConfigurationFolder()
    {
        // The comparer masks IDs, so check the cross-file links explicitly.
        var r = Generate("""
            {"name":"Ticket","namespace":"Support","fields":[{"name":"Title"}],
             "case":{"prefix":"TK","prefixLength":5,"states":[{"name":"Open","start":true},{"name":"Working"},{"name":"Closed","closed":true}]}}
            """, CaseTemplate);
        Assert.Equal(5, r.Files.Count);
        var structure = ElementExport.From(ByType(r, "CaseDataStructure")).Registration;
        var folderDoc = ByType(r, ".Folder");
        var folder = ElementExport.From(folderDoc);
        var folderId = folderDoc.Id;

        Assert.True(Ulid.IsValid(folderId));
        Assert.Equal(folderId, structure.Str("extensionFolderId"));
        Assert.Equal(folderId, folder.Registration.Str("folderID"));
        Assert.Equal("TK", structure.Str("CasePrefix"));
        Assert.Equal("5", structure.Str("CasePrefixLength"));

        // Both copies of the folder extension name the new type and the folder.
        var inline = folder.Entry(folder.Registration.Str("ExtensionData")!)!;
        var nested = folder.ChildObject(folder.Children.Single().Name);
        foreach (var ext in new[] { inline, nested })
        {
            Assert.Equal("Support.Ticket", ext.Str("TypeName"));
            Assert.Equal(folderId, ext.Str("entityID"));
        }
        Assert.Equal(inline.Str("extensionID"), nested.Str("extensionID"));

        var configPath = folder.Registration.Str("fullPath")!;
        Assert.EndsWith("/Ticket Configuration", configPath);
        Assert.Equal(configPath.Split('/').Length.ToString(), folder.Registration.Str("nestingLevel"));

        var states = r.Files.Select(f => f.Document).Where(d => d.Get("TypeName")!.EndsWith("ExpectedFolderState")).ToList();
        Assert.Equal(new[] { "[1] Open", "[2] Working", "[3] Closed" }, states.Select(s => s.Name));
        foreach (var s in states)
        {
            Assert.Equal(folderId, s.Get("ParentFolderId"));
            Assert.Equal(configPath, s.Get("ParentFolderPath"));
            Assert.Equal(folderId, ElementExport.From(s).Registration.Str("entityFolderID"));
        }
        var v = states.Select(s => ElementExport.From(s).Registration).ToList();
        Assert.Equal(new[] { "t", "f", "f" }, v.Select(x => x.Str("startState")));
        Assert.Equal(new[] { "f", "f", "t" }, v.Select(x => x.Str("closedState")));
        Assert.Equal(new[] { "1", "2", "3" }, v.Select(x => x.Str("order")));
        Assert.Equal(v.Count, v.Select(x => x.Str("id")).Distinct().Count());
    }

    [Fact]
    public void CaseStates_DefaultToStartedAndCompleted()
    {
        var r = Generate("""{"name":"T","fields":[{"name":"A"}]}""", CaseTemplate);
        var states = r.Files.Select(f => f.Document).Where(d => d.Get("TypeName")!.EndsWith("ExpectedFolderState"));
        Assert.Equal(new[] { "[1] Started", "[2] Completed" }, states.Select(s => s.Name));
    }

    [Fact]
    public void CaseFiles_AreNamedLikeAProjectExport()
    {
        var r = GenerateExample("case-entity-test-a.json", CaseTemplate);
        Assert.Equal("CaseDataStructure__[RFdevDecisionslocaldevtestingCaseEntityTestA]__CaseEntityTestARFdevDecisionslo.decObj", r.Files[0].FileName);
        Assert.StartsWith("Folder__[", r.Files[1].FileName);
        Assert.EndsWith("]__CaseEntityTestAConfiguration.decObj", r.Files[1].FileName);
        Assert.EndsWith("]__1Started.decObj", r.Files[2].FileName);
    }

    [Fact]
    public void EmptyStateList_IsRejected()
    {
        var e = Assert.Throws<SpecException>(() => Generate("""{"name":"T","fields":[{"name":"A"}],"case":{"states":[]}}""", CaseTemplate));
        Assert.Contains("at least one state", e.Message);
    }
}
