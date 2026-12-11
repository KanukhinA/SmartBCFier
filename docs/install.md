# Installation

[English](install.md) | [Русский](install.ru.md)

← [README](../README.md)

## Download

Installers and ZIPs are published on **GitHub Releases** (the `dist/` folder is not kept in git):

**[Latest release](https://github.com/KanukhinA/SmartBcfier/releases/latest)** · [All releases](https://github.com/KanukhinA/SmartBcfier/releases)

| Asset | Use |
|-------|-----|
| `SmartBCFier-*-Setup.exe` | Recommended: Revit add-in and/or Windows Viewer |
| `SmartBCFier-*-R20xx.zip` | Manual copy of the add-in for one Revit year |

---

## Setup.exe (recommended)

1. Close Revit if you install the add-in (otherwise `KeyboardShortcuts.xml` may not update).
2. Run `SmartBCFier-*-Setup.exe`.
3. Choose setup language (**English** / **Русский**). The same choice becomes the default UI language for the Revit add-in and the Windows Viewer (`Language` in `%LocalAppData%\BCFier\settings.config`). You can change it later in Settings.
4. Choose components:
   - Add-in for Autodesk Revit 2022 / 2023 / 2025 / 2026
   - **BCFier for Windows** (Viewer without Revit)
5. Optional keyboard shortcuts (defaults):
   - **VB** — BCF Issues panel
   - **SS** — Quick BCF  
   If a key is taken, the wizard lets you change ours or reassign the other command.
6. Revit: start Revit → ribbon panel **BCF Issues** / **Замечания BCF**.  
   Viewer: Start menu (and optional desktop) → `BCFier.Win.exe`.

Install is **per-user** — no administrator rights.

| Component | Location |
|-----------|----------|
| Revit add-in | `%AppData%\Autodesk\Revit\Addins\{year}\` |
| Windows Viewer | `%LocalAppData%\SmartBCFier\` |
| `SmartBcfier.Open.exe` | `%LocalAppData%\SmartBCFier\` (`.bcf` / `.bcfzip` associations → open in Revit or Viewer) |

InnoSetup source: [`InnoSetup/SmartBcfier.iss`](../InnoSetup/SmartBcfier.iss).

---

## ZIP / manual install

1. Build packages with `build/Package-Standalone.ps1` / `build/Build-Installer.ps1`, or download a release ZIP.
2. **Revit:** copy the contents of `R20xx\` (or the unzipped archive) into `%AppData%\Autodesk\Revit\Addins\{year}\` with Revit closed.
3. **Viewer:** copy `Win\` anywhere and run `BCFier.Win.exe`.

---

## Uninstall

- After Setup: Windows **Apps & features** / «Установка и удаление программ».
- Manual: delete the add-in files under `Addins\{year}\` and/or the Viewer folder.

Settings stay in `%LocalAppData%\BCFier\settings.config` until you remove them.
