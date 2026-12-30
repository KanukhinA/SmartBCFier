# Smart BCFier

**Язык:** [English](./README.md) · Русский

[![License: GPL v3](https://img.shields.io/badge/License-GPLv3-blue.svg)](LICENSE)
[![Revit](https://img.shields.io/badge/Revit-2022%20%7C%202023%20%7C%202025%20%7C%202026-orange.svg)](docs/install.ru.md)
[![BCF](https://img.shields.io/badge/BCF-2.1%20%2F%203.0-green.svg)](https://github.com/buildingSMART/BCF-XML)
[![Platform](https://img.shields.io/badge/platform-Windows-lightgrey.svg)](docs/install.ru.md)
[![UI](https://img.shields.io/badge/UI-EN%20%7C%20RU-informational.svg)](docs/user-guide.ru.md)

**Smart BCFier** это плагин Autodesk Revit и автономный Windows Viewer для замечаний в формате [BCF](https://github.com/buildingSMART/BCF-XML). Форк [BCFier](https://github.com/teocomi/BCFier) (в архиве с 2024): актуальные версии Revit и правки под ежедневную работу с замечаниями.

В интерфейсе продукт называется **«Замечания BCF»** / **BCF Issues**.

| | |
|---|---|
| **Revit** | 2022, 2023, 2025, 2026 |
| **Windows Viewer** | Правка BCF без Revit |
| **BCF** | Чтение 1.0–3.0 · запись 2.1 или 3.0 |
| **Языки** | русский, английский |
| **Версия** | 1.3.0 |

---

## Зачем Smart BCFier

- **Живой форк.** Исходный BCFier в архиве; здесь продолжаются Revit и Windows Viewer.
- **Современный Revit и BCF 3.0.** Сборки 2022–2026; пишем BCF 2.1 или 3.0.
- **Протокол совещания.** Таблица, поля шапки отчёта, экспорт в Excel / HTML / PDF.
- **Планы и разрезы «уезжают».** `SheetCamera` для Revit плюс стандартная камера и обрезка, чтобы то же место открывалось в других клиентах (например BimCollab).
- **Связанные файлы.** Работаем со связями Revit и выбираем / выделяем элементы внутри связанных моделей.
- **Нативные Id элементов Revit.** Показываем и сопоставляем Element Id (не только IfcGuid / Id в имени).
- **Quick BCF.** Область экрана → аннотации → замечание одним потоком.
- **RU / EN и Viewer.** Локализованный интерфейс; правим `.bcf` без установки Revit.
- **Опциональный BCF-сервер.** Синхронизация и Google Sheets через любой backend по [открытому контракту](docs/BCF_SERVER_API.ru.md). Локальные файлы работают без сети.

---

## Скачать

Установщик (рекомендуется): свежая сборка на  
[GitHub Releases](https://github.com/KanukhinA/SmartBcfier/releases/latest)

Файл: `SmartBCFier-*-Setup.exe`.

1. Закройте Revit, если ставите add-in.
2. Запустите Setup, выберите язык (EN/RU), затем год(ы) Revit и/или Windows Viewer.
3. В Revit откройте панель **«Замечания BCF»**.

Установка per-user, права администратора не нужны. Подробности, ZIP, горячие клавиши (VB / SS), удаление: **[Установка](docs/install.ru.md)**.  
Что менялось между релизами: **[Журнал изменений](CHANGELOG.ru.md)**.

---

## Возможности

### Общие (Revit и Viewer)

- Создаём, открываем, сохраняем и объединяем `.bcf` / `.bcfzip`; открываем из Проводника в выбранный Revit; тянем файлы на панель BCF; держим несколько вкладок
- Заполняем статус, тип, приоритет, метки, исполнителя, срок, описание
- Смотрим снимки, комментарии, компоненты; добавляем несколько снимков на замечание
- Переключаем карточки и **таблицу**; настраиваем списки авторов / статусов и версию записи BCF
- Ведём [пользовательские поля](docs/user-guide.ru.md#пользовательские-поля) отчёта; выгружаем в Excel / HTML / PDF; импортируем из Excel

### Revit

- Снимок с 3D; привязка элементов (хост и **связанные файлы**); section box → плоскости обрезки BCF
- План / разрез / фасад: стандартная камера для чужих клиентов + ссылка на вид Revit ([доработки BCF](docs/bcf-extensions.ru.md))
- Выбор / выделение по **нативному Element Id**, IfcGuid или Id в имени; фильтр активного документа; Z-up / Y-up / X-up
- **Quick BCF:** захват области и аннотации

### Windows Viewer

- Просмотр и правка BCF без Revit
- Виды из файлов изображений (Browse / drag-and-drop)

Типичный сценарий и путь настроек (`%LocalAppData%\BCFier\settings.config`): **[Руководство](docs/user-guide.ru.md)**.

---

## Документация

| Документ | Для кого |
|----------|----------|
| [Установка](docs/install.ru.md) · [EN](docs/install.md) | Setup / ZIP, пути |
| [Руководство](docs/user-guide.ru.md) · [EN](docs/user-guide.md) | Таблица, поля, экспорт, Quick BCF |
| [Доработки BCF](docs/bcf-extensions.ru.md) · [EN](docs/bcf-extensions.md) | Доп. файлы в архиве: `.sheetcam.xml`, `Documents/custom-fields.xml` |
| [BCF Server API](docs/BCF_SERVER_API.ru.md) · [EN](docs/BCF_SERVER_API.md) | Контракт для backend |
| [Automation API (IPC)](docs/automation-api.ru.md) · [EN](docs/automation-api.md) | Локальный Named Pipe JSON-протокол для MCP и скриптов |
| [Сборка](docs/build.md) | Solution, конфигурации, пакеты (EN) |

---

## Сборка из исходников

```text
SmartBcfier.sln
```

Конфигурации: `R2022` | `R2023` | `R2025` | `R2026` | `Win`.  
Для Revit-проектов нужен установленный Autodesk Revit (пути к API в `Directory.Build.props`).

```text
dotnet build Bcfier.Revit.Standalone -c R2025
dotnet build SmartBcfier.sln -c Win
```

Подробности: **[docs/build.md](docs/build.md)**.

---

## Лицензия

Smart BCFier это свободный форк [BCFier](https://github.com/teocomi/BCFier) (Matteo Cominetti) под **GNU GPL v3**.  
При распространении исходники должны оставаться открытыми; закрывать форк и продавать его как проприетарный продукт нельзя. Бесплатное (и платное за носитель или поддержку) распространение допустимо **при соблюдении GPL**.

Как плагин Autodesk Revit и GPL: [FAQ FSF](https://www.gnu.org/licenses/gpl-faq.en.html#GPLPluginsInNF).

Copyright (c) 2013–2016 Matteo Cominetti  
Доработки: Copyright (c) Kanukhin A. (Канухин Александр)

Без гарантий. Текст: [`LICENSE`](LICENSE). Атрибуция: [`NOTICE`](NOTICE).

Иконка БД для «Отправить в БД»: [Flaticon / Magnific](https://www.flaticon.com/free-icons/database).

**Quick BCF** (захват области и аннотации на экране) опирается на UI-паттерны и код из **[Sitch](https://github.com/phalladar/Sitch)** (MIT), автор [phalladar](https://github.com/phalladar). См. также [`NOTICE`](NOTICE).

---

**Язык:** [English](./README.md) · Русский
