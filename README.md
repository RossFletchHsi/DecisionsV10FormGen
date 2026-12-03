# DecisionsFormGen

Generate importable **Decisions v10 forms** (`.decObj`) from a short JSON spec. You don't have to build each form by hand in Studio.

You describe the fields and buttons in JSON. The generator copies real controls from a template form exported from Studio. It gives every control a new ID and sets up the form's inputs, outputs and outcomes the same way Studio does.

## Folder layout

| Folder | Contents |
|---|---|
| `scripts/` | The PowerShell tools (see [Scripts](#scripts)) |
| `templates/` | v10 form exports used as control templates (`ApprovalForm.decObj`) |
| `specs/` | Your form specs (JSON) |
| `examples/` | A worked example: `leave-request.json` and the `LeaveRequestForm.decObj` it produces |
| `output/` | Generated forms and unpacked exports. Git ignores this folder |

## Prerequisites

- **Windows PowerShell 5.1** (`powershell.exe`). PowerShell 7 (`pwsh`) won't work: the scripts use `System.Web.Extensions`, which exists only in .NET Framework.
- Access to a **Decisions v10** environment, to export a template and import the result.
- If the files came from a download or zip, unblock them once: `Get-ChildItem -Recurse *.ps1 | Unblock-File`.

Run all commands from the repository root.

## Workflow

### 1. Pick a template

The generator copies its controls from a form exported from Studio. The template must be a **v10** export and must contain at least:

- one **Text Box** and one **Text Area**, inside a Flex Layout (this becomes the fields container)
- at least one **Button**, inside a Flex Layout (this becomes the buttons container)

To get both button styles, include a button whose CSS class contains `outline` (used for `secondary`) and a plain one (used for `primary`).

`templates/ApprovalForm.decObj` already meets these requirements. To use your own template, export the form from Decisions Studio and save it in `templates/`.

> The generated form goes into the template's folder and project unless the spec says otherwise. The bundled template points at a local development folder, so set `folder` and `project` in your spec (step 2).
> To find those IDs, export anything from the target folder and copy `ParentFolderId`, `ParentFolderPath`, `ProjectId` and `ProjectName` from the top of the export XML.

### 2. Write a spec

Create `specs/my-form.json`. Start by copying `examples/leave-request.json`:

```json
{
  "name": "Leave Request Form",
  "title": "Leave Request",
  "folder":  { "id": "01M8...", "path": "Projects/MyProject/Forms" },
  "project": { "id": "01M8...", "name": "MyProject" },
  "fieldColumns": 4,
  "fields": [
    { "name": "EmployeeName", "label": "Employee Name", "required": true },
    { "name": "Reason", "label": "Reason for Leave", "type": "textarea", "columns": 12, "required": true },
    { "name": "Notes",  "label": "Additional Notes", "type": "textarea", "columns": 12 }
  ],
  "buttons": [
    { "text": "Cancel", "returnsData": false },
    { "text": "Save Draft", "outcome": "SaveDraft", "style": "secondary", "validate": false },
    { "text": "Submit", "confirm": "Submit this leave request for approval?" }
  ],
  "defaultOutcome": "Submit"
}
```

**Form options**

| Key | Required | Meaning |
|---|---|---|
| `name` | yes | Element name in Decisions |
| `fields` | yes | Array of fields (below) |
| `buttons` | yes | Array of buttons (below) |
| `title` | | Form title shown to users. Defaults to `name` |
| `id` | | Reuse an existing form ID so that importing replaces that form. Omit it to get a new ID each run |
| `folder` | | `{ "id", "path" }` where the form is created. Defaults to the template's folder |
| `project` | | `{ "id", "name" }`. Defaults to the template's project |
| `fieldColumns` | | Default field width out of 12. Default `4` |
| `defaultOutcome` | | Defaults to the first button that returns data |

**Field options**

| Key | Default | Meaning |
|---|---|---|
| `name` | (required) | Data name. Must be a simple identifier (`^[A-Za-z_][A-Za-z0-9_]*$`) |
| `label` | `name` | Label shown above the control |
| `type` | `text` | `text` (Text Box) or `textarea` (Text Area) |
| `required` | `false` | Required on outcomes that return data and validate |
| `input` | `false` | The form also accepts this value as an input |
| `columns` | `fieldColumns` | Width out of 12 |

**Button options**

| Key | Default | Meaning |
|---|---|---|
| `text` | (required) | Button caption |
| `outcome` | `text` | Outcome path name |
| `returnsData` | `true` | `false` means the outcome returns no field values (for example Cancel) |
| `validate` | `true` | `false` makes required fields optional on this outcome (for example Save Draft) |
| `style` | `primary` if it returns data, otherwise `secondary` | `primary` or `secondary` (outline) |
| `confirm` | (none) | Confirmation message shown before the outcome runs |

### 3. Generate the form

```powershell
.\scripts\New-FormV10.ps1 -Spec .\specs\my-form.json -Template .\templates\ApprovalForm.decObj -OutFile .\output\MyForm.decObj
```

The script prints the output file, the new form ID, how many fields, buttons and inputs it created, and the target folder.

### 4. Check the result (optional)

```powershell
# Show the generated control tree
.\scripts\Show-FormTreeV10.ps1 -Path .\output\MyForm.decObj

# Compare against a known-good form; ULIDs are masked so only real differences show
.\scripts\Compare-FormV10.ps1 -A .\templates\ApprovalForm.decObj -B .\output\MyForm.decObj

# Unpack everything to readable JSON (root\JsonStorage.json + surface.json)
.\scripts\Expand-DecObj.ps1 -Path .\output\MyForm.decObj -OutDir .\output\MyForm
```

### 5. Import into Decisions

Import `output\MyForm.decObj` in Decisions Studio. The form appears in the folder and project from the spec, or the template's if the spec doesn't set them.

### 6. Make changes and regenerate

Edit the spec and run step 3 again. To **replace** the form you already imported, instead of creating a second copy, add its ID to the spec as `"id"`. The ID is in the generator's `FormId` output and in the export's `<Id>` element.

## Scripts

| Script | Purpose |
|---|---|
| `New-FormV10.ps1 -Spec -Template -OutFile` | Generates a `.decObj` form from a JSON spec |
| `Show-FormTreeV10.ps1 -Path` | Prints the control tree of a `.decObj` form or a `surface.json` |
| `Compare-FormV10.ps1 -A -B [-Max 60]` | Structural diff of two v10 form exports. Use it to compare generated output with a Studio-made form |
| `Expand-DecObj.ps1 -Path -OutDir` | Unpacks any `.decObj` into `root\JsonStorage.json`. For forms it also writes `surface.json` |

## Limitations

- Supported field types: Text Box and Text Area only. All data is `System.String`.
- Layout is fixed: one Flex Layout for fields and one for buttons, taken from the template.
- Works with v10 exports only (`PlatformVersion` 10.x).
