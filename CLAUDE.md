# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

A .NET 8 library, CLI (`decgen`) and xUnit test project that generate importable **Decisions v10 exports (`.decObj`)** from JSON specs: forms, flows and data structures (simple and case). Each generator copies objects out of a Studio-exported template in `templates/` and rewrites IDs, names and references. `README.md` has the user workflow and every spec option.

## Commands

The solution file is `DecisionsGen.slnx`, which needs SDK 9.0.200 or later. Projects target `net8.0`.

```powershell
dotnet build
dotnet test
dotnet test --filter "FullyQualifiedName~DataStructureGeneratorTests"            # one class
dotnet test --filter "FullyQualifiedName~FormGeneratorTests.RegeneratingTheExample_MatchesTheCommittedOutput"  # one test
dotnet run --project src/DecisionsGen.Cli -- <form|flow|datastructure|tree|compare|expand> --name value ...
```

To inspect any export while working, run `decgen expand --path X.decObj --out output/X`. It pretty-prints the store, nested stores and `surface.json`. Don't use PowerShell's `ConvertFrom-Json` for this: Decisions JSON has keys that differ only by case (`StorageOption`/`storageOption`), and that parser rejects them.

## The regression contract

Every template has a spec in `examples/` that reproduces it. The tests regenerate each one and compare with `ExportComparer`, which masks ULIDs and GUIDs. The only allowed differences are `createdOnDate`/`modifiedDate`, plus, for the flow, the cleared recycle bin and the three `$id`s it renumbers. If you change a generator, these tests must stay green. If Studio's format changes, export a new template and update its example spec.

Masking hides IDs, so tests that check cross-references (for example, how the case bundle links together) must compare the IDs themselves.

## .decObj format

1. **XML `<ExportDescription>`**: Name, Id, ParentFolderId/Path, ProjectId/Name, PlatformVersion (`10.x`), Size, RelatedIds (flows: step IDs), `<Data>`.
2. `<Data>` holds base64 **JsonStorage** bytes: ASCII `JsonStorage` (11 bytes) + a zip. The zip holds the `JsonStorage` JSON entry and, before it, child entries named `"1"`, `"2"`, …, which are nested JsonStorage stores or PNGs. The JSON references them as `{"BinaryStoredObjectId": n}`. When writing, build the zip on its own stream and prepend the prefix afterwards (`JsonStorage.Write`). `ZipArchive` records absolute offsets, so writing the prefix into the same stream corrupts the zip.
3. The store JSON is a dictionary `"0"`, `"1"`, … of `{ "V": {...}, "Id": n }`. The main object is located differently per element type:
   - **Forms:** `store["0"].V.topObject` points at the ElementRegistration entry.
   - **Flows and data structures:** the main object *is* entry `"0"` (marked `_TOPOBJECT`). `ElementExport.RegistrationKey` handles both.
   - Lists of other entries are comma-separated key strings (`inputs`, `outputs`, `dataOutputs`). An empty list is written as `","`.
4. Forms and flows keep their designer graph in the registration's `jsonConfigData`. It's a JSON string in Newtonsoft `PreserveReferencesHandling.Objects` format (`$id`/`$type`/`$ref`).

## Architecture (src/DecisionsGen.Core)

- `Json/JsonTree`: parses JSON into `JObj` (ordered, reference-identity objects), `List<object?>`, `string`, `JsonNumber` (raw text) and `bool`. System.Text.Json nodes allow only one parent, which can't represent Newtonsoft's shared objects, so the code uses its own tree.
- `Json/NewtonsoftRefs`:
  - `Resolve` turns `$ref` stubs into shared instances.
  - `Copy` is a memoized deep copy. It takes a set of objects to keep shared (the form font, the flow root, other steps) and handles cycles: a flow step's `wrappedStep.FlowStep` points back at the step.
  - `ToNewtonsoft` renumbers `$id` in serialization order and writes `$ref` for repeat visits. It does this **only for objects that already carry `$id`**. Value wrappers such as `{"$valuetype":…}` and `{"$type":"System.Byte[]","$value":…}` must stay without one. A new object that should take part needs a `$id` key; any value works.
- `Export/`: `DecObjFile` (XML wrapper), `JsonStorage` (prefix + zip), `ElementExport` (decoded store, registration, child stores, project-export file naming).
- `Forms/`, `Flows/`, `DataStructures/`: one spec class and one generator each. Generators take an optional clock (tests use a fixed one) and throw `SpecException` with a message meant for the user. Shared helpers (`Gen`, `SpecJson`, `FolderRef`/`ProjectRef`, `GeneratedFile`) are in `SpecCommon.cs`.
- `Inspect/`: `ExportComparer` (structural diff), `FormTree` and `FlowOutline` (the `tree` command), `DecObjExpander`.

## Studio quirks reproduced on purpose

Check a real Studio export before you change any of these.

- **Forms:**
  - `requiredOnOutputs`/`optionalOnOutputs` are string arrays or `null`, never comma-separated strings.
  - Text-area output declarations are always `isRequired='f'`.
  - Declarations are numbered inputs first, then each outcome's outputs followed by the outcome itself.
- **Flows:**
  - Start and End step IDs are GUIDs; Create Data step IDs are ULIDs.
  - The Start step's outcome is `done` (lower case); a Create Data step's is `Done`.
  - `steps` lists Start, then End, then the data steps.
  - `recycledItems` from the template is cleared: it held a deleted step from Decisions' default flow template.
  - `projectServiceUrl` is `restapi/{projectslug}/flows/{flowslug}`.
- **Data structures:**
  - The XML Id is `Namespace.Name`, and the Name is `Name   [Namespace]` with three spaces.
  - Member stores come before the `JsonStorage` zip entry.
- **Case structures:**
  - The Entity Configuration folder carries its `EntityActionsFolderExtention` twice, inline (store entry named by `ExtensionData`) and as nested store `extension_data_value`. Both copies must match.
  - States live in that folder and are named `[n] Name`.

## Layout

- `templates/`: v10 Studio exports from the author's local dev project. `templates/CaseDataStructure/` is a folder because a case structure is four linked exports.
- `examples/`: specs that reproduce the templates, plus `LeaveRequestForm.decObj`, which was generated by the original PowerShell version and is kept as a regression reference.
- `specs/`: user specs. `output/` and `tools/` (from `dotnet publish`) are git-ignored.
