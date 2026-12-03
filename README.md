# DecisionsGen

Generate importable **Decisions v10** exports (`.decObj`) from short JSON specs: **forms**, **flows** and **data structures** (simple and case). You don't have to build each one by hand in Studio.

Each generator copies real objects out of a template that was exported from Studio. It gives everything new IDs and wires up names, references and declarations the same way Studio does. Regenerating each template from its example spec reproduces the Studio export (only timestamps differ), and the test suite checks this.

## Folder layout

| Folder | Contents |
|---|---|
| `src/DecisionsGen.Core/` | Library: export format, generators, inspection tools |
| `src/DecisionsGen.Cli/` | The `decgen` command-line tool |
| `tests/DecisionsGen.Tests/` | xUnit tests |
| `templates/` | v10 exports used as templates (see [Templates](#templates)) |
| `examples/` | Specs that reproduce each template exactly (used by the regression tests), plus `LeaveRequestForm.decObj` |
| `specs/` | Your specs. Starts with a sample flow, simple structure and case structure |
| `output/` | Generated and unpacked files. Git ignores this folder |

## Prerequisites

- **.NET SDK 9.0.200 or later** to build: the solution uses the `.slnx` format. The projects target `net8.0`, so running them needs the **.NET 8 runtime** or later.
- Access to a **Decisions v10** environment, to export templates and import the results.

## Build and test

```powershell
dotnet build                     # builds DecisionsGen.slnx
dotnet test                      # runs all tests
dotnet test --filter "FullyQualifiedName~FlowGeneratorTests"                  # one test class
dotnet test --filter "FullyQualifiedName~FlowGeneratorTests.NoSteps_ConnectsStartStraightToEnd"   # one test
```

Run the tool with `dotnet run --project src/DecisionsGen.Cli -- <command> ...`. The examples below write `decgen` for short. To get a real `decgen` executable, run `dotnet publish src/DecisionsGen.Cli -c Release -o tools` and use `tools\decgen.exe`.

## Workflow

1. **Pick a template** from `templates/`, or export your own from Studio (see [Templates](#templates)).
2. **Write a spec** in `specs/`. Start from the matching file in `specs/` or `examples/`.
3. **Generate:**
   ```powershell
   decgen form          --spec specs/my-form.json  --template templates/ApprovalForm.decObj        --out output/MyForm.decObj
   decgen flow          --spec specs/my-flow.json  --template templates/TestFlowA.decObj           --out output/MyFlow.decObj
   decgen datastructure --spec specs/my-type.json  --template templates/SimpleDataStructure.decObj --out output/MyType.decObj
   decgen datastructure --spec specs/my-case.json  --template templates/CaseDataStructure          --out output/MyCase.zip
   ```
   A case structure produces several files. Give `--out` a `.zip`, which is laid out like a Studio project export, or a folder.
4. **Check the result (optional):**
   ```powershell
   decgen tree    --path output/MyForm.decObj      # a form's controls, or a flow's steps and connections
   decgen compare --a templates/TestFlowA.decObj --b output/MyFlow.decObj   # generated IDs masked
   decgen expand  --path output/MyType.decObj --out output/MyType           # readable JSON
   ```
5. **Import** the `.decObj` (or `.zip`) in Decisions Studio. Elements land in the folder and project from the spec, or the template's if the spec doesn't set them.
6. **Edit the spec and regenerate.** For forms and flows, set `"id"` to the ID of an element you already imported, so the import replaces it instead of creating a copy. Data structures are identified by `namespace.name`, so regenerating the same name always targets the same structure.

### Where to find folder and project IDs

Export anything from the target folder and copy `ParentFolderId`, `ParentFolderPath`, `ProjectId` and `ProjectName` from the top of the export XML. Use them as:

```json
"folder":  { "id": "01M8...", "path": "Projects/MyProject/MyProject/Flows" },
"project": { "id": "01M8...", "name": "MyProject" }
```

Every spec type accepts `folder` and `project`.

## Forms

```json
{
  "name": "Leave Request Form",
  "title": "Leave Request",
  "fieldColumns": 4,
  "fields": [
    { "name": "EmployeeName", "label": "Employee Name", "required": true },
    { "name": "Reason", "label": "Reason for Leave", "type": "textarea", "columns": 12, "required": true }
  ],
  "buttons": [
    { "text": "Cancel", "returnsData": false },
    { "text": "Save Draft", "outcome": "SaveDraft", "style": "secondary", "validate": false },
    { "text": "Submit", "confirm": "Submit this leave request for approval?" }
  ],
  "defaultOutcome": "Submit"
}
```

| Form key | Default | Meaning |
|---|---|---|
| `name` | (required) | Element name |
| `fields`, `buttons` | (required) | See below |
| `title` | `name` | Title shown to users |
| `id` | new ULID | Reuse an existing form's ID so importing replaces it |
| `fieldColumns` | `4` | Default field width out of 12 |
| `defaultOutcome` | first button that returns data | |

| Field key | Default | Meaning |
|---|---|---|
| `name` | (required) | Data name, a simple identifier |
| `label` | `name` | |
| `type` | `text` | `text` (Text Box) or `textarea` (Text Area) |
| `required` | `false` | Required on outcomes that return data and validate |
| `input` | `false` | The form also accepts the value as an input |
| `columns` | `fieldColumns` | Width out of 12 |

| Button key | Default | Meaning |
|---|---|---|
| `text` | (required) | Caption |
| `outcome` | `text` | Outcome path name |
| `returnsData` | `true` | `false`: returns no field values (Cancel) |
| `validate` | `true` | `false`: required fields are optional on this outcome (Save Draft) |
| `style` | `primary` if it returns data, else `secondary` | `secondary` uses the template's outline button |
| `confirm` | (none) | Confirmation message |

## Flows

A generated flow is **Start → one Create Data step per entry → End**. Each Create Data step sets a flow variable to a constant text value.

```json
{
  "name": "Onboard Employee",
  "description": "Sets up a new hire",
  "outcome": "Done",
  "steps": [
    { "name": "FirstName", "value": "Ada" },
    { "name": "EmployeeID", "label": "Employee Number", "value": "E-1001" }
  ]
}
```

| Key | Default | Meaning |
|---|---|---|
| `name` | (required) | Flow name (also builds the slug and REST URL) |
| `steps` | (required, may be empty) | Create Data steps, in order |
| `description` | empty | |
| `outcome` | template's (`Done`) | Name of the End step's outcome |
| `id` | new ULID | Reuse an existing flow's ID so importing replaces it |
| step `name` | (required) | Variable name, a simple identifier |
| step `value` | `""` | Constant text value |
| step `label` | name split into words | Display name, e.g. `FirstName` becomes "First Name" |
| step `type` | `createData` | The only supported step type |

A generated flow shows the template's preview image until you open and save it in Studio.

## Data structures

```json
{
  "name": "EmployeeRecord",
  "namespace": "MyProject",
  "fields": [
    { "name": "FirstName", "required": true },
    { "name": "HireDate", "type": "datetime" },
    { "name": "Skills", "isList": true }
  ]
}
```

| Key | Default | Meaning |
|---|---|---|
| `name` | (required) | Type name, a simple identifier |
| `fields` | (required) | At least one |
| `namespace` | template's | Studio uses the project name without spaces |
| field `name` | (required) | Simple identifier |
| field `type` | `string` | `string`, `datetime`, `int`, `long`, `decimal`, `double`, `bool`, `guid`, or a full name such as `System.Int32` |
| field `required` | `false` | |
| field `isList` | `false` | |

**Case data structures.** Use the `templates/CaseDataStructure` folder as the template and add a `case` section:

```json
"case": {
  "prefix": "TK",
  "prefixLength": 6,
  "states": [
    { "name": "Open", "start": true },
    { "name": "In Progress" },
    { "name": "Resolved", "closed": true }
  ]
}
```

This produces the structure, its *{Name} Configuration* folder and one Expected Folder State per state, all linked together. Without `states` you get Started and Completed (closed). `prefix` and `prefixLength` default to the template's.

## Templates

| Template | Used by | What it must contain |
|---|---|---|
| `ApprovalForm.decObj` | `form` | A Text Box and a Text Area in one Flex Layout, buttons in another. An outline-styled button is used for `secondary` |
| `TestFlowA.decObj` | `flow` | Exactly one Start, one End and one Create Data step that sets one value |
| `SimpleDataStructure.decObj` | `datastructure` | A Simple Data Structure with at least one field |
| `CaseDataStructure/` | `datastructure` (case) | A Case Data Structure, its Entity Configuration folder and at least one Expected Folder State |

To use your own template, export the element from Studio (for a case structure, export the project and take those files from the zip) and pass it with `--template`. Templates must be v10 exports.

## Limitations and things to verify in Studio

- **Forms:** Text Box and Text Area only; all values are `System.String`. The layout is one Flex Layout for fields and one for buttons.
- **Flows:** Create Data steps with constant text values only, in a straight line.
- **Data structure field types:** only `string` and `datetime` are confirmed against Studio exports. The other types use the same member layout with a different type name; check them after importing.
- **Case bundle import:** the `.zip` is laid out like a project export. If Studio won't import it as a whole, import the individual files in the folder output, structure first.
