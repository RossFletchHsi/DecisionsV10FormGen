using DecisionsGen.Core;
using DecisionsGen.Core.Export;
using DecisionsGen.Core.Json;

namespace DecisionsGen.Tests;

public class JsonTreeTests
{
    [Fact]
    public void RoundTrip_KeepsKeyOrderNumbersAndCaseVariantKeys()
    {
        // Decisions documents use keys that differ only by case, and large integer tick values.
        const string json = """{"b":1,"a":1.50,"StorageOption":"x","storageOption":"x","n":638646887203773962,"l":[true,null,"s"],"o":{}}""";
        Assert.Equal(json, JsonTree.Write(JsonTree.Parse(json)));
    }

    [Fact]
    public void SettingExistingKey_KeepsPosition_NewKeyAppends()
    {
        var o = new JObj { ["a"] = 1, ["b"] = 2 };
        o["a"] = 3;
        o["c"] = 4;
        Assert.Equal(new[] { "a", "b", "c" }, o.Keys);
        Assert.True(o.Remove("b"));
        o["b"] = 5;
        Assert.Equal(new[] { "a", "c", "b" }, o.Keys);
    }

    [Fact]
    public void AsText_MatchesDecisionsScalars()
    {
        Assert.Equal("True", JsonTree.AsText(true));
        Assert.Equal("1.0", JsonTree.AsText(new JsonNumber("1.0")));
        Assert.Null(JsonTree.AsText(null));
    }
}

public class NewtonsoftRefsTests
{
    [Fact]
    public void Resolve_ReplacesRefStubsWithTheSameInstance()
    {
        var root = JsonTree.ParseObject("""{"$id":"1","font":{"$id":"2","size":12},"a":{"$id":"3","font":{"$ref":"2"}},"list":[{"$ref":"2"}]}""");
        NewtonsoftRefs.Resolve(root);
        Assert.Same(root["font"], root.Obj("a")["font"]);
        Assert.Same(root["font"], root.Arr("list")[0]);
    }

    [Fact]
    public void ToNewtonsoft_RenumbersInSerializationOrder_AndWritesRefsForRepeats()
    {
        var shared = new JObj { ["$id"] = "x", ["$type"] = "Font", ["size"] = 12 };
        var root = new JObj { ["$id"] = "?", ["first"] = new JObj { ["$id"] = "?", ["font"] = shared }, ["second"] = shared };
        var json = JsonTree.Write(NewtonsoftRefs.ToNewtonsoft(root));
        Assert.Equal("""{"$id":"1","first":{"$id":"2","font":{"$id":"3","$type":"Font","size":12}},"second":{"$ref":"3"}}""", json);
    }

    [Fact]
    public void ToNewtonsoft_LeavesValueWrappersWithoutAnId()
    {
        var root = JsonTree.ParseObject("""{"$id":"1","holder":{"$valuetype":"System.String","Value":"x"},"bytes":{"$type":"System.Byte[]","$value":"AA=="}}""");
        var json = JsonTree.Write(NewtonsoftRefs.ToNewtonsoft(root));
        Assert.Equal("""{"$id":"1","holder":{"$valuetype":"System.String","Value":"x"},"bytes":{"$type":"System.Byte[]","$value":"AA=="}}""", json);
    }

    [Fact]
    public void Copy_KeepsSharedObjects_PreservesInternalSharing_AndHandlesCycles()
    {
        var flow = new JObj { ["$id"] = "1" };
        var desc = new JObj { ["$id"] = "3", ["name"] = "x" };
        var step = new JObj { ["$id"] = "2", ["flow"] = flow, ["a"] = desc, ["b"] = desc };
        step["self"] = step; // a wrapped step points back at its step

        var copy = NewtonsoftRefs.Copy(step, new HashSet<object>(ReferenceEqualityComparer.Instance) { flow });

        Assert.NotSame(step, copy);
        Assert.Same(flow, copy["flow"]);
        Assert.Same(copy, copy["self"]);
        Assert.NotSame(desc, copy["a"]);
        Assert.Same(copy["a"], copy["b"]);
    }

    [Theory]
    [InlineData("templates", "ApprovalForm.decObj")]
    [InlineData("templates", "TestFlowA.decObj")]
    public void StudioSurface_RoundTripsExactly(string folder, string file)
    {
        // Proves our $id/$ref handling writes the same graph Studio wrote.
        var original = ElementExport.Load(TestRepo.Path(folder, file)).SurfaceJson!;
        var tree = JsonTree.ParseObject(original);
        NewtonsoftRefs.Resolve(tree);
        Assert.Equal(JsonTree.Write(JsonTree.Parse(original)), JsonTree.Write(NewtonsoftRefs.ToNewtonsoft(tree)));
    }
}

public class UlidTests
{
    [Fact]
    public void New_Is26CharCrockfordBase32_AndUnique()
    {
        var ids = Enumerable.Range(0, 1000).Select(_ => Ulid.New()).ToList();
        Assert.All(ids, id => Assert.True(Ulid.IsValid(id), id));
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Fact]
    public void TimestampPrefix_SortsByTime()
    {
        var a = Ulid.New(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        var b = Ulid.New(new DateTimeOffset(2026, 1, 1, 0, 0, 1, TimeSpan.Zero));
        Assert.True(string.CompareOrdinal(a[..10], b[..10]) < 0);
    }
}

public class JsonStorageTests
{
    [Fact]
    public void Write_ThenRead_RoundTrips_WithChildrenBeforeJson()
    {
        var child = JsonStorage.Write("""{"0":{"V":{},"Id":0}}""");
        var store = JsonStorage.Write("""{"x":1}""", new[] { ("1", child), ("2", new byte[] { 0x89, 0x50, 1, 2, 3 }) });

        Assert.True(JsonStorage.IsJsonStorage(store));
        Assert.Equal("""{"x":1}""", JsonStorage.Read(store));
        var entries = JsonStorage.ReadEntries(store);
        Assert.Equal(new[] { "1", "2", "JsonStorage" }, entries.Select(e => e.Name));
        Assert.True(JsonStorage.IsJsonStorage(entries[0].Bytes));
    }

    [Fact]
    public void DecObj_RoundTripsThroughGeneratedData()
    {
        var file = DecObjFile.Load(TestRepo.Path("templates", "SimpleDataStructure.decObj"));
        var export = ElementExport.From(file);
        file.Data = JsonStorage.Write(JsonTree.Write(export.Store), export.Children);
        var again = ElementExport.From(DecObjFile.Parse(file.ToString()));
        Assert.Equal(export.Registration.Str("dataTypeFullName"), again.Registration.Str("dataTypeFullName"));
        Assert.Equal(export.Children.Count, again.Children.Count);
        Assert.Equal(file.Data.Length.ToString(), file.Get("Size"));
    }
}
