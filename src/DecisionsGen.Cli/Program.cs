using System.IO.Compression;
using DecisionsGen.Core;
using DecisionsGen.Core.DataStructures;
using DecisionsGen.Core.Flows;
using DecisionsGen.Core.Forms;
using DecisionsGen.Core.Inspect;

const string Usage = """
    decgen - generate and inspect Decisions v10 exports (.decObj)

    Generate:
      form           --spec <spec.json> --template <form.decObj> --out <file.decObj>
                     A form, copying controls from a template form.
      flow           --spec <spec.json> --template <flow.decObj> --out <file.decObj>
                     A flow: Start -> Create Data steps -> End, copying steps from a template flow.
      datastructure  --spec <spec.json> --template <simple.decObj | case-folder> --out <file.decObj | dir | file.zip>
                     A simple data structure, or (with a case template folder) a case data structure
                     plus its Entity Configuration folder and folder states.

    Inspect:
      tree     --path <file.decObj | surface.json>     Print a form's control tree or a flow's steps.
      compare  --a <file.decObj> --b <file.decObj> [--max 60]
                                                       Structural diff of two exports (generated IDs masked).
      expand   --path <file.decObj> --out <dir>        Unpack an export to readable JSON.
    """;

if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
{
    Console.WriteLine(Usage);
    return args.Length == 0 ? 2 : 0;
}

try
{
    var opts = ParseOptions(args.Skip(1).ToArray());
    string Need(string key) => opts.TryGetValue(key, out var v) ? v : throw new UsageException($"Missing --{key}");

    switch (args[0])
    {
        case "form":
        {
            var spec = FormSpec.Load(Need("spec"));
            var result = new FormGenerator().Generate(spec, Need("template"));
            var outFile = Path.GetFullPath(Need("out"));
            Directory.CreateDirectory(Path.GetDirectoryName(outFile)!);
            result.Document.Save(outFile);
            Console.WriteLine($"File    : {outFile}");
            Console.WriteLine($"FormId  : {result.FormId}");
            Console.WriteLine($"Fields  : {result.Fields}");
            Console.WriteLine($"Buttons : {result.Buttons}");
            Console.WriteLine($"Inputs  : {result.Inputs}");
            Console.WriteLine($"Folder  : {result.Folder}");
            return 0;
        }
        case "flow":
        {
            var result = new FlowGenerator().Generate(FlowSpec.Load(Need("spec")), Need("template"));
            foreach (var line in WriteOutput(new[] { result.File }, Need("out"))) Console.WriteLine($"File    : {line}");
            Console.WriteLine($"FlowId  : {result.FlowId}");
            Console.WriteLine($"Steps   : {result.Steps} Create Data");
            Console.WriteLine($"Outcome : {result.Outcome}");
            Console.WriteLine($"Folder  : {result.Folder}");
            return 0;
        }
        case "datastructure":
        {
            var result = new DataStructureGenerator().Generate(DataStructureSpec.Load(Need("spec")), Need("template"));
            foreach (var line in WriteOutput(result.Files, Need("out"))) Console.WriteLine($"File    : {line}");
            Console.WriteLine($"Type    : {result.FullName}");
            Console.WriteLine($"Fields  : {result.Fields}");
            if (result.States > 0) Console.WriteLine($"States  : {result.States}");
            Console.WriteLine($"Folder  : {result.Folder}");
            return 0;
        }
        case "tree":
            foreach (var line in FormTree.FromFile(Need("path"))) Console.WriteLine(line);
            return 0;
        case "compare":
        {
            var max = opts.TryGetValue("max", out var m) ? int.Parse(m) : 60;
            var r = ExportComparer.Compare(Need("a"), Need("b"), max);
            Console.WriteLine(r.Summary);
            Console.WriteLine($"differences: {r.Differences.Count}{(r.Truncated ? " (truncated)" : "")}");
            foreach (var d in r.Differences) Console.WriteLine(d);
            return 0;
        }
        case "expand":
            foreach (var line in DecObjExpander.Expand(Need("path"), Need("out"))) Console.WriteLine(line);
            return 0;
        default:
            throw new UsageException($"Unknown command '{args[0]}'");
    }
}
catch (UsageException e)
{
    Console.Error.WriteLine(e.Message);
    Console.Error.WriteLine();
    Console.Error.WriteLine(Usage);
    return 2;
}
catch (Exception e) when (e is SpecException or IOException or InvalidDataException or System.Text.Json.JsonException or System.Xml.XmlException)
{
    Console.Error.WriteLine($"error: {e.Message}");
    return 1;
}

// --out file.decObj: one file. --out file.zip: every file in a flat zip, named like a Studio project export.
// Anything else is a folder that receives the files under those names.
static IEnumerable<string> WriteOutput(IReadOnlyList<GeneratedFile> files, string outPath)
{
    outPath = Path.GetFullPath(outPath);
    var ext = Path.GetExtension(outPath).ToLowerInvariant();
    if (ext == ".decobj")
    {
        if (files.Count != 1) throw new UsageException($"This produces {files.Count} files: give --out a folder or a .zip");
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        files[0].Document.Save(outPath);
        return new[] { outPath };
    }
    if (ext == ".zip")
    {
        Directory.CreateDirectory(Path.GetDirectoryName(outPath)!);
        File.Delete(outPath);
        using var zip = ZipFile.Open(outPath, ZipArchiveMode.Create);
        foreach (var f in files)
            using (var s = zip.CreateEntry(f.FileName, CompressionLevel.Optimal).Open()) s.Write(f.Document.ToBytes());
        return files.Select(f => $"{outPath} :: {f.FileName}").ToList();
    }
    Directory.CreateDirectory(outPath);
    return files.Select(f => { var p = Path.Combine(outPath, f.FileName); f.Document.Save(p); return p; }).ToList();
}

static Dictionary<string, string> ParseOptions(string[] a)
{
    var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    for (int i = 0; i < a.Length; i++)
    {
        if (!a[i].StartsWith("--") || i + 1 >= a.Length) throw new UsageException($"Expected '--name value', got '{a[i]}'");
        d[a[i][2..]] = a[++i];
    }
    return d;
}

sealed class UsageException(string message) : Exception(message);
