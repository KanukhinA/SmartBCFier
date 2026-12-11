param(
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$outDir = Join-Path $root "dist\Open"
$proj = Join-Path $root "Bcfier.Open\Bcfier.Open.csproj"

if (-not $SkipBuild) {
    Write-Host "Building SmartBcfier.Open (Win / net48)..."
    dotnet build $proj -c Win --nologo
    if ($LASTEXITCODE -ne 0) { throw "Build failed for Bcfier.Open" }
}

$exe = Join-Path $outDir "SmartBcfier.Open.exe"
if (-not (Test-Path $exe)) {
    throw "Missing $exe after build"
}

Write-Host "Open helper ready: $exe"
