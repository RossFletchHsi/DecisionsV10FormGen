<#
.SYNOPSIS
  Prints the control tree of a Decisions v10 form (Newtonsoft JSON with $id/$type, FlexLayout).
.PARAMETER Path
  A .decObj form export, or a surface.json written by Expand-DecObj.ps1.
.EXAMPLE
  .\scripts\Show-FormTreeV10.ps1 -Path .\examples\LeaveRequestForm.decObj
#>
param([Parameter(Mandatory)][Alias('SurfaceJsonPath')][string]$Path)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression, System.Web.Extensions
$js = New-Object Web.Script.Serialization.JavaScriptSerializer
$js.MaxJsonLength = [int]::MaxValue
$Path = (Resolve-Path -LiteralPath $Path).Path
if ([IO.Path]::GetExtension($Path) -eq '.decObj') {
    [xml]$x = [IO.File]::ReadAllText($Path)
    $b = [Convert]::FromBase64String($x.DocumentElement.SelectSingleNode('Data').InnerText)
    $z = New-Object IO.Compression.ZipArchive((New-Object IO.MemoryStream(, $b[11..($b.Length - 1)])))
    $store = $js.DeserializeObject((New-Object IO.StreamReader($z.GetEntry('JsonStorage').Open())).ReadToEnd())
    $surfaceText = $store["$($store['0']['V']['topObject'])"]['V']['jsonConfigData']
    if (-not $surfaceText) { throw "$Path is not a form export (no jsonConfigData)" }
} else {
    $surfaceText = [IO.File]::ReadAllText($Path)
}
$s = $js.DeserializeObject($surfaceText)

function Show-Node($n, [int]$depth, [string]$info) {
    $type = (($n['$type'] -split ',')[0] -split '\.')[-1]
    $extra = @()
    foreach ($p in 'Text', 'DataName', 'OutcomePathName', 'FlexColumns', 'Columns') { if ($n.ContainsKey($p) -and "$($n[$p])" -ne '') { $extra += "$p=$($n[$p])" } }
    foreach ($p in 'InitiallyVisibleSource', 'InitiallyEnabledSource') { if ($n.ContainsKey($p) -and "$($n[$p])" -ne '0') { $extra += "$p=$($n[$p])" } }
    $text = $extra -join ' | '
    if ($text.Length -gt 120) { $text = $text.Substring(0, 120) + '...' }
    ('  ' * $depth) + "[$($n['$id'])] $type $info  '$($n['ComponentName'])'  $text"
    if ($n.ContainsKey('ChildrenInfo') -and $n['ChildrenInfo']) {
        foreach ($ci in $n['ChildrenInfo']) {
            $child = $null; $meta = @()
            foreach ($k in $ci.Keys) {
                if ($ci[$k] -is [Collections.IDictionary] -and $ci[$k].ContainsKey('$type') -and $ci[$k]['$type'] -match 'Silverdark|Decisions\.') { if (-not $child -and $ci[$k].ContainsKey('ComponentName')) { $child = $ci[$k] } }
                elseif ($ci[$k] -isnot [Collections.IDictionary] -and $k -ne '$id' -and $k -ne '$type') { $meta += "$k=$($ci[$k])" }
            }
            if ($child) { Show-Node $child ($depth + 1) ("{" + ($meta -join ',') + "}") } else { ('  ' * ($depth + 1)) + "?? ChildrenInfo keys: " + ($ci.Keys -join ',') }
        }
    }
}
Show-Node $s['RootContainer'] 0 ''
