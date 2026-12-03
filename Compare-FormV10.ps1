param([Parameter(Mandatory)][string]$A, [Parameter(Mandatory)][string]$B, [int]$Max = 60)
# Structural diff of two v10 form exports (registration + surface). ULIDs are masked so only real differences show.
Add-Type -AssemblyName System.IO.Compression, System.Web.Extensions
$js = New-Object Web.Script.Serialization.JavaScriptSerializer; $js.MaxJsonLength = [int]::MaxValue
function Read-Form($path) {
    [xml]$x = [IO.File]::ReadAllText((Resolve-Path -LiteralPath $path).Path)
    $b = [Convert]::FromBase64String($x.DocumentElement.SelectSingleNode('Data').InnerText)
    $z = New-Object IO.Compression.ZipArchive((New-Object IO.MemoryStream(, $b[11..($b.Length - 1)])))
    $store = (New-Object IO.StreamReader($z.GetEntry('JsonStorage').Open())).ReadToEnd()
    $mask = { param($t) [regex]::Replace($t, '\b[0-9A-HJKMNP-TV-Z]{26}\b', 'ULID') }
    $o = $js.DeserializeObject((& $mask $store))
    $reg = $o["$($o['0']['V']['topObject'])"]['V']
    $surfaceText = $reg['jsonConfigData']; $reg['jsonConfigData'] = '(surface)'
    # registration: flatten declarations by name so numbering doesn't matter
    $decl = @{}
    foreach ($k in $o.Keys) { $v = $o[$k]['V']; if ($v['_TYPENAME'] -like '*OutputScenario*') { $decl["outcome:$($v['name'])"] = (($v['dataOutputs'] -split ',' | ? { $_ } | % { $d = $o[$_]['V']; "$($d['name'])/$($d['dataType'])/req=$($d['isRequired'])" }) -join '; ') } }
    $decl['inputs'] = (($reg['inputs'] -split ',' | ? { $_ } | % { $d = $o[$_]['V']; "$($d['name'])/$($d['dataType'])/req=$($d['isRequired'])" }) -join '; ')
    @{ Xml = $x.DocumentElement; Reg = $reg; Decl = $decl; Surface = $js.DeserializeObject($surfaceText); Refs = ([regex]::Matches($surfaceText, '"\$ref"')).Count; Ids = ([regex]::Matches($surfaceText, '"\$id"')).Count }
}
$script:diffs = New-Object Collections.Generic.List[string]
function Compare-Node($a, $b, [string]$path) {
    if ($script:diffs.Count -ge $Max) { return }
    if ($a -is [Collections.IDictionary] -and $b -is [Collections.IDictionary]) {
        foreach ($k in ($a.Keys + $b.Keys | Sort-Object -Unique)) {
            if (-not $a.ContainsKey($k)) { $script:diffs.Add("$path.$k : only in B") }
            elseif (-not $b.ContainsKey($k)) { $script:diffs.Add("$path.$k : only in A") }
            else { Compare-Node $a[$k] $b[$k] "$path.$k" }
        }
    } elseif ($a -is [Array] -and $b -is [Array]) {
        if ($a.Length -ne $b.Length) { $script:diffs.Add("$path : length $($a.Length) vs $($b.Length)") }
        for ($i = 0; $i -lt [math]::Min($a.Length, $b.Length); $i++) { Compare-Node $a[$i] $b[$i] "$path[$i]" }
    } elseif (($a -is [Array]) -ne ($b -is [Array]) -or ($a -is [Collections.IDictionary]) -ne ($b -is [Collections.IDictionary]) -or (($null -eq $a) -ne ($null -eq $b))) {
        $script:diffs.Add("$path : type $(if ($null -eq $a) { 'null' } else { $a.GetType().Name }) -> $(if ($null -eq $b) { 'null' } else { $b.GetType().Name })")
    } elseif ("$a" -cne "$b") { $script:diffs.Add("$path : '$a' -> '$b'") }
}
$fa = Read-Form $A; $fb = Read-Form $B
"surface `$id/`$ref counts: A $($fa.Ids)/$($fa.Refs)   B $($fb.Ids)/$($fb.Refs)"
Compare-Node $fa.Surface $fb.Surface 'surface'
Compare-Node $fa.Reg $fb.Reg 'registration'
Compare-Node $fa.Decl $fb.Decl 'declarations'
foreach ($n in 'Name', 'ParentFolderId', 'ParentFolderPath', 'ShortTypeName', 'TypeName', 'PlatformVersion', 'ProjectId', 'ProjectName') { if ($fa.Xml.$n -ne $fb.Xml.$n) { $script:diffs.Add("xml.$n : '$($fa.Xml.$n)' -> '$($fb.Xml.$n)'") } }
"differences: $($script:diffs.Count)$(if ($script:diffs.Count -ge $Max) { ' (truncated)' })"
$script:diffs
