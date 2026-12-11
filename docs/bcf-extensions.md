# BCF extensions (Smart BCFier)

[English](bcf-extensions.md) | [Русский](bcf-extensions.ru.md)

← [README](../README.md) · [User guide](user-guide.md)

What Smart BCFier stores **beyond** plain [BCF-XML](https://github.com/buildingSMART/BCF-XML/tree/release_3_0/Documentation), and which **extra files** appear inside the `.bcf` / `.bcfzip` archive.

Other clients usually ignore unknown files and still open the report. Smart BCFier keeps schema viewpoints valid for tools like BimCollab Zoom.

## Extra files in the archive

| Path in archive | Role |
|-----------------|------|
| `{topic}/{viewpoint}.bcfv.sheetcam.xml` | Sidecar with Revit plan/section/sheet link (`SheetCamera`) |
| `Documents/custom-fields.xml` | Report-level custom fields + protocol layout |
| `Documents/tag-colors.xml` | Colors for statuses / types / priorities / labels |
| `Documents/report-table.xml` | Table column set **and order** + snapshot thumbnail height |
| `documents.xml` (BCF 3.0) | Registers documents under `Documents/` (incl. custom-fields) |

Plus normal schema content: `.bcfv` with `OrthogonalCamera` / `ClippingPlanes` where needed so other apps open the same place in 3D.

---

## 1. SheetCamera sidecar

**Why:** BCF has no “open this Revit plan / section / sheet with the same zoom”. Putting `SheetCamera` inside `.bcfv` breaks some clients (e.g. BIMcollab Zoom treats the viewpoint as 2D and skips the 3D camera).

**What we write:**

- `.bcfv` — **schema only** (no `SheetCamera` element).
- Sidecar next to it: `{viewpointGuid}.bcfv.sheetcam.xml` (suffix `.sheetcam.xml` after the `.bcfv` path).

Example sidecar:

```xml
<?xml version="1.0"?>
<SheetCamera>
  <TopLeft><X>…</X><Y>…</Y><Z>…</Z></TopLeft>
  <BottomRight><X>…</X><Y>…</Y><Z>…</Z></BottomRight>
  <SheetID>123456</SheetID>
  <SheetName>Revit view name</SheetName>
  <ViewKind>FloorPlan</ViewKind>
  <Elevation>12.5</Elevation>
</SheetCamera>
```

| Field | Why |
|-------|-----|
| `SheetID` / `SheetName` | Find the view in the project |
| `TopLeft` / `BottomRight` | Restore zoom (meters, Project Base Point) |
| `ViewKind` | Other model: plan → level picker; section → temporary section |
| `Elevation` | Plan level (GenLevel) in meters |

**Read:** attach from sidecar if present; still accept legacy BCFs that embedded `SheetCamera` inside `.bcfv`.

**UI:** snapshot click opens the associated 2D view when possible; **3D** restores standard camera/clipping only.

### Standard camera with plans / sections

For floor plan, section, elevation, and structural plan we also write schema `OrthogonalCamera` and, when a crop range exists, `ClippingPlanes`, so BimCollab and other Revit models open the same place. Sheet / drafting views get the sidecar only.

---

## 2. `Documents/custom-fields.xml`

**Why:** BCF has no report-level fields (meeting protocol header). Putting them in `markup.bcf` would break compatibility.

**What we write:** `Documents/custom-fields.xml` inside the archive. On BCF 3.0 it is also listed in `documents.xml`.

Canonical form:

```xml
<?xml version="1.0" encoding="utf-8"?>
<CustomFields>
  <Document Title="PROTOCOL No.27 dated 18.02.2026"
            Subtitle="finishing coordination meeting"
            ShowFieldBlocks="true"
            ShowRowNumbers="true"
            RowColorBy="TopicStatus" />
  <Report>
    <Field Id="a1b2c3" Name="Date:">18.02.2026</Field>
    <Field Id="d4e5f6" Name="Time:">13:30</Field>
    <Field Id="7a8b9c" Name="Client:" Section="Attendees:">Ivanov V.A., Petrov I.V.</Field>
  </Report>
</CustomFields>
```

| Element / attribute | Role |
|---------------------|------|
| `<Document>` | Protocol layout (optional) |
| `RowColorBy` | Table row coloring from protocol layout: `TopicStatus`, `TopicType`, `Priority`, `Labels` (omit / empty = off). Written even when there are no custom fields. Value colors come from Settings / `tag-colors.xml` |
| `<Report>` | Report field container |
| `<Field>` | One field; element text = value |
| `Id` | Catalog id → current name from settings |
| `Name` | Fallback if `Id` empty / missing |
| `Section` | Block title in the protocol |

At least one of `Id` / `Name` is required.

**Read:** `*.xml` under `Documents/` (skips `documents.xml`, `tag-colors.xml`, `report-table.xml`). Also accepts:

- `<Field>` directly under `<CustomFields>`;
- legacy fields under `<Topic>` (lifted to report level);
- flat key–value roots, e.g. `<ProjectInfo><Date>…</Date></ProjectInfo>`.

Duplicates by `Id` (or `Name`) are dropped; parse errors do not block opening. Save writes canonical `custom-fields.xml`; if there are no fields and layout is default (including `RowColorBy` off), the file is removed. Row color / header alone still keeps the file.

UI: [User guide — Custom fields](user-guide.md#custom-fields).

---

## 3. `Documents/tag-colors.xml`

**Why:** BCF `extensions.xml` stores list **names** only. Color chips in the UI come from user settings and would not travel with a shared `.bcf`.

**What we write:** current session colors for statuses, types, priorities, and labels.

```xml
<?xml version="1.0" encoding="utf-8"?>
<TagColors>
  <Statuses>
    <Item Name="Open" Color="#22C55E" />
  </Statuses>
  <Types>...</Types>
  <Priorities>...</Priorities>
  <Labels>...</Labels>
</TagColors>
```

**Read:** after `extensions.xml` names are merged (colors of known names kept), overlay lists from this file onto the session. Missing/empty sections are left as-is. Does not rewrite `%LocalAppData%\BCFier\settings.config`.

---

## 4. `Documents/report-table.xml`

**Why:** column **set**, **order**, visibility, and snapshot thumbnail size lived only in global settings; reopening a report created by Smart BCFier did not restore the table layout.

```xml
<?xml version="1.0" encoding="utf-8"?>
<ReportTable SnapshotMaxHeight="320">
  <Column Id="a1b2c3..." Kind="Priority" Visible="true" Order="0"
          DisplayName="" TextAlign="Left"
          CommentScope="All" CommentUser="" CommentGroupId=""
          ShowCommentAuthor="true" ShowCommentDate="true" ShowCommentTime="false" />
  <Column Id="d4e5f6..." Kind="Title" Visible="true" Order="1"
          DisplayName="" TextAlign="Left"
          CommentScope="All" CommentUser="" CommentGroupId=""
          ShowCommentAuthor="true" ShowCommentDate="true" ShowCommentTime="false" />
  <!-- … remaining columns; Order is left-to-right sequence -->
</ReportTable>
```

| Attribute | Meaning |
|-----------|---------|
| `SnapshotMaxHeight` (on root) | Snapshot thumbnail height in the table (DIP, 48–400) |
| `Id` | Stable column id (needed for multiple Comments columns) |
| `Kind` | Field type (`Title`, `Priority`, `Comments`, …) |
| `Visible` | Whether the column is shown |
| `Order` | Left-to-right column order (0, 1, 2, …); restored on read |
| `DisplayName` | Custom header; empty → localized name from `Kind` / scope |
| `TextAlign` | `Left` / `Center` / `Right` |
| `CommentScope` / `CommentUser` / `CommentGroupId` | Comment-column filter |
| `ShowCommentAuthor` / `ShowCommentDate` / `ShowCommentTime` | Comment line format |

Columns are written already sorted by `Order`. Protocol chrome (`<Document>` title/subtitle/flags) stays in `custom-fields.xml`.

**Read:** applies column set, order, and visibility to that BCF tab’s table; if the file is missing, the user’s global column defaults are used. Unknown/new app `Kind`s not yet in the file are appended at the end. Parse errors do not block opening.

---

## Compatibility summary

| Consumer | Extra files |
|----------|-------------|
| Other BCF apps | Ignore sidecars / unknown Documents XML; still use camera in `.bcfv` |
| Older Smart BCFier / forks | May have had `SheetCamera` inside `.bcfv` — we still read that; ignore new Documents XML |
| Smart BCFier (current) | Writes sidecar + `Documents/custom-fields.xml` + `tag-colors.xml` + `report-table.xml` |
