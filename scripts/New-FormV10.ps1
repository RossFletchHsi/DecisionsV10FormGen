<#
.SYNOPSIS
  Generates an importable Decisions v10 form (.decObj) from a simple JSON spec.

.DESCRIPTION
  Uses a v10 form export as the template for the control types it contains
  (textbox, text area, button, flex layouts). The generated form gets brand-new
  ULIDs for the form and every control, so it never collides with the template.

  Spec format (JSON):
  {
    "name": "Approval Form",                  // element name (required)
    "title": "Approval Form",                 // form title (defaults to name)
    "folder":  { "id": "...", "path": "..." },// optional - defaults to template's folder
    "project": { "id": "...", "name": "..." },// optional - defaults to template's project
    "fieldColumns": 4,                        // default width of a field, out of 12
    "fields": [
      { "name": "Question1", "label": "Question 1", "type": "text",     "required": true, "input": true },
      { "name": "Notes",     "label": "Notes",      "type": "textarea", "columns": 12 }
    ],
    "buttons": [
      { "text": "Cancel", "returnsData": false },
      { "text": "Submit" }                     // outcome defaults to text; returnsData defaults to true
    ],
    "defaultOutcome": "Submit"                // optional - defaults to first data-returning button
  }
  Button options: text; outcome (default = text); returnsData (default true); confirm (confirmation
  message); style primary|secondary (default: primary if it returns data, else secondary/outline);
  validate (default true - false makes required fields optional on this outcome, e.g. Save Draft).
  Field options: type text|textarea; required (on data-returning outcomes, default false);
  input (form also accepts the value in, default false); columns (1-12); label (default = name).

.EXAMPLE
  .\scripts\New-FormV10.ps1 -Spec .\specs\my-form.json -Template .\templates\ApprovalForm.decObj -OutFile .\output\MyForm.decObj
#>
param(
    [Parameter(Mandatory)][string]$Spec,
    [Parameter(Mandatory)][string]$Template,
    [Parameter(Mandatory)][string]$OutFile
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.Web.Extensions
$js = New-Object Web.Script.Serialization.JavaScriptSerializer
$js.MaxJsonLength = [int]::MaxValue
$prefix = [Text.Encoding]::ASCII.GetBytes('JsonStorage')

# ---------------------------------------------------------------- helpers
$script:rng = [Security.Cryptography.RandomNumberGenerator]::Create()
function New-Ulid {
    # 26-char Crockford base32: 48-bit ms timestamp + 80 random bits (same shape Decisions v10 uses).
    $a = '0123456789ABCDEFGHJKMNPQRSTVWXYZ'
    $ms = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
    $c = New-Object char[] 26
    for ($i = 9; $i -ge 0; $i--) { $c[$i] = $a[[int]($ms % 32)]; $ms = [math]::Floor($ms / 32) }
    $b = New-Object byte[] 16; $script:rng.GetBytes($b)
    for ($i = 0; $i -lt 16; $i++) { $c[10 + $i] = $a[$b[$i] % 32] }
    -join $c
}
# Tree operations live in C#: PowerShell wraps function results in PSObject, which breaks JSON serialization.
if (-not ('DecisionsFormTree' -as [type])) {
Add-Type -ReferencedAssemblies System.Management.Automation -TypeDefinition @"
using System; using System.Collections; using System.Collections.Generic; using System.Management.Automation;
public class RefComparer : IEqualityComparer<object> {
    public new bool Equals(object a, object b) { return ReferenceEquals(a, b); }
    public int GetHashCode(object o) { return System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(o); }
}
public static class DecisionsFormTree {
    static object Base(object x) { var p = x as PSObject; return p != null ? p.BaseObject : x; }
    static bool IsList(object x) { return x is IList && !(x is string); }

    // Converts PSObject/OrderedDictionary/Hashtable/arrays into plain Dictionary<string,object>/object[] (order kept).
    // Shared instances stay shared (memoized by reference) so `$ref sharing survives.
    public static object Unwrap(object x) { return Unwrap(x, new Dictionary<object, object>(new RefComparer())); }
    static object Unwrap(object x, Dictionary<object, object> memo) {
        x = Base(x);
        var d = x as IDictionary;
        if (d != null) {
            object done; if (memo.TryGetValue(d, out done)) return done;
            var n = new Dictionary<string, object>(); memo[d] = n;
            foreach (DictionaryEntry e in d) n[Convert.ToString(Base(e.Key))] = Unwrap(e.Value, memo);
            return n;
        }
        if (IsList(x)) { var l = (IList)x; var a = new object[l.Count]; for (int i = 0; i < a.Length; i++) a[i] = Unwrap(l[i], memo); return a; }
        return x;
    }
    static bool IsRef(object v) { var d = v as Dictionary<string, object>; return d != null && d.Count == 1 && d.ContainsKey("`$ref"); }
    // Replaces Newtonsoft {"`$ref":"n"} stubs with the shared object they point to.
    public static void ResolveRefs(object root) {
        var byId = new Dictionary<string, object>(); var all = new List<object>(); var st = new Stack<object>(); st.Push(root);
        while (st.Count > 0) {
            var x = st.Pop(); all.Add(x);
            var d = x as Dictionary<string, object>;
            if (d != null) { if (d.ContainsKey("`$id")) byId[Convert.ToString(d["`$id"])] = d; foreach (var v in d.Values) if (v is Dictionary<string, object> || IsList(v)) st.Push(v); }
            else foreach (var v in (IList)x) if (v is Dictionary<string, object> || IsList(v)) st.Push(v);
        }
        foreach (var x in all) {
            var d = x as Dictionary<string, object>;
            if (d != null) { foreach (var k in new List<string>(d.Keys)) if (IsRef(d[k])) d[k] = byId[Convert.ToString(((Dictionary<string, object>)d[k])["`$ref"])]; }
            else { var l = (IList)x; for (int i = 0; i < l.Count; i++) if (IsRef(l[i])) l[i] = byId[Convert.ToString(((Dictionary<string, object>)l[i])["`$ref"])]; }
        }
    }
    // Deep copy; objects in 'shared' (e.g. the form font) keep pointing at the same instance.
    public static object Copy(object x, HashSet<object> shared) {
        var d = x as Dictionary<string, object>;
        if (d != null) { if (shared.Contains(d)) return d; var n = new Dictionary<string, object>(); foreach (var e in d) n[e.Key] = Copy(e.Value, shared); return n; }
        if (IsList(x)) { var l = (IList)x; var a = new object[l.Count]; for (int i = 0; i < a.Length; i++) a[i] = Copy(l[i], shared); return a; }
        return x;
    }
    public static HashSet<object> NewSharedSet() { return new HashSet<object>(new RefComparer()); }
    // Renumbers `$id in serialization order and writes {"`$ref":n} on repeat visits (Newtonsoft PreserveReferencesHandling.Objects).
    public static object ToNewtonsoft(object root) { var seen = new Dictionary<object, int>(new RefComparer()); int next = 0; return Emit(Unwrap(root), seen, ref next); }
    static object Emit(object x, Dictionary<object, int> seen, ref int next) {
        var d = x as Dictionary<string, object>;
        if (d != null) {
            int id;
            if (seen.TryGetValue(d, out id)) { var r = new Dictionary<string, object>(); r["`$ref"] = id.ToString(); return r; }
            id = ++next; seen[d] = id;
            var o = new Dictionary<string, object>(); o["`$id"] = id.ToString();
            if (d.ContainsKey("`$type")) o["`$type"] = d["`$type"];
            foreach (var e in d) if (e.Key != "`$id" && e.Key != "`$type" && e.Key != "`$ref") o[e.Key] = Emit(e.Value, seen, ref next);
            return o;
        }
        if (IsList(x)) { var l = (IList)x; var a = new object[l.Count]; for (int i = 0; i < a.Length; i++) a[i] = Emit(l[i], seen, ref next); return a; }
        return x;
    }
}
"@
}
function Resolve-Refs($root) { [DecisionsFormTree]::ResolveRefs($root) }
$script:shared = [DecisionsFormTree]::NewSharedSet()
function Copy-Tree($x) { , [DecisionsFormTree]::Copy($x, $script:shared) }
function ConvertTo-NewtonsoftTree($root) { , [DecisionsFormTree]::ToNewtonsoft($root) }

function Read-Store([byte[]]$b) {
    $zip = New-Object IO.Compression.ZipArchive((New-Object IO.MemoryStream(, $b[11..($b.Length - 1)])))
    $e = $zip.GetEntry('JsonStorage')
    $m = New-Object IO.MemoryStream; $s = $e.Open(); $s.CopyTo($m); $s.Close()
    [Text.Encoding]::UTF8.GetString($m.ToArray())
}
function Write-Store([string]$json) {
    $ms = New-Object IO.MemoryStream
    $zip = New-Object IO.Compression.ZipArchive($ms, [IO.Compression.ZipArchiveMode]::Create, $true)
    $bytes = [Text.Encoding]::UTF8.GetBytes($json)
    $s = $zip.CreateEntry('JsonStorage', [IO.Compression.CompressionLevel]::Optimal).Open(); $s.Write($bytes, 0, $bytes.Length); $s.Close()
    $zip.Dispose()
    , [byte[]]($prefix + $ms.ToArray())
}

# ---------------------------------------------------------------- load spec + template
$cfg = $js.DeserializeObject([IO.File]::ReadAllText((Resolve-Path -LiteralPath $Spec)))
foreach ($req in 'name', 'fields', 'buttons') { if (-not $cfg.ContainsKey($req)) { throw "Spec is missing '$req'" } }
[xml]$xml = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $Template).Path)
if (-not $xml.DocumentElement.PlatformVersion.StartsWith('10.')) { throw "Template must be a v10 export (got $($xml.DocumentElement.PlatformVersion))" }
$store = $js.DeserializeObject((Read-Store ([Convert]::FromBase64String($xml.DocumentElement.SelectSingleNode('Data').InnerText))))
$regKey = "$($store['0']['V']['topObject'])"
$tplReg = $store[$regKey]['V']
$surface = $js.DeserializeObject($tplReg['jsonConfigData'])
Resolve-Refs $surface
[void]$script:shared.Add($surface['FormFont'])          # the one object every control shares

# Locate templates: first container with input controls = fields layout; one with buttons = buttons layout.
$root = $surface['RootContainer']
$fieldsLayout = $null; $buttonsLayout = $null; $tpl = @{}; $btnTpls = @()
foreach ($ci in $root['ChildrenInfo']) {
    foreach ($inner in $ci['Child']['ChildrenInfo']) {
        $t = ($inner['Child']['$type'] -split '\.')[-1]
        if (-not $tpl.ContainsKey($t)) { $tpl[$t] = $inner }
        if ($t -eq 'SilverButton') { $btnTpls += , $inner }
        if ($t -in 'SilverTextBox', 'SilverTextArea' -and -not $fieldsLayout) { $fieldsLayout = $ci['Child'] }
        if ($t -eq 'SilverButton' -and -not $buttonsLayout) { $buttonsLayout = $ci['Child'] }
    }
}
foreach ($need in 'SilverTextBox', 'SilverTextArea', 'SilverButton') { if (-not $tpl.ContainsKey($need)) { throw "Template has no $need to copy from" } }
# Button styles: the template's outline-styled button is "secondary", the plain one "primary".
$secondaryTpl = @($btnTpls | Where-Object { "$($_['Child']['CssClass'])" -like '*outline*' })[0]
$primaryTpl = @($btnTpls | Where-Object { "$($_['Child']['CssClass'])" -notlike '*outline*' })[0]
if (-not $secondaryTpl) { $secondaryTpl = $btnTpls[0] }; if (-not $primaryTpl) { $primaryTpl = $btnTpls[0] }

# ---------------------------------------------------------------- outcomes
$buttons = @(foreach ($b in $cfg['buttons']) {
    $outcome = if ($b.ContainsKey('outcome')) { $b['outcome'] } else { $b['text'] }
    $returns = if ($b.ContainsKey('returnsData')) { [bool]$b['returnsData'] } else { $true }
    $style = if ($b.ContainsKey('style')) { $b['style'] } elseif ($returns) { 'primary' } else { 'secondary' }
    if ($style -notin 'primary', 'secondary') { throw "Button '$($b['text'])': style must be primary or secondary" }
    $validate = if ($b.ContainsKey('validate')) { [bool]$b['validate'] } else { $true }
    [pscustomobject]@{ Text = $b['text']; Outcome = $outcome; Returns = $returns; Confirm = $b['confirm']; Style = $style; Validate = $validate }
})
$dataOutcomes = @($buttons | Where-Object Returns | ForEach-Object Outcome)
$validatedOutcomes = @($buttons | Where-Object { $_.Returns -and $_.Validate } | ForEach-Object Outcome)
$unvalidatedOutcomes = @($buttons | Where-Object { $_.Returns -and -not $_.Validate } | ForEach-Object Outcome)
$defaultOutcome = if ($cfg.ContainsKey('defaultOutcome')) { $cfg['defaultOutcome'] } elseif ($dataOutcomes) { $dataOutcomes[0] } else { '' }

# ---------------------------------------------------------------- build controls
$fieldCols = if ($cfg.ContainsKey('fieldColumns')) { [int]$cfg['fieldColumns'] } else { 4 }
$tab = 1
$fieldInfos = @(); $fields = @()
foreach ($f in $cfg['fields']) {
    if ($f['name'] -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') { throw "Field name '$($f['name'])' must be a simple identifier" }
    $type = if ($f.ContainsKey('type')) { $f['type'] } else { 'text' }
    $tname = switch ($type) { 'text' { 'SilverTextBox' } 'textarea' { 'SilverTextArea' } default { throw "Unsupported field type '$type' (text|textarea)" } }
    $required = [bool]$f['required']
    $ci = Copy-Tree $tpl[$tname]; $c = $ci['Child']
    $id = New-Ulid
    $ci['ComponentId'] = $id; $c['ComponentId'] = $id
    $c['DataName'] = $f['name']; $c['ComponentName'] = $f['name']; $c['VariableName'] = "$($f['name']) required"
    # Studio stores these as string[] (null when empty), not comma strings
    $reqList = if ($required) { @($validatedOutcomes) } else { @() }
    $optList = if ($required) { @($unvalidatedOutcomes) } else { @($dataOutcomes) }
    # assign inside the branches: an if-expression would unroll a 1-item array to a scalar
    if ($reqList.Count) { $c['requiredOnOutputs'] = [object[]]$reqList } else { $c['requiredOnOutputs'] = $null }
    if ($optList.Count) { $c['optionalOnOutputs'] = [object[]]$optList } else { $c['optionalOnOutputs'] = $null }
    $c['AttachedLabelProvider']['Label'] = if ($f.ContainsKey('label')) { $f['label'] } else { $f['name'] }
    $c['FlexColumns'] = if ($f.ContainsKey('columns')) { [int]$f['columns'] } else { $fieldCols }
    if ($c.ContainsKey('Text')) { $c['Text'] = '' }
    $c['TabOrder'] = $tab++
    $fieldInfos += $ci
    $fields += [pscustomobject]@{ Name = $f['name']; Required = $required; Input = [bool]$f['input']; Type = $type }
}
$buttonInfos = @()
foreach ($b in $buttons) {
    $ci = Copy-Tree $(if ($b.Style -eq 'primary') { $primaryTpl } else { $secondaryTpl }); $c = $ci['Child']
    $id = New-Ulid
    $ci['ComponentId'] = $id; $c['ComponentId'] = $id
    $c['Text'] = $b.Text; $c['DisplayText'] = $b.Text; $c['OutcomePathName'] = $b.Outcome; $c['ComponentName'] = "$($b.Text) [Button]"
    if ($b.Confirm) { $c['NeedsConfirm'] = $true; $c['ConfirmationMessage'] = $b.Confirm } else { $c['NeedsConfirm'] = $false; $c['ConfirmationMessage'] = '' }
    $c['TabOrder'] = $tab++
    $buttonInfos += $ci
}
$fieldsLayout['ChildrenInfo'] = [object[]]$fieldInfos
$buttonsLayout['ChildrenInfo'] = [object[]]$buttonInfos
# Every layout gets a fresh id too (they're per-form component ids).
foreach ($ci in $root['ChildrenInfo']) { $id = New-Ulid; $ci['ComponentId'] = $id; $ci['Child']['ComponentId'] = $id }
$root['ComponentId'] = New-Ulid

# ---------------------------------------------------------------- form-level settings
# optional spec "id": reuse an existing form id so re-importing replaces it
$formId = if ($cfg.ContainsKey('id') -and $cfg['id']) { [string]$cfg['id'] } else { New-Ulid }
$title = if ($cfg.ContainsKey('title')) { $cfg['title'] } else { $cfg['name'] }
$surface['FormTitle'] = $title
$surface['RegistrationId'] = $formId
$surface['DefaultOutcome'] = $defaultOutcome
$surfaceJson = $js.Serialize((ConvertTo-NewtonsoftTree $surface))

# ---------------------------------------------------------------- registration
$folderId = if ($cfg['folder'] -and $cfg['folder']['id']) { $cfg['folder']['id'] } else { $xml.DocumentElement.ParentFolderId }
$folderPath = if ($cfg['folder'] -and $cfg['folder']['path']) { $cfg['folder']['path'] } else { $xml.DocumentElement.ParentFolderPath }
$now = [DateTime]::UtcNow
$reg = [Collections.Generic.Dictionary[string, object]]::new()
foreach ($k in $tplReg.Keys) { $reg[$k] = $tplReg[$k] }
$reg['jsonConfigDataId'] = $formId; $reg['componentRegistrationId'] = $formId
$reg['jsonConfigData'] = $surfaceJson
$reg['entityName'] = $cfg['name']; $reg['entityFolderID'] = $folderId
$reg['historyFolderID'] = New-Ulid
$reg['createdOnDate'] = "$($now.Ticks)"; $reg['modifiedDate'] = "$($now.Ticks)"
$inputs = @($fields | Where-Object Input)
if ($inputs) { $reg['anchorDataName'] = $inputs[0].Name; $reg['anchorDataType'] = 'System.String'; $reg['anchorDataIsList'] = 'f' }
else { foreach ($p in 'anchorDataName', 'anchorDataType', 'anchorDataIsList') { [void]$reg.Remove($p) } }

$typeSuffix = ($tplReg['_TYPENAME'] -split ',', 2)[1]
$declType = "DecisionsFramework.ServiceLayer.Services.ConfigurationStorage.DataDeclaration,$typeSuffix"
$scenType = "DecisionsFramework.ServiceLayer.Services.ConfigurationStorage.OutputScenario,$typeSuffix"
$out = [ordered]@{}
$out['0'] = $store['0']
$next = 1
$out["$next"] = @{ V = $reg; Id = $next }; $regId = $next; $next++
$store['0']['V']['topObject'] = $regId
function New-Decl($name, [bool]$required) {
    $v = [ordered]@{ _TYPENAME = $declType; dataDeclarationId = (New-Ulid); dataType = 'System.String'; index = '0'; isEditCopy = 'f'; isList = 'f'; isRequired = $(if ($required) { 't' } else { 'f' }); name = $name }
    $id = $script:next; $out["$id"] = [ordered]@{ V = $v; Id = $id }; $script:next++; $id
}
$script:next = $next
$inIds = foreach ($f in $inputs) { New-Decl $f.Name ([bool]$f.Required) }
$scenIds = foreach ($b in $buttons) {
    # Studio declares text-area outputs as not required even when the control is required on the outcome.
    $declIds = if ($b.Returns) { foreach ($f in $fields) { New-Decl $f.Name ($f.Required -and $f.Type -eq 'text' -and $b.Validate) } } else { @() }
    $id = $script:next; $script:next++
    $out["$id"] = [ordered]@{ V = [ordered]@{ _TYPENAME = $scenType; dataOutputs = $(if ($declIds) { @($declIds) -join ',' } else { ',' }); isEditCopy = 'f'; name = $b.Outcome; outputScenarioId = (New-Ulid) }; Id = $id }
    $id
}
$reg['inputs'] = if ($inIds) { @($inIds) -join ',' } else { ',' }
$reg['outputs'] = @($scenIds) -join ','
$dataBytes = Write-Store ($js.Serialize([DecisionsFormTree]::Unwrap($out)))

# ---------------------------------------------------------------- export wrapper
$d = $xml.DocumentElement
function Set-Node($name, $value) { $n = $d.SelectSingleNode($name); if ($n) { $n.InnerText = $value } }
Set-Node 'Name' $cfg['name']; Set-Node 'Id' $formId
Set-Node 'ParentFolderId' $folderId; Set-Node 'ParentFolderPath' $folderPath
if ($cfg['project']) { Set-Node 'ProjectId' $cfg['project']['id']; Set-Node 'ProjectName' $cfg['project']['name'] }
$stamp = [DateTimeOffset]::Now.ToString('yyyy-MM-ddTHH:mm:ss.fffffffzzz')
Set-Node 'ExportedOn' $stamp; Set-Node 'ModifiedOn' $stamp
Set-Node 'Size' "$($dataBytes.Length)"
Set-Node 'Data' ([Convert]::ToBase64String($dataBytes))
$settings = New-Object Xml.XmlWriterSettings; $settings.Indent = $true; $settings.Encoding = New-Object Text.UTF8Encoding($false)
$OutFile = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutFile)  # relative to PS location, not process dir
$w = [Xml.XmlWriter]::Create($OutFile, $settings); $xml.Save($w); $w.Close()
[pscustomobject]@{ File = $OutFile; FormId = $formId; Fields = $fields.Count; Buttons = $buttons.Count; Inputs = $inputs.Count; Folder = $folderPath }