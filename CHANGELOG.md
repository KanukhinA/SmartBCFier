# Changelog

All notable changes to Smart BCFier are documented here.  
**Language:** English · [Русский](./CHANGELOG.ru.md)

Format based on [Keep a Changelog](https://keepachangelog.com/). Versioning: `Major.Minor.Patch` (patch releases for day-to-day fixes and improvements).

## [1.0.25] — 2026-12-01

### Added

- Setup language choice (EN/RU); the same choice becomes the default UI language for the Revit add-in and Windows Viewer.
- Quick BCF crop resize handles after capture (annotations stay glued to the image).
- Excel protocol export: dropdown lists for status, type, priority, and labels from Settings.
- Excel protocol export: row coloring from the layout as real conditional formatting (not static fills).
- Smart BCFier teal icon for the installer and the app.

### Changed

- Quick BCF is a separate ribbon button so the `SS` shortcut works reliably in Revit.
- Keyboard shortcuts are stored for both Latin and Russian layouts (`VB`/`ми`, `SS`/`ыы`).
- Installer shortcut script uses correct CommandIds and clears legacy / conflicting `KeyboardShortcuts.xml` entries.
- Faster region selection in Quick BCF (lighter dim overlay, fewer redundant redraws).

### Fixed

- Applying keyboard shortcuts from the installer under PowerShell 5.1.
- Keyboard-shortcut reassign field layout in the Setup wizard.

## [1.0.24] — 2026-11-30

### Added

- First public release of Smart BCFier (Revit 2022 / 2023 / 2025 / 2026 add-in, Windows Viewer, Setup installer).

[1.0.25]: https://github.com/KanukhinA/SmartBcfier/releases
[1.0.24]: https://github.com/KanukhinA/SmartBcfier/releases/tag/v.1.0.24.0
