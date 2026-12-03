<#
.SYNOPSIS
  Unpacks a Decisions .decObj export into readable files.

.DESCRIPTION
  Layers: XML wrapper -> base64 Data -> "JsonStorage"+zip (recursively nested).
  Writes:
    <OutDir>\root\JsonStorage.json   the raw store (registration, declarations, outcomes)
    <OutDir>\surface.json            the form surface (registration's jsonConfigData), if the export is a form
  Nested stores are expanded into *.store folders; embedded PNGs are saved as .png.

.EXAMPLE
  .\scripts\Expand-DecObj.ps1 -Path .\examples\LeaveRequestForm.decObj -OutDir .\output\LeaveRequest
  .\scripts\Show-FormTreeV10.ps1 -Path .\output\LeaveRequest\surface.json
#>
param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$OutDir)
Add-Type -AssemblyName System.IO.Compression, System.Web.Extensions
$ErrorActionPreference = 'Stop'
# Resolve against the PowerShell location (.NET file APIs would use the process directory instead).
$Path = (Resolve-Path -LiteralPath $Path).Path
$OutDir = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutDir)
New-Item -ItemType Directory -Force $OutDir | Out-Null
$prefix = [Text.Encoding]::ASCII.GetBytes('JsonStorage')

function Test-JsonStorageZip([byte[]]$b) {
    if ($b.Length -lt 15) { return $false }
    for ($i = 0; $i -lt 11; $i++) { if ($b[$i] -ne $prefix[$i]) { return $false } }
    return ($b[11] -eq 0x50 -and $b[12] -eq 0x4B)
}

function Expand-Store([byte[]]$b, [string]$dir) {
    New-Item -ItemType Directory -Force $dir | Out-Null
    $ms = New-Object IO.MemoryStream(, $b[11..($b.Length - 1)])
    $zip = New-Object IO.Compression.ZipArchive($ms)
    foreach ($e in $zip.Entries) {
        $m = New-Object IO.MemoryStream
        $s = $e.Open(); $s.CopyTo($m); $s.Close()
        $bytes = $m.ToArray()
        "{0}\{1}  {2} bytes  (compressed {3})" -f $dir.Substring($OutDir.Length), $e.FullName, $bytes.Length, $e.CompressedLength
        if (Test-JsonStorageZip $bytes) {
            Expand-Store $bytes (Join-Path $dir "$($e.FullName).store")
        } elseif ($bytes.Length -gt 4 -and $bytes[0] -eq 0x89 -and $bytes[1] -eq 0x50) {
            [IO.File]::WriteAllBytes((Join-Path $dir "$($e.FullName).png"), $bytes)
        } else {
            [IO.File]::WriteAllBytes((Join-Path $dir "$($e.FullName).json"), $bytes)
        }
    }
}

[xml]$x = [IO.File]::ReadAllText($Path)
$data = $x.DocumentElement.SelectSingleNode('Data').InnerText
Expand-Store ([Convert]::FromBase64String($data)) (Join-Path $OutDir 'root')

# Pull the form surface out of the registration so Show-FormTreeV10 can read it directly.
$storeFile = Join-Path $OutDir 'root\JsonStorage.json'
if (Test-Path -LiteralPath $storeFile) {
    $js = New-Object Web.Script.Serialization.JavaScriptSerializer; $js.MaxJsonLength = [int]::MaxValue
    $store = $js.DeserializeObject([IO.File]::ReadAllText($storeFile))
    $reg = $null
    if ($store -is [Collections.IDictionary] -and $store.ContainsKey('0')) { $reg = $store["$($store['0']['V']['topObject'])"]['V'] }
    if ($reg -and $reg.ContainsKey('jsonConfigData') -and $reg['jsonConfigData']) {
        $surfaceFile = Join-Path $OutDir 'surface.json'
        [IO.File]::WriteAllText($surfaceFile, $reg['jsonConfigData'], (New-Object Text.UTF8Encoding($false)))
        "\surface.json  form surface ($($reg['entityName']))"
    }
}
