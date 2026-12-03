# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## What this is

PowerShell tooling that generates importable **Decisions v10 form exports (`.decObj`)** from a small JSON spec, plus helpers to inspect and diff `.decObj` files. There is no build, package manager, or test suite. "Testing" means generating a form, diffing it against a Studio-made export, and importing it into Decisions.

## Commands

These scripts need **Windows PowerShell 5.1** (`powershell.exe`). They use `System.Web.Extensions` (`JavaScriptSerializer`), which .NET Framework has and PowerShell 7 / .NET Core does not. Run commands from the repo root. `README.md` has the user-facing workflow and the full spec reference.

```powershell
# Generate a form from a spec, using a v10 export as the control template
.\scripts\New-FormV10.ps1 -Spec .\examples\leave-request.json -Template .\templates\ApprovalForm.decObj -OutFile .\output\LeaveRequestForm.decObj

# Structural diff of two exports (ULIDs masked). Regenerating the example should differ from
# examples\LeaveRequestForm.decObj only in createdOnDate/modifiedDate; this is the regression check
.\scripts\Compare-FormV10.ps1 -A .\examples\LeaveRequestForm.decObj -B .\output\LeaveRequestForm.decObj [-Max 60]

# Unpack a .decObj into <OutDir>\root\JsonStorage.json (the raw store; nested stores and PNGs are extracted)
# and <OutDir>\surface.json (the form surface, from the registration's jsonConfigData)
.\scripts\Expand-DecObj.ps1 -Path .\output\LeaveRequestForm.decObj -OutDir .\output\LeaveRequest

# Print a form's control tree. Accepts a .decObj or a surface.json
.\scripts\Show-FormTreeV10.ps1 -Path .\output\LeaveRequestForm.decObj
```

The spec format is documented in the comment-based help at the top of `scripts/New-FormV10.ps1` and in `README.md`.

Scripts resolve relative paths against the PowerShell location (`Resolve-Path` / `GetUnresolvedProviderPathFromPSPath`), not the process directory. Keep doing this when you pass paths to .NET file APIs.

## .decObj format (layers, outer to inner)

1. **XML `<ExportDescription>`** wrapper: Name, Id, ParentFolderId/Path, ProjectId/Name, PlatformVersion (must start with `10.`), Size, and `<Data>`.
2. `<Data>` holds base64 bytes: ASCII prefix `JsonStorage` (11 bytes) followed by a **zip** with one entry, also named `JsonStorage`.
3. That entry is a JSON **store**: a dictionary keyed `"0"`, `"1"`, … whose entries look like `{ V: {...}, Id: n }`. `store["0"].V.topObject` points to the **ElementRegistration** entry. The other entries are `DataDeclaration` (an input or output variable) and `OutputScenario` (an outcome). They refer to each other with comma-separated id strings (`inputs`, `outputs`, `dataOutputs`). An empty list is written as `","`.
4. The registration's `jsonConfigData` is a JSON string, the **form surface**. It uses Newtonsoft serialization with `$id`/`$type`/`$ref` (PreserveReferencesHandling.Objects). `RootContainer` holds FlexLayout containers whose `ChildrenInfo[].Child` are controls (`SilverTextBox`, `SilverTextArea`, `SilverButton`, …).

## How New-FormV10 works (non-obvious parts)

- **Template-driven:** the script never builds controls from scratch. It deep-copies controls from the template. The first layout that holds a textbox or textarea becomes the fields container, and the first that holds a button becomes the buttons container. A button whose `CssClass` contains `outline` is the "secondary" template; the others are "primary". Any template must contain a SilverTextBox, a SilverTextArea and a SilverButton.
- **Tree operations live in an inline C# class (`DecisionsFormTree`).** PowerShell wraps function return values in PSObject, which breaks JavaScriptSerializer. `ResolveRefs` turns `$ref` stubs back into shared objects after parsing. `ToNewtonsoft` renumbers `$id` in serialization order and writes `$ref` again for repeated objects. `FormFont` is the one object every control shares: it is added to the shared set so copies keep pointing at it.
- **IDs are fresh ULIDs** (Crockford base32, 26 chars) for the form, every control, every layout, `historyFolderID` and every declaration. The exception: a spec `"id"` reuses an existing form id, so importing the form again replaces the existing one.
- **Studio quirks reproduced on purpose. Don't "fix" them without checking a real Studio export:**
  - `requiredOnOutputs` / `optionalOnOutputs` are `string[]` or `null`, never comma-separated strings.
  - Output declarations for text areas are always `isRequired='f'`, even when the control is required.
  - A button with `validate:false` makes required fields optional on its outcome (Save Draft pattern). A button with `returnsData:false` has no output declarations.
  - Fields with `input:true` become input declarations. The first one sets `anchorDataName`.
- PowerShell pitfall noted in the code: assign arrays inside `if` branches, not through an if-expression. An if-expression unrolls a one-item array to a scalar.

## Layout

- `scripts/`: all tools. `templates/`: Studio-exported v10 forms used as control templates. `specs/`: user specs.
- `examples/`: `leave-request.json` and the `LeaveRequestForm.decObj` generated from it. That output is the reference for the regression check.
- `output/`: generated and unpacked files. Git ignores this folder.
