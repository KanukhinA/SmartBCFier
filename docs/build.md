# Build from source

← [README](../README.md) · [Installation](install.md)

## Solution

**File:** `SmartBcfier.sln`

| Project | Role |
|---------|------|
| `Bcfier` | Core: BCF I/O, WPF UI, localization |
| `Bcfier.Revit` | Revit integration |
| `Bcfier.Revit.Standalone` | Add-in (ribbon + `.addin`) |
| `Bcfier.Win` | Windows Viewer |
| `tests/Bcfier.Tests` | Tests |

**Configurations:** `R2022` | `R2023` | `R2025` | `R2026` | `Win`.

Revit projects need an installed Autodesk Revit (API paths in `Directory.Build.props`).

## Revit add-in

1. Open `SmartBcfier.sln` in Visual Studio.
2. Select a Revit-year configuration.
3. Build. Output stays under `bin\R{year}\{tfm}\` (Revit may stay open).
4. By default nothing is copied to Addins — use Addin Manager against `bin`, or deploy once:

```text
dotnet build Bcfier.Revit.Standalone -c R2023 -p:DeployToRevit=true
```

Optional packaging script after a release build: `dist\R{year}\Install-Standalone.ps1` (created by the package script, not stored in git).

## Windows Viewer

```text
dotnet build SmartBcfier.sln -c Win
```

Output: `dist\Win\BCFier.Win.exe`.

## Installer / ZIP

```text
build/Package-Standalone.ps1   # per-year ZIP + folder under dist\
build/Package-Open.ps1         # SmartBcfier.Open.exe → dist/Open\ (Explorer → Revit IPC)
build/Build-Installer.ps1      # InnoSetup → SmartBCFier-*-Setup.exe
```

Publish artifacts via [GitHub Releases](https://github.com/KanukhinA/SmartBcfier/releases). Do not commit `dist/`.

## Debug

Set the matching `revit.exe` as the startup program for the Revit configuration you are debugging.

## Optional external copy

Copying build output into another plugin tree is off by default. Enable only when needed:

```text
-p:CopyToExternalPlugin=true -p:ExternalPluginRoot=...
```

See `Directory.Build.targets`.
