# Smart BCFier

**Language:** English · [Русский](./README.ru.md)

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Revit](https://img.shields.io/badge/Revit-2022%20%7C%202023%20%7C%202025%20%7C%202026-orange.svg)](docs/install.md)
[![BCF](https://img.shields.io/badge/BCF-2.1%20%2F%203.0-green.svg)](https://github.com/buildingSMART/BCF-XML)
[![Platform](https://img.shields.io/badge/platform-Windows-lightgrey.svg)](docs/install.md)
[![UI](https://img.shields.io/badge/UI-EN%20%7C%20RU-informational.svg)](docs/user-guide.md)

**Smart BCFier** is an Autodesk Revit add-in and a standalone Windows Viewer for [BCF](https://github.com/buildingSMART/BCF-XML) issue tracking. It is a maintained fork of [BCFier](https://github.com/teocomi/BCFier) (archived in 2024), updated for modern Revit and day-to-day coordination work.

In the UI the product appears as **BCF Issues** / **Замечания BCF**.

| | |
|---|---|
| **Revit** | 2022, 2023, 2025, 2026 |
| **Windows Viewer** | Edit BCF without Revit |
| **BCF** | Read 1.0–3.0 · write 2.1 or 3.0 |
| **Languages** | English, Russian |
| **Version** | 1.3.0 |

---

## Why Smart BCFier

- **Alive fork** — upstream BCFier is archived; this project keeps the Revit path and Windows Viewer going.
- **Modern Revit + BCF 3.0** — builds for 2022–2026; write BCF 2.1 or 3.0.
- **Meeting protocol workflow** — table view, report-level custom fields, export to Excel / HTML / PDF.
- **Plans & sections that travel** — Revit `SheetCamera` plus standard camera/clipping so other tools (e.g. BimCollab) still open the same place.
- **Linked models** — work with Revit links and select / highlight elements inside linked files.
- **Native Revit Element Ids** — show and match native Ids (not only IfcGuid / Id-in-name).
- **Quick BCF** — capture a screen region, annotate, create an issue in one flow.
- **RU / EN + Viewer** — localized UI; edit `.bcf` without installing Revit.
- **Optional BCF server** — sync and Google Sheets via any backend that matches the [open client contract](docs/BCF_SERVER_API.md). Local files work offline.

---

## Download

**Installer (recommended):** get the latest build from  
**[GitHub Releases](https://github.com/KanukhinA/SmartBcfier/releases/latest)**

Look for `SmartBCFier-*-Setup.exe`.

1. Close Revit if you install the add-in.
2. Run the Setup, choose language (EN/RU), then pick Revit year(s) and/or Windows Viewer.
3. In Revit open the **BCF Issues** ribbon panel.

Per-user install — no admin rights. Full steps, ZIP layout, shortcuts (VB / SS), and uninstall: **[Installation guide](docs/install.md)**.  
What changed between releases: **[Changelog](CHANGELOG.md)**.

---

## Features

### Common (Revit & Viewer)

- Create, open, save, merge `.bcf` / `.bcfzip`; open from Explorer into a chosen Revit; drag-and-drop onto the BCF panel; multiple tabs
- Topics: status, type, priority, labels, assignee, due date, description
- Viewpoints: snapshot, comments, component list; several snapshots per topic
- Card view and **table** view; author / status lists; BCF write version
- Report-level [custom fields](docs/user-guide.md#custom-fields); Excel / HTML / PDF export; Excel import

### Revit

- Snapshot from 3D; element links (host and **linked files**); section box → BCF clipping planes
- Plan / section / elevation: standard camera for other clients + Revit view link ([extensions](docs/bcf-extensions.md))
- Select / highlight by **native Element Id**, IfcGuid, or Id in the name; active-document filter; Z-up / Y-up / X-up
- **Quick BCF** — region capture and annotate

### Windows Viewer

- View and edit BCF without Revit
- Add viewpoints from image files (browse / drop)

Typical Revit flow and settings path (`%LocalAppData%\BCFier\settings.config`): see **[User guide](docs/user-guide.md)**.

---

## Documentation

| Doc | Audience |
|-----|----------|
| [Installation](docs/install.md) · [RU](docs/install.ru.md) | Download Setup / ZIP, install paths |
| [User guide](docs/user-guide.md) · [RU](docs/user-guide.ru.md) | Table mode, custom fields, export, Quick BCF |
| [BCF extensions](docs/bcf-extensions.md) · [RU](docs/bcf-extensions.ru.md) | Extra files we write: `.sheetcam.xml`, `Documents/custom-fields.xml` |
| [BCF Server API](docs/BCF_SERVER_API.md) · [RU](docs/BCF_SERVER_API.ru.md) | Backend integration contract |
| [Local Automation API (IPC)](docs/automation-api.md) · [RU](docs/automation-api.ru.md) | Named Pipe JSON protocol for MCP servers and scripts |
| [Build from source](docs/build.md) | Solution, configs, packaging |

---

## Build from source

```text
SmartBcfier.sln
```

Configurations: `R2022` | `R2023` | `R2025` | `R2026` | `Win`.  
Installed Autodesk Revit is required for Revit projects (API paths in `Directory.Build.props`).

```text
dotnet build Bcfier.Revit.Standalone -c R2025
dotnet build SmartBcfier.sln -c Win
```

Details: **[docs/build.md](docs/build.md)**.

---

## License

Smart BCFier is a free fork of [BCFier](https://github.com/teocomi/BCFier) (Matteo Cominetti) under **GNU GPL v3**.  
You must keep source available when you distribute; you may not close the fork and sell it as proprietary software. You may distribute freely (including charging for media or support) **if you comply with the GPL**.

Using it as a plug-in of non-free Autodesk Revit: [GPL FAQ: Plugins](https://www.gnu.org/licenses/gpl-faq.en.html#GPLPluginsInNF).

Copyright (c) 2013–2016 Matteo Cominetti  
Modifications: Copyright (c) Kanukhin Aleksandr

No warranty. Full text: [`LICENSE`](LICENSE). Third-party notices: [`NOTICE`](NOTICE).

Database icon for “Send to DB”: [Flaticon / Magnific](https://www.flaticon.com/free-icons/database).

**Quick BCF** (region capture and on-screen annotation) adapts UI patterns and code from **[Sitch](https://github.com/phalladar/Sitch)** (MIT) by [phalladar](https://github.com/phalladar). See also [`NOTICE`](NOTICE).

---

**Language:** English · [Русский](./README.ru.md)
