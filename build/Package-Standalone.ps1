param(
    [Parameter(Mandatory = $true)]
    [ValidateSet("R2022", "R2023", "R2025", "R2026")]
    [string]$Configuration,

    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root "dist\$Configuration"
$version = "1.0.0"
$versionFile = Join-Path $root "AssemblyVersionInfo.cs"
if (Test-Path $versionFile) {
    $m = Select-String -Path $versionFile -Pattern '^\s*\[assembly:\s*AssemblyVersion\("([^"]+)"\)\]' | Select-Object -First 1
    if ($m) { $version = $m.Matches[0].Groups[1].Value }
}

# net48 для R2022/R2023, net8.0-windows для R2025/R2026 (см. Directory.Build.props)
$tfm = if ($Configuration -in @("R2025", "R2026")) { "net8.0-windows" } else { "net48" }

if (-not $SkipBuild) {
    Write-Host "Building $Configuration ($tfm)..."
    # Только нужный TFM: для R2026 полный multi-target падает на отсутствующем net48
    $standaloneProj = Join-Path $root "Bcfier.Revit.Standalone\Bcfier.Revit.Standalone.csproj"
    dotnet build $standaloneProj -c $Configuration -f $tfm --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed for $Configuration ($tfm)" }
}

$standaloneBinCandidates = @(
    (Join-Path $root "Bcfier.Revit.Standalone\bin\$Configuration\$tfm"),
    (Join-Path $root "Bcfier.Revit.Standalone\bin\$Configuration")
)
$standaloneBin = $standaloneBinCandidates |
    Where-Object { Test-Path (Join-Path $_ "BCFier.Revit.Addin.dll") } |
    Select-Object -First 1
if (-not $standaloneBin) {
    throw "Output not found. Tried: $($standaloneBinCandidates -join '; ')"
}
Write-Host "Using output: $standaloneBin"

if (Test-Path $outDir) { Remove-Item $outDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $outDir | Out-Null

# Основные DLL / .addin
$required = @(
    "BCFier.Revit.Addin.dll",
    "Bcfier.Revit.dll",
    "Bcfier.dll",
    "BCFier.addin"
)
foreach ($name in $required) {
    $src = Join-Path $standaloneBin $name
    if (-not (Test-Path $src)) {
        # .addin лежит в проекте, даже если post-build не скопировал
        if ($name -eq "BCFier.addin") {
            $src = Join-Path $root "Bcfier.Revit.Standalone\BCFier.addin"
        }
    }
    if (-not (Test-Path $src)) { throw "Missing required file: $name" }
    Copy-Item $src (Join-Path $outDir $name) -Force
}

# Зависимости NuGet рядом со standalone
$depPatterns = @(
    "GongSolutions.Wpf.DragDrop.dll",
    "System.Configuration.ConfigurationManager.dll",
    "System.Security.Permissions.dll",
    "System.Security.AccessControl.dll",
    "System.Buffers.dll",
    "System.Memory.dll",
    "System.Numerics.Vectors.dll",
    "System.Runtime.CompilerServices.Unsafe.dll",
    "System.Threading.Tasks.Extensions.dll",
    "Microsoft.Bcl.AsyncInterfaces.dll",
    "BCFier.Revit.Addin.deps.json"
)
foreach ($pattern in $depPatterns) {
    Get-ChildItem $standaloneBin -Filter $pattern -ErrorAction SilentlyContinue |
        ForEach-Object { Copy-Item $_.FullName $outDir -Force }
}

# Локализация
$ru = Join-Path $standaloneBin "ru-RU"
if (Test-Path $ru) {
    Copy-Item $ru (Join-Path $outDir "ru-RU") -Recurse -Force
}

# Краткая инструкция для подрядчиков
$revitYear = $Configuration.Substring(1)
@"
Smart BCFier $version - standalone add-in for Revit $revitYear

Manual install:
1. Close Revit.
2. Copy all files from this folder to:
   %AppData%\Autodesk\Revit\Addins\$revitYear\
3. Start Revit - BCFier ribbon panel will appear.

Or run Install-Standalone.ps1 from this folder.
"@ | Set-Content -Path (Join-Path $outDir "README.txt") -Encoding UTF8

# Скрипт автоустановки в Addins
$installPs1 = @"
`$ErrorActionPreference = 'Stop'
`$src = `$PSScriptRoot
`$dest = Join-Path `$env:APPDATA "Autodesk\Revit\Addins\$revitYear"
New-Item -ItemType Directory -Force -Path `$dest | Out-Null
Copy-Item (Join-Path `$src '*') `$dest -Recurse -Force
Write-Host "Installed to `$dest"
Write-Host "Restart Revit to load BCFier."
"@
Set-Content -Path (Join-Path $outDir "Install-Standalone.ps1") -Value $installPs1 -Encoding UTF8

# ZIP для копирования
$zipPath = Join-Path $root "dist\SmartBCFier-$version-$Configuration.zip"
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($outDir, $zipPath)

Write-Host "Standalone package ready: $outDir"
Write-Host "Zip ready: $zipPath"
