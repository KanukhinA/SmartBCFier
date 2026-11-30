# BCF Server API (контракт клиента Smart BCFier)

[English](BCF_SERVER_API.md) | [Русский](BCF_SERVER_API.ru.md)

← [README (RU)](../README.ru.md)

Smart BCFier полностью работает офлайн с локальными `.bcf` / `.bcfzip`.  
Опциональная **синхронизация с BCF-сервером** идёт на совместимый backend из **Настройки → Сервер BCF** (Base URL, логин, пароль). Плагин **не привязан к конкретному хосту**: подойдёт любой сервер по этому контракту.

Клиент: [`Bcfier/BcfServer/BcfServerClient.cs`](../Bcfier/BcfServer/BcfServerClient.cs).

Канон маршрутов и полей лежит в [английской версии](BCF_SERVER_API.md); ниже тот же смысл для русскоязычного интегратора.

## Быстрый старт (интеграторам)

1. **Сначала офлайн.** Создавайте / открывайте / сохраняйте `.bcf` без сервера.
2. В приложении: **Настройки → Сервер BCF** → адрес, логин, пароль → **Проверить подключение**.
3. **Отправить в БД** / **Открыть из БД** требуют расширений `/api/*` ниже (проекты, publish, список, export).
4. Живая синхронизация уже опубликованного отчёта: OAuth + buildingSMART **BCF-API 3.0** (topics / comments / viewpoints / events).
5. Google Sheets опционален и идёт **через сервер** (десктоп Google API не вызывает).

Минимум:

| Возможность | Что открывает |
|-------------|----------------|
| `POST /foundation/1.0/oauth2/token` + `/bcf/3.0/...` events | Фоновая синхронизация |
| `/api/projects`, publish, list, export | Отправить в БД / Открыть из БД |
| `/api/.../google-sheets` | Настройка Sheets и выгрузка |

## Аутентификация

Password grant (OAuth2 в стиле Foundation):

```http
POST /foundation/1.0/oauth2/token
Content-Type: application/x-www-form-urlencoded

grant_type=password&username=...&password=...
```

В ответе нужен `access_token`. Клиент шлёт:

```http
Authorization: Bearer <access_token>
```

### Заголовок клиента

На каждый запрос десктоп может добавить:

```http
X-Client-Windows-User: DOMAIN\username
```

(Windows-identity локального пользователя; для аудита на сервере.) Совместимый сервер может игнорировать или требовать заголовок.

## buildingSMART BCF-API 3.0

JSON в **snake_case**. База: `/bcf/3.0/`.

| Метод | Путь | Назначение |
|-------|------|------------|
| GET | `/bcf/3.0/projects` | Список BCF-проектов |
| GET | `/bcf/3.0/projects/{projectId}/topics` | Список topics |
| POST | `/bcf/3.0/projects/{projectId}/topics` | Создать topic |
| GET | `/bcf/3.0/projects/{projectId}/topics/{topicGuid}` | Получить topic |
| PUT | `/bcf/3.0/projects/{projectId}/topics/{topicGuid}` | Обновить (`409` = конфликт) |
| DELETE | `/bcf/3.0/projects/{projectId}/topics/{topicGuid}` | Удалить topic |
| GET/POST | `.../topics/{topicGuid}/comments` | Список / создать comments |
| GET/PUT/DELETE | `.../comments/{commentGuid}` | CRUD comment |
| GET/POST | `.../topics/{topicGuid}/viewpoints` | Список / создать viewpoints |
| GET/DELETE | `.../viewpoints/{viewpointGuid}` | Получить / удалить viewpoint |
| GET | `.../viewpoints/{viewpointGuid}/snapshot` | Байты снимка |
| GET | `/bcf/3.0/projects/{projectId}/topics/events` | События topics (sync) |
| GET | `/bcf/3.0/projects/{projectId}/topics/comments/events` | События comments |
| GET | `/bcf/3.0/projects/{projectId}/viewpoints/events` | События viewpoints |

У event-эндпоинтов опциональные query-параметры для инкрементального sync (см. `BcfServerClient` / `BcfServerSyncService`).

## Расширения сервера (`/api/*`)

JSON в **camelCase**. Маршруты **вне** открытой спецификации BCF-API 3.0; для «Отправить в БД», выбора проекта и Google Sheets их нужно реализовать.

| Метод | Путь | Назначение |
|-------|------|------------|
| GET | `/api/projects` | Проекты пользователя |
| GET | `/api/projects/{projectId}/models` | Модели проекта |
| GET | `/api/projects/{projectId}/bcf-files` | BCF-отчёты проекта |
| POST | `/api/projects/{projectId}/bcf-files/publish` | Multipart-загрузка BCF (`modelName`, опционально `bcfName`, `revitTitle`, `pathHash`, `centralModelGuid`, `file`) |
| GET | `/api/projects/{projectId}/my-role` | Роль пользователя в проекте |
| GET | `/api/bcf-files/{bcfFileId}/export` | Скачать BCF zip/blob |
| GET | `/api/projects/{projectId}/google-sheets` | Настройки Google Sheets |
| PUT | `/api/projects/{projectId}/google-sheets` | Сохранить SA JSON / enabled / папку Drive |
| POST | `/api/projects/{projectId}/google-sheets/test` | Проверка Sheets |
| POST | `/api/projects/{projectId}/google-sheets/test-drive` | Проверка Drive |
| GET | `/api/bcf-files/{bcfFileId}/google-sheets/link` | Связанная таблица |
| POST | `/api/bcf-files/{bcfFileId}/google-sheets/export` | Выгрузка протокола в Sheets |

### Роли (UI Google Sheets)

Клиент смотрит `my-role`, кто может вставить/менять JSON сервисного аккаунта (обычно Editor+ при первой настройке; дальше Moderator/Admin или тот, кто настроил). Точные имена ролей задаёт сервер; строки UI: Настройки → Google Sheets.

## Google Sheets / Drive

Плагин в Google API напрямую не ходит.  
JSON сервисного аккаунта вводят в настройках и хранят на сервере. ID таблицы и папки Drive клиент достаёт из обычных URL Google и шлёт в `/api/...`.

Чтобы выгрузка со снимками `=IMAGE(...)` работала, сервер должен:

1. Принимать и хранить JSON сервисного аккаунта.
2. Иметь доступ к таблице (расшарена на SA как Редактор).
3. Опционально заливать снимки в Shared Drive, где SA это Content manager.

## Настройка клиента

1. **Настройки → Сервер BCF**.
2. **Адрес сервера** (с `http://` / `https://` или без; клиент нормализует).
3. Логин и пароль; **Проверить подключение**.
4. Проект выбирается при отправке в БД или открытии из БД.
5. Интервал синхронизации (сек): опрос, пока открыт серверный отчёт.

Настройки: `%LocalAppData%\BCFier\settings.config` (пароль через DPAPI). Старые ключи `SpService*` при первом чтении переносятся на новые имена.

## Минимально совместимый сервер

| Возможность | Нужна для |
|-------------|-----------|
| OAuth + BCF 3.0 topics/comments/viewpoints/events | Живой sync опубликованного отчёта |
| `/api/projects`, publish, list, export | Отправить в БД / Открыть из БД |
| Маршруты Google Sheets `/api/...` | Опциональная выгрузка в Sheets |

Офлайн-правка BCF ничего из этого не требует.
