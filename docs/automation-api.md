# Smart BCFier Local Automation API (IPC)

**Language:** English · [Русский](./automation-api.ru.md)

Smart BCFier exposes a local Windows **Named Pipe** inside each running Autodesk Revit session so external tools, scripts, and **MCP servers** (Python, Node.js, C#, PowerShell) can interact with Smart BCFier without re-implementing Revit camera math or fighting with unsaved UI state.

---

## 1. Transport & Discovery

| Property | Value |
|---|---|
| **Pipe name** | `\\.\pipe\SmartBcfier.Revit.<RevitPid>` |
| **Direction** | Duplex (`InOut` for JSON; write-only `Out` still supported for legacy `OPEN`) |
| **Framing** | **NDJSON** — 1 UTF-8 JSON line per request → 1 UTF-8 JSON line per response |
| **Protocol version** | `1` (`protocolVersion: 1`) |
| **Security** | Local machine only, current Windows user (`PipeOptions.CurrentUserOnly` on .NET 8+) |
| **Timeout** | `30s` waiting for Revit `ExternalEvent` execution (fails with `TIMEOUT` if a modal dialog blocks Revit) |

### Discovering running Revit instances

Enumerate running `Revit` processes and check whether `\\.\pipe\SmartBcfier.Revit.<pid>` exists, then send a `ping` command.

---

## 2. Request & Response Envelope

### Request (single line UTF-8 JSON + `\n`)

```json
{"cmd":"ping","id":"req-1"}
```

### Response (single line UTF-8 JSON + `\n`)

```json
{"ok":true,"id":"req-1","protocolVersion":1,"data":{...}}
```

On error:

```json
{"ok":false,"id":"req-1","protocolVersion":1,"errorCode":"DIRTY_UNSAVED","error":"Report has unsaved changes in Smart BCFier UI. Pass force=true to discard and reload."}
```

---

## 3. Commands

### `ping`

Returns Smart BCFier version, Revit version, active document/view info, and all currently open `.bcf` reports in the UI.

**Request:**
```json
{"cmd":"ping","id":"1"}
```

**Response `data`:**
```json
{
  "product": "Smart BCFier",
  "version": "1.2.3.0",
  "revitVersion": "Autodesk Revit 2025",
  "pid": 18420,
  "pipeName": "SmartBcfier.Revit.18420",
  "panelOpen": true,
  "activeDocument": {
    "title": "Project_AR",
    "pathName": "C:\\Models\\Project_AR.rvt",
    "activeViewName": "{3D}",
    "activeViewType": "ThreeD"
  },
  "openFiles": [
    {
      "path": "C:\\Reports\\Checklist.bcf",
      "filename": "Checklist",
      "dirty": false,
      "issueCount": 42
    }
  ],
  "commands": ["ping", "open_bcf", "reload_bcf", "capture_viewpoint", "open_viewpoint"]
}
```

---

### `open_bcf`

Opens Smart BCFier panel (if closed) and loads one or more `.bcf` / `.bcfzip` files.

**Request:**
```json
{"cmd":"open_bcf","id":"2","path":"C:\\Reports\\Checklist.bcf"}
```
Or multiple files:
```json
{"cmd":"open_bcf","id":"2","paths":["C:\\Reports\\A.bcf","C:\\Reports\\B.bcf"]}
```

**Response `data`:**
```json
{"openedPaths":["C:\\Reports\\Checklist.bcf"]}
```

---

### `reload_bcf`

Reloads an already-open `.bcf` report from disk so changes written externally by an MCP server or script immediately appear in Smart BCFier UI.

**Request:**
```json
{"cmd":"reload_bcf","id":"3","path":"C:\\Reports\\Checklist.bcf","force":false}
```

- If the file is **not** currently open in Smart BCFier UI: returns `{"ok":true,"data":{"reloaded":false,"wasOpen":false}}`.
- If the file **is** open and has unsaved edits in the UI and `force` is `false`: returns `errorCode: "DIRTY_UNSAVED"` (to prevent overwriting user edits).
- Pass `"force": true` to discard unsaved UI edits and reload from disk.

---

### `capture_viewpoint`

Captures the active Revit view using Smart BCFier's native viewpoint engine (`RevitView.GenerateViewpoint` + `Document.ExportImage`):
- Produces exact `OrthogonalCamera` / `PerspectiveCamera`, `<ClippingPlanes>` from `SectionBox`, `SheetCamera` for plans/sections, and `<Selection>` with `IfcGuid`, `AuthoringToolId`, and linked-model references.
- Exports `snapshot.png` via Revit `Document.ExportImage`.

**Request:**
```json
{
  "cmd": "capture_viewpoint",
  "id": "4",
  "outputDir": "C:\\Temp\\vp_01",
  "captureSnapshot": true,
  "pixelSize": 1500,
  "elements": [
    {"elementId": 412345, "linkInstanceId": 0},
    {"elementId": 987654, "linkInstanceId": 120045}
  ]
}
```

| Field | Required | Default | Description |
|---|---|---|---|
| `outputDir` | No | `%TEMP%\BCFier\automation\<guid>` | Directory where `viewpoint.bcfv` and `snapshot.png` are written |
| `captureSnapshot` | No | `true` | Export PNG via `Document.ExportImage` |
| `pixelSize` | No | `1500` | Export image size in pixels (`256`–`4096`) |
| `elements` | No | Current Revit selection | Explicit host (`linkInstanceId: 0`) or linked-model elements to attach to `<Selection>` |

**Response `data`:**
```json
{
  "viewpointGuid": "3b8e9a14-...",
  "bcfvPath": "C:\\Temp\\vp_01\\viewpoint.bcfv",
  "bcfvXml": "<?xml version=\"1.0\" encoding=\"utf-8\"?>...",
  "snapshotPath": "C:\\Temp\\vp_01\\snapshot.png",
  "cameraType": "OrthogonalCamera",
  "hasSheetCamera": false,
  "clippingPlaneCount": 6,
  "elementCount": 2,
  "viewName": "{3D}",
  "viewType": "ThreeD"
}
```

---

### `open_viewpoint`

Applies a BCF viewpoint in the active Revit document (navigates 3D camera / plan / section, selects elements, and optionally isolates them).

Provide **one** of:
1. `bcfvXml` — raw XML string of `viewpoint.bcfv`,
2. `bcfvPath` — path to a `viewpoint.bcfv` file on disk,
3. `path` + `topicGuid` + `viewpointGuid` — reference to a viewpoint in an already-open `.bcf` report.

**Request:**
```json
{
  "cmd": "open_viewpoint",
  "id": "5",
  "bcfvPath": "C:\\Temp\\vp_01\\viewpoint.bcfv",
  "isolate": true,
  "openMode": "associated"
}
```

`openMode`: `"associated"` (default — respects `SheetCamera` / plans / sections) or `"3d"` (force orthogonal 3D view).

---

## 4. Client Examples

### Python (no external dependencies)

```python
import json

def call_smart_bcfier(pid: int, payload: dict) -> dict:
    pipe_path = rf"\\.\pipe\SmartBcfier.Revit.{pid}"
    with open(pipe_path, "r+b", buffering=0) as pipe:
        pipe.write((json.dumps(payload) + "\n").encode("utf-8"))
        line = pipe.readline().decode("utf-8")
        return json.loads(line)

print(call_smart_bcfier(18420, {"cmd": "ping", "id": "1"}))
```

### PowerShell

```powershell
$pidRevit = (Get-Process Revit | Select-Object -First 1).Id
$pipe = New-Object System.IO.Pipes.NamedPipeClientStream(".", "SmartBcfier.Revit.$pidRevit", [System.IO.Pipes.PipeDirection]::InOut)
$pipe.Connect(2000)
$writer = New-Object System.IO.StreamWriter($pipe, (New-Object System.Text.UTF8Encoding($false)), 4096, $true)
$reader = New-Object System.IO.StreamReader($pipe, [System.Text.Encoding]::UTF8, $true, 4096, $true)
$writer.WriteLine('{"cmd":"ping","id":"1"}')
$writer.Flush()
$reader.ReadLine()
$pipe.Dispose()
```

---

## 5. Legacy `OPEN` Command

For backward compatibility with `SmartBcfier.Open.exe` (Windows `.bcf`/`.bcfzip` file association), sending plain text lines starting with `OPEN` followed by one file path per line continues to work without a JSON response.
