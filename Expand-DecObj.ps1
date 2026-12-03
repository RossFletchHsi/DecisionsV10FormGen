param([Parameter(Mandatory)][string]$Path, [Parameter(Mandatory)][string]$OutDir)
# Unpacks a Decisions .decObj: XML wrapper -> base64 Data -> "JsonStorage"+zip (recursively nested).
Add-Type -AssemblyName System.IO.Compression
$ErrorActionPreference = 'Stop'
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
