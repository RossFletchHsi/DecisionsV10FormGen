param([Parameter(Mandatory)][string]$SurfaceJsonPath)
# Prints the control tree of a Decisions v10 form surface (Newtonsoft JSON with $id/$type, FlexLayout).
Add-Type -AssemblyName System.Web.Extensions
$js = New-Object Web.Script.Serialization.JavaScriptSerializer
$js.MaxJsonLength = [int]::MaxValue
$s = $js.DeserializeObject([IO.File]::ReadAllText($SurfaceJsonPath))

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
