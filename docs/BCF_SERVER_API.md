# BCF Server API (Smart BCFier client contract)

[English](BCF_SERVER_API.md) | [Русский](BCF_SERVER_API.ru.md)

← [README](../README.md)

Smart BCFier can work fully offline with local `.bcf` / `.bcfzip` files.  
Optional **BCF server sync** talks to a compatible backend configured in **Settings → BCF server** (Base URL, login, password). The plugin is **not tied to a specific vendor host** — any server that implements this contract can be used.

Client implementation: [`Bcfier/BcfServer/BcfServerClient.cs`](../Bcfier/BcfServer/BcfServerClient.cs).

## Quick start (integrators)

1. **Offline first** — create/open/save `.bcf` without any server.
2. In the app: **Settings → BCF server** → Base URL, login, password → **Test connection**.
3. **Send to DB** / **Open from DB** need the `/api/*` extensions below (projects, publish, list, export).
4. Live sync of an already published report needs OAuth + buildingSMART **BCF-API 3.0** topics / comments / viewpoints / events.
5. Google Sheets is optional and **server-mediated** (no Google calls from the desktop client).

Minimal checklist:

| Capability | Unlocks |
|------------|---------|
| `POST /foundation/1.0/oauth2/token` + `/bcf/3.0/...` events | Background sync |
| `/api/projects`, publish, list, export | Send to DB / Open from DB |
| `/api/.../google-sheets` | Sheets admin + export |

## Authentication

Password grant (Foundation-style OAuth2):

```http
POST /foundation/1.0/oauth2/token
Content-Type: application/x-www-form-urlencoded

grant_type=password&username=...&password=...
```

Successful response must include `access_token`. The client sends:

```http
Authorization: Bearer <access_token>
```

### Client identity header

On every request the desktop client may add:

```http
X-Client-Windows-User: DOMAIN\username
```

(Windows identity of the local user; for audit on the server.) Compatible servers may ignore or enforce this header.

## buildingSMART BCF-API 3.0

JSON uses **snake_case**. Base path: `/bcf/3.0/`.

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/bcf/3.0/projects` | List BCF projects |
| GET | `/bcf/3.0/projects/{projectId}/topics` | List topics |
| POST | `/bcf/3.0/projects/{projectId}/topics` | Create topic |
| GET | `/bcf/3.0/projects/{projectId}/topics/{topicGuid}` | Get topic |
| PUT | `/bcf/3.0/projects/{projectId}/topics/{topicGuid}` | Update topic (`409` = conflict) |
| DELETE | `/bcf/3.0/projects/{projectId}/topics/{topicGuid}` | Delete topic |
| GET/POST | `.../topics/{topicGuid}/comments` | List / create comments |
| GET/PUT/DELETE | `.../comments/{commentGuid}` | Comment CRUD |
| GET/POST | `.../topics/{topicGuid}/viewpoints` | List / create viewpoints |
| GET/DELETE | `.../viewpoints/{viewpointGuid}` | Viewpoint get / delete |
| GET | `.../viewpoints/{viewpointGuid}/snapshot` | Snapshot bytes |
| GET | `/bcf/3.0/projects/{projectId}/topics/events` | Topic events (sync) |
| GET | `/bcf/3.0/projects/{projectId}/topics/comments/events` | Comment events |
| GET | `/bcf/3.0/projects/{projectId}/viewpoints/events` | Viewpoint events |

Event endpoints accept optional query parameters used by the client for incremental sync (see `BcfServerClient` / `BcfServerSyncService`).

## Server extensions (`/api/*`)

JSON uses **camelCase**. These routes are **beyond** the open BCF-API 3.0 spec; a compatible backend must implement them for “Send to DB”, project pickers, and Google Sheets export.

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/api/projects` | Projects available to the user |
| GET | `/api/projects/{projectId}/models` | Models in a project |
| GET | `/api/projects/{projectId}/bcf-files` | BCF reports stored for the project |
| POST | `/api/projects/{projectId}/bcf-files/publish` | Multipart upload of a BCF file (`modelName`, optional `bcfName`, `revitTitle`, `pathHash`, `centralModelGuid`, `file`) |
| GET | `/api/projects/{projectId}/my-role` | Current user role in the project |
| GET | `/api/bcf-files/{bcfFileId}/export` | Download BCF zip/blob for a stored report |
| GET | `/api/projects/{projectId}/google-sheets` | Google Sheets settings for the project |
| PUT | `/api/projects/{projectId}/google-sheets` | Save SA JSON / enabled / Drive folder |
| POST | `/api/projects/{projectId}/google-sheets/test` | Test Sheets credentials |
| POST | `/api/projects/{projectId}/google-sheets/test-drive` | Test Drive folder access |
| GET | `/api/bcf-files/{bcfFileId}/google-sheets/link` | Linked spreadsheet for a BCF file |
| POST | `/api/bcf-files/{bcfFileId}/google-sheets/export` | Export protocol rows to Sheets |

### Roles (Google Sheets admin UI)

The client uses `my-role` to decide who may paste/change the service account JSON (typically Editor+ for first setup; later Moderator/Admin or the original configurator). Exact role names are server-defined; see UI strings under Settings → Google Sheets.

## Google Sheets / Drive

The **desktop plugin never calls Google APIs directly**.  
Service account JSON is entered in Settings and stored **on the server**. Spreadsheet and Drive folder IDs are parsed from normal Google URLs by the client and sent to `/api/...`.

To support export with snapshot `=IMAGE(...)` cells, the server must:

1. Accept and store a Google service account JSON.
2. Access the target spreadsheet (shared with the SA as Editor).
3. Optionally upload snapshots to a Shared Drive folder where the SA is Content manager.

## Configuring the client

1. Open **Settings → BCF server**.
2. Set **Server address** (Base URL, with or without `http://` / `https://`).
3. Enter login and password; use **Test connection**.
4. Project is chosen when sending a report to the database or opening from DB.
5. Sync interval (seconds) controls the background poll when a server-backed report is open.

Settings are stored under `%LocalAppData%\BCFier\settings.config` (password via DPAPI). Legacy keys `SpService*` are migrated automatically on first load after upgrade.

## Minimal compatible server

| Capability | Required for |
|------------|----------------|
| OAuth token + BCF 3.0 topics/comments/viewpoints/events | Live sync of an already published report |
| `/api/projects`, publish, list, export | Send to DB / Open from DB |
| Google Sheets `/api/...` routes | Optional Sheets export |

Offline BCF editing does not require any of the above.
