# User guide

[English](user-guide.md) | [Русский](user-guide.ru.md)

← [README](../README.md)

Settings file: `%LocalAppData%\BCFier\settings.config`.

## Typical Revit flow

1. Open the **BCF Issues** panel on the Revit ribbon.
2. Create or open a BCF file.
3. Add a topic or viewpoint from the current 3D view (snapshot, elements, section box).
4. Fill statuses and comments.
5. Save `.bcf` / `.bcfzip` and share — opening a viewpoint restores camera, section box, and selection.

From a plan, section, or elevation the file stores both a standard 3D camera (for other apps / models) and a Revit view link in a sidecar. Details: [BCF extensions](bcf-extensions.md) (extra files in the archive).

### Open a BCF from Explorer

Double-click a `.bcf` / `.bcfzip`, or use **Open in Revit / Открыть в Revit** in the context menu. `SmartBcfier.Open.exe` sends the file to a running Revit that has Smart BCFier loaded (if several Revit windows are open, pick one). With no Revit listening, the Windows Viewer opens when installed.

You can also drag a file onto the **already open** BCF panel. Drop onto the Revit canvas is not used (avoids system-wide mouse hitching when Revit is busy).

---

## Table mode

**Table** on the top bar switches between cards and a spreadsheet-like grid. Each topic is a row; BCF fields edit in cells.

### Columns

**Columns** opens visibility, order (drag-and-drop or Up / Down), custom header text, and alignment (left / center / right).

Each column header has **filter** (funnel) and **sort** (arrow), same pattern as other SP plugins: tick values and Apply; click sort again to flip direction. Excel / HTML / PDF / Sheets export uses the current filter and order.

Available columns: title, description, status, type, priority, assignee, stage, labels, due date, author & created, author & modified, index, GUID, snapshot, **description + snapshot**, **title + snapshot**, comments.

“+ snapshot” columns show all topic snapshots and an add-viewpoint control. Click a thumbnail to open it; in Revit that restores the view.

### Comment columns

You can add several comment columns with different scope:

| Scope | Cell content |
|-------|----------------|
| All | All comments on the topic |
| User | Comments by one author |
| Group | Comments by members of a named group |

Groups (name + members) are defined in the same dialog — e.g. contractor vs designer columns side by side.

### Rows

- **Add issue** — new row in the table.
- Right-click row → **Delete issue**.
- Topics without a camera viewpoint are highlighted — they will not open in the model.

---

## Custom fields

Report-level fields (not per topic): date, attendees, etc. for the protocol header.

1. **Catalog** — Settings: name + type (`Text` or `Date`). Names must be unique.
2. **On the report** — **Custom fields**: pick from the catalog (no duplicates).
3. **Values** — under the title in card mode; above the table / in **Layout** in table mode.
4. **In the protocol** — Excel / HTML / PDF put fields above the issue table, grouped by block.

On-disk format: [Documents/custom-fields.xml](bcf-extensions.md#2-documentscustom-fieldsxml).

---

## Export and import

### Excel

Export writes an `.xlsx` protocol: layout header, custom-field blocks, visible columns, wrapped text, embedded snapshots. Status, type, priority and label columns get dropdown lists from Settings. If row coloring is set in layout, Excel conditional formatting rules are written (not static fills).

Import (**Excel**) maps sheet → BCF fields (columns enabled in the table, plus title). Images in cells become topic snapshots.

### Meeting protocol (Excel / HTML / PDF)

1. Document title (up to two lines).
2. Custom-field blocks (label — value).
3. Issues table with snapshots.

**Layout** in table mode:

| Setting | Role |
|---------|------|
| Document title | First header line; empty → report name |
| Second title line | e.g. finishing coordination meeting |
| Show custom fields above table | Header blocks on/off |
| Row numbers | Sequential № |
| Table row color | Color whole rows by status / type / priority / labels (Settings colors); on-screen table and Excel / HTML / PDF |
| Header fields | Order, values, **Section** (group title, e.g. `Attendees:`) |

Header and fields are stored in `Documents/custom-fields.xml`.

---

## Quick BCF

Ribbon **Quick BCF** (default shortcut **SS**):

1. Capture a screen region.
2. Annotate (markup tools).
3. Add to the current issue list, a new list, or save / copy BCF (optionally with image).

---

## Windows Viewer

- Open and edit BCF without Revit.
- Add viewpoints from image files (browse or drag-and-drop).

---

## Optional BCF server

Local `.bcf` work needs no network. To sync with a compatible server or export to Google Sheets via that server, configure **Settings → BCF server**. Contract: [BCF Server API](BCF_SERVER_API.md).
