$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$toolRoot = $PSScriptRoot
$releasePath = Join-Path $toolRoot 'release'
$distPath = Join-Path $toolRoot 'dist'
$exePath = Join-Path $releasePath 'Codex-Fast模式一键开启.exe'
$usagePath = Join-Path $releasePath '使用说明.txt'

if (-not (Test-Path -LiteralPath $exePath)) {
    throw 'Release executable not found. Run build.ps1 first.'
}

New-Item -ItemType Directory -Path $distPath -Force | Out-Null
$zipPath = Join-Path $distPath 'Codex-Fast模式一键开启-Windows-v1.4.0.zip'

$fs = [System.IO.File]::Open($zipPath, [System.IO.FileMode]::Create, [System.IO.FileAccess]::Write)
try {
    $archive = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
    try {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $exePath, 'Codex-Fast模式一键开启.exe', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        if (Test-Path -LiteralPath $usagePath) {
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $usagePath, '使用说明.txt', [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    } finally {
        $archive.Dispose()
    }
} finally {
    $fs.Dispose()
}

Get-Item -LiteralPath $zipPath | Select-Object Name, Length, LastWriteTime
