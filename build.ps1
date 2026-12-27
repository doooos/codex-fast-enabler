$ErrorActionPreference = 'Stop'
$toolRoot = $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $compiler)) {
    throw 'Cannot find the built-in .NET Framework 4.x C# compiler (csc.exe).'
}

$releasePath = Join-Path $toolRoot 'release'
New-Item -ItemType Directory -Path $releasePath -Force | Out-Null

$sourceFiles = @(Get-ChildItem -LiteralPath (Join-Path $toolRoot 'src') -Filter '*.cs' -File |
    Sort-Object Name | ForEach-Object { $_.FullName })

$outputExe = Join-Path $releasePath 'Codex-Fast模式一键开启.exe'

& $compiler /nologo /target:winexe /platform:anycpu /optimize+ /utf8output /codepage:65001 `
    /reference:System.Drawing.dll /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    "/win32manifest:$(Join-Path $toolRoot 'app.manifest')" `
    "/out:$outputExe" @sourceFiles

if ($LASTEXITCODE -ne 0) {
    throw 'Build failed.'
}

$usageTxt = Join-Path $toolRoot '使用说明.txt'
if (Test-Path -LiteralPath $usageTxt) {
    Copy-Item -LiteralPath $usageTxt -Destination $releasePath -Force
}

Get-Item -LiteralPath $outputExe | Select-Object Name, Length, LastWriteTime
