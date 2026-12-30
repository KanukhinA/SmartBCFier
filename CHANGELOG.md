# Changelog

All notable changes to Smart BCFier are documented here.  
**Language:** English · [Русский](./CHANGELOG.ru.md)

Format based on [Keep a Changelog](https://keepachangelog.com/). Versioning: `Major.Minor.Patch` (patch releases for day-to-day fixes and improvements).

## [1.3.0] — 2026-12-30

### Added

- Three-way merge when the open `.bcf` changes on disk, with a conflict dialog when the same field was edited in both copies. Open report tabs can be merged into one file.
- Issue sort: creation date, title, status, priority, or manual order. The choice is stored in `Documents/issue-order.xml`.
- Attach image: paste from the clipboard (Ctrl+V), drop a file, or browse; optional annotation before the snapshot is added.
- Copy, cut, and paste viewpoints between issues, including camera, selection, clipping, snapshot, and related comments.
- Local Automation API over a named pipe so scripts and MCP servers can talk to a running Revit session.
- Report card: **Document common fields** block for report-level custom fields.

### Changed

- Excel export keeps the snapshot slider size. If an issue does not fit Excel's row height, it continues on the next sheet rows. `CommentsAndSnapshot` writes each UI block as text plus its own snapshot.
- PDF export splits a tall comments-and-snapshots row across pages so later authors are not dropped.
- Snapshot, comment, and custom-field layout in the issue card and table.

### Fixed

- Excel export no longer shrinks a stack of snapshots to a few pixels, and pictures stay with their comments.

## [1.2.0] — 2026-12-28

### Added

- Manual **Save** next to Save as when autosave is off; **Ctrl+S** writes the current local report, including from text fields (Revit modeless window uses an HWND hook).
- Issue card: if Description, Labels, Attachments, or General comments are filled on any issue, that field stays outside **More** on every issue in the report.
- Table comments: click focuses the cell text; context menu copies the comment.

### Changed

- Table headers for Assigned to, Due date, and Author no longer end with a colon. Excel import still maps legacy `Author:` headers.
- Excel export fits snapshots to the cell, keeps aspect ratio, stacks comment images, and sizes rows/columns to the pictures.
- Table chrome: full-width header, rounded clip, fewer 1 px gaps at 125% DPI.
- Annotate on an existing capture uses round Save/Copy buttons.

### Fixed

- Issue card: description no longer clears when the field moves out of **More**.
- Report table: adding a snapshot grows the row instead of leaving a clipped row with a scrollbar.

## [1.1.2] — 2026-12-18

### Changed

- Windows Viewer: element Id and model view links are plain text; they no longer try to talk to Revit.

### Fixed

- Windows Viewer: unhandled UI errors are caught so the app stays open.
- Report table: deleting an issue now removes the row in place and preserves scroll position instead of jumping away.
- Report table: adding a new issue automatically scrolls to the new row and focuses the first editable field (Title / Description) for immediate input.

## [1.1.1] — 2026-12-14

### Fixed

- Report table UI freeze (infinite `DispatcherPriority.Loaded` loop starving input) when editing cells (Title, Status, Description, etc.) within the same row.
- `InvalidOperationException` in `VisualTreeHelper.GetParent` when right-clicking or clicking on `System.Windows.Documents.Run` inside tabs, table cells, or comments.

### Added

- Automatic `.bcf` / `.bcfzip` file association for Smart BCFier in Windows 10/11 (`ChangesAssociations=yes`, `OpenWithProgids`, `Applications`, `Capabilities`, `RegisteredApplications`) plus idempotent HKCU registration on startup.

## [1.1.0] — 2026-12-11

### Added

- `SmartBcfier.Open.exe` — open `.bcf` / `.bcfzip` from Explorer into a running Revit (IPC) or the Windows Viewer.
- Table mode: comment columns with scopes (all / user / group), title+snapshot and description+snapshot columns, per-column filter and sort.
- Report table layout persisted in the BCF (`Documents/report-table.xml`); protocol row coloring in `custom-fields.xml`.

### Changed

- Sheet / section viewpoint open and zoom for Revit plan/section views.
- Drop onto the already-open BCF panel (canvas drop removed to avoid mouse hitching).
- Viewpoint / comment UI and imaging path for table snapshots.

### Build

- `build/Package-Open.ps1`; installer packages Open helper and file associations.

## [1.0.26] — 2026-12-02

### Added

- Quick BCF ribbon icons as PNG assets (`QuickBcf16.png` / `QuickBcf32.png`).
- Rainbow color-wheel control in the Quick BCF toolbar (opens the system color dialog).

### Changed

- Quick BCF capture freezes only the monitor under the cursor; other screens stay usable.
- Annotate preview caches the committed layer and uses a cheaper draft path while drawing.
- Opening a BCF copies the archive to a local temp folder first (avoids hangs on OneDrive / Downloads locks).
- Tag colors / extensions from the file are applied on the UI thread after a background open.

### Removed

- Runtime `DrawingVisual` ribbon icon for Quick BCF.
- Duplicate / unused icon assets (`BCFierIcon*`, `BCF.ico`, leftover project copies); Standalone embeds PNGs linked from `Bcfier/Assets`.

### Build

- `build/Build-Installer.ps1` accepts `-SkipPackage` to compile Setup from existing `dist\` folders.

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

[1.3.0]: https://github.com/KanukhinA/SmartBCFier/releases/tag/v1.3.0
[1.2.0]: https://github.com/KanukhinA/SmartBCFier/releases/tag/v1.2.0
[1.1.2]: https://github.com/KanukhinA/SmartBCFier/releases/tag/v1.1.2
[1.1.1]: https://github.com/KanukhinA/SmartBCFier/releases/tag/v1.1.1
[1.1.0]: https://github.com/KanukhinA/SmartBcfier/releases/tag/v1.1.0
[1.0.26]: https://github.com/KanukhinA/SmartBcfier/releases/tag/v.1.0.26.0
[1.0.25]: https://github.com/KanukhinA/SmartBcfier/releases/tag/v.1.0.25.0
[1.0.24]: https://github.com/KanukhinA/SmartBcfier/releases/tag/v.1.0.24.0
