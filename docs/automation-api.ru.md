# Локальный Automation API Smart BCFier (IPC)

**Язык:** [English](./automation-api.md) · Русский

Smart BCFier поднимает локальный Windows **Named Pipe** внутри каждой запущенной сессии Autodesk Revit, чтобы внешние утилиты, скрипты и **MCP-серверы** (Python, Node.js, C#, PowerShell) могли управлять Smart BCFier без дублирования математики камер Revit и без конфликта с несохранёнными правками в UI.

---

## 1. Транспорт и обнаружение

| Параметр | Значение |
|---|---|
| **Имя канала** | `\\.\pipe\SmartBcfier.Revit.<RevitPid>` |
| **Направление** | Дуплекс (`InOut` для JSON; односторонний `Out` сохраняется для устаревшей команды `OPEN`) |
| **Формат** | **NDJSON** — 1 строка UTF-8 JSON на запрос → 1 строка UTF-8 JSON в ответ |
| **Версия протокола** | `1` (`protocolVersion: 1`) |
| **Безопасность** | Только локальная машина и текущий пользователь Windows (`PipeOptions.CurrentUserOnly` в .NET 8+) |
| **Таймаут** | `30 сек` на выполнение `ExternalEvent` в Revit (ошибка `TIMEOUT`, если Revit заблокирован модальным окном) |

### Поиск запущенных сессий Revit

Переберите процессы `Revit`, проверьте наличие канала `\\.\pipe\SmartBcfier.Revit.<pid>` и отправьте команду `ping`.

---

## 2. Формат запроса и ответа

### Запрос (одна строка UTF-8 JSON + `\n`)

```json
{"cmd":"ping","id":"req-1"}
```

### Ответ (одна строка UTF-8 JSON + `\n`)

```json
{"ok":true,"id":"req-1","protocolVersion":1,"data":{...}}
```

При ошибке:

```json
{"ok":false,"id":"req-1","protocolVersion":1,"errorCode":"DIRTY_UNSAVED","error":"Report has unsaved changes in Smart BCFier UI. Pass force=true to discard and reload."}
```

---

## 3. Команды

### `ping`

Возвращает версию Smart BCFier, версию Revit, активный документ/вид и список всех открытых в панели отчётов `.bcf`.

**Запрос:**
```json
{"cmd":"ping","id":"1"}
```

**Ответ `data`:**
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

Открывает панель Smart BCFier (если закрыта) и загружает один или несколько `.bcf` / `.bcfzip` файлов.

**Запрос:**
```json
{"cmd":"open_bcf","id":"2","path":"C:\\Reports\\Checklist.bcf"}
```
Или несколько файлов:
```json
{"cmd":"open_bcf","id":"2","paths":["C:\\Reports\\A.bcf","C:\\Reports\\B.bcf"]}
```

**Ответ `data`:**
```json
{"openedPaths":["C:\\Reports\\Checklist.bcf"]}
```

---

### `reload_bcf`

Перечитывает уже открытый в панели отчёт `.bcf` с диска, чтобы изменения, записанные MCP-сервером или внешним скриптом, сразу отобразились в интерфейсе Smart BCFier.

**Запрос:**
```json
{"cmd":"reload_bcf","id":"3","path":"C:\\Reports\\Checklist.bcf","force":false}
```

- Если файл **не открыт** в панели: вернёт `{"ok":true,"data":{"reloaded":false,"wasOpen":false}}`.
- Если файл **открыт** и в UI есть несохранённые правки при `force: false`: вернёт `errorCode: "DIRTY_UNSAVED"`, чтобы не потерять правки пользователя.
- Передайте `"force": true`, чтобы сбросить несохранённые правки UI и перечитать файл с диска.

---

### `capture_viewpoint`

Снимает точку обзора активного вида Revit штатным движком Smart BCFier (`RevitView.GenerateViewpoint` + `Document.ExportImage`):
- Генерирует точные `OrthogonalCamera` / `PerspectiveCamera`, `<ClippingPlanes>` из `SectionBox`, `SheetCamera` для планов/разрезов и `<Selection>` с `IfcGuid`, `AuthoringToolId` и привязкой к связанным файлам.
- Экспортирует `snapshot.png` через `Document.ExportImage`.

**Запрос:**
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

| Поле | Обязательно | По умолчанию | Описание |
|---|---|---|---|
| `outputDir` | Нет | `%TEMP%\BCFier\automation\<guid>` | Папка для сохранения `viewpoint.bcfv` и `snapshot.png` |
| `captureSnapshot` | Нет | `true` | Экспортировать PNG через `Document.ExportImage` |
| `pixelSize` | Нет | `1500` | Размер снимка в пикселях (`256`–`4096`) |
| `elements` | Нет | Текущий Selection Revit | Явный список элементов хоста (`linkInstanceId: 0`) и связанных файлов для `<Selection>` |

**Ответ `data`:**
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

Применяет точку обзора BCF в активной модели Revit (наводит 3D-камеру / план / разрез, выделяет элементы и при необходимости изолирует их).

Передайте **один** из вариантов:
1. `bcfvXml` — содержимое `viewpoint.bcfv` строкой XML,
2. `bcfvPath` — путь к файлу `viewpoint.bcfv` на диске,
3. `path` + `topicGuid` + `viewpointGuid` — ссылка на точку обзора в уже открытом `.bcf`.

**Запрос:**
```json
{
  "cmd": "open_viewpoint",
  "id": "5",
  "bcfvPath": "C:\\Temp\\vp_01\\viewpoint.bcfv",
  "isolate": true,
  "openMode": "associated"
}
```

`openMode`: `"associated"` (по умолчанию — с учётом `SheetCamera` / планов / разрезов) или `"3d"` (принудительный ортогональный 3D-вид).

---

## 4. Примеры клиентов

### Python (без сторонних зависимостей)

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

## 5. Обратная совместимость (`OPEN`)

Для совместимости с `SmartBcfier.Open.exe` (ассоциация `.bcf` / `.bcfzip` в Проводнике Windows) текстовая команда `OPEN`, за которой построчно идут пути к файлам, продолжает работать в прежнем формате без JSON-ответа.
