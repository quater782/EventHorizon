param([switch]$PackageOnly)
$ErrorActionPreference='Stop'
Push-Location -LiteralPath $PSScriptRoot
try {
    if(-not $PackageOnly) {
        & .\build.ps1
        & .\test.ps1
    }
    $name='EventHorizon.exe'
    $sha=(Get-FileHash -LiteralPath $name -Algorithm SHA256).Hash
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $out=Join-Path $PSScriptRoot 'dist'
    New-Item -ItemType Directory -Force -Path $out | Out-Null
    $file=Join-Path $out 'EventHorizon.zip'
    $memory=[System.IO.MemoryStream]::new()
    try {
        $writer=[System.IO.Compression.ZipArchive]::new($memory,[System.IO.Compression.ZipArchiveMode]::Create,$true)
        try {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($writer,(Join-Path $PSScriptRoot $name),$name,[System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        } finally { $writer.Dispose() }
        $memory.Position=0
        $reader=[System.IO.Compression.ZipArchive]::new($memory,[System.IO.Compression.ZipArchiveMode]::Read,$true)
        try {
            if($reader.Entries.Count -ne 1 -or $reader.Entries[0].FullName -cne $name){throw 'Unexpected release contents'}
            $entry=$reader.Entries[0].Open()
            try { $inside=(Get-FileHash -InputStream $entry -Algorithm SHA256).Hash }
            finally { $entry.Dispose() }
            if($inside -ne $sha){throw 'Packaged executable mismatch'}
        } finally { $reader.Dispose() }
        [IO.File]::WriteAllBytes($file,$memory.ToArray())
    } finally { $memory.Dispose() }
    $report=[pscustomobject]@{archive=$file;only_entry=$name;exe_sha256=$sha;archive_sha256=(Get-FileHash -LiteralPath $file).Hash}
    New-Item -ItemType Directory -Force -Path evidence\current | Out-Null
    $report | ConvertTo-Json | Set-Content -LiteralPath evidence\current\package.json -Encoding utf8
    $report | Format-List
} finally { Pop-Location }
