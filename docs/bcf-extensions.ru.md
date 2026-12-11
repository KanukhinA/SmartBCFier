# Доработки BCF (Smart BCFier)

[English](bcf-extensions.md) | [Русский](bcf-extensions.ru.md)

← [README (RU)](../README.ru.md) · [Руководство](user-guide.ru.md)

Что Smart BCFier пишет **сверх** обычного [BCF-XML](https://github.com/buildingSMART/BCF-XML/tree/release_3_0/Documentation) и какие **дополнительные файлы** лежат в архиве `.bcf` / `.bcfzip`.

Чужие клиенты обычно пропускают неизвестные файлы и всё равно открывают отчёт. Viewpoint в схеме остаётся валидным для инструментов вроде BimCollab Zoom.

## Дополнительные файлы в архиве

| Путь в архиве | Зачем |
|---------------|--------|
| `{topic}/{viewpoint}.bcfv.sheetcam.xml` | Sidecar со ссылкой на план / разрез / лист Revit (`SheetCamera`) |
| `Documents/custom-fields.xml` | Пользовательские поля отчёта и оформление протокола |
| `Documents/tag-colors.xml` | Цвета статусов / типов / приоритетов / меток |
| `Documents/report-table.xml` | Состав и порядок колонок таблицы + высота миниатюр снимков |
| `documents.xml` (BCF 3.0) | Реестр документов в `Documents/` (в т.ч. custom-fields) |

Плюс обычное содержимое схемы: в `.bcfv` при необходимости пишутся `OrthogonalCamera` / `ClippingPlanes`, чтобы другие приложения открыли то же место в 3D.

---

## 1. Sidecar SheetCamera

**Зачем:** в BCF нет «открой этот план / разрез / лист Revit с тем же зумом». Если положить `SheetCamera` внутрь `.bcfv`, часть клиентов ломается (например BIMcollab Zoom считает viewpoint двумерным и не зумит 3D-камеру).

**Что пишем:**

- `.bcfv` — **только схема** (без элемента `SheetCamera`).
- Рядом sidecar: `{viewpointGuid}.bcfv.sheetcam.xml` (суффикс `.sheetcam.xml` к пути `.bcfv`).

Пример sidecar:

```xml
<?xml version="1.0"?>
<SheetCamera>
  <TopLeft><X>…</X><Y>…</Y><Z>…</Z></TopLeft>
  <BottomRight><X>…</X><Y>…</Y><Z>…</Z></BottomRight>
  <SheetID>123456</SheetID>
  <SheetName>Имя вида Revit</SheetName>
  <ViewKind>FloorPlan</ViewKind>
  <Elevation>12.5</Elevation>
</SheetCamera>
```

| Поле | Зачем |
|------|--------|
| `SheetID` / `SheetName` | Найти вид в проекте |
| `TopLeft` / `BottomRight` | Восстановить зум (метры, Project Base Point) |
| `ViewKind` | В другой модели: план → выбор по отметке; разрез → временный разрез |
| `Elevation` | Отметка плана (GenLevel) в метрах |

**Чтение:** подмешиваем из sidecar, если есть; старые BCF с `SheetCamera` внутри `.bcfv` по-прежнему открываются.

**UI:** клик по снимку открывает связанный 2D-вид, когда можно; **3D** восстанавливает только стандартную камеру и обрезку.

### Стандартная камера на планах / разрезах

Для плана, разреза, фасада и плана несущих дополнительно пишем схемные `OrthogonalCamera` и при наличии секущего диапазона — `ClippingPlanes`, чтобы BimCollab и другая модель Revit открыли то же место. Для листа / чертёжного вида — только sidecar.

---

## 2. `Documents/custom-fields.xml`

**Зачем:** в BCF нет полей уровня всего отчёта (шапка протокола). Класть их в `markup.bcf` нельзя без поломки совместимости.

**Что пишем:** `Documents/custom-fields.xml` в архиве. В BCF 3.0 файл также регистрируется в `documents.xml`.

Канонический вид:

```xml
<?xml version="1.0" encoding="utf-8"?>
<CustomFields>
  <Document Title="ПРОТОКОЛ №27 от 18.02.2026г."
            Subtitle="совещания по отделке объекта"
            ShowFieldBlocks="true"
            ShowRowNumbers="true"
            RowColorBy="TopicStatus" />
  <Report>
    <Field Id="a1b2c3" Name="Дата:">18.02.2026</Field>
    <Field Id="d4e5f6" Name="Время:">13:30</Field>
    <Field Id="7a8b9c" Name="Заказчик:" Section="Участники:">Иванов В.А., Петров И.В.</Field>
  </Report>
</CustomFields>
```

| Элемент / атрибут | Назначение |
|-------------------|------------|
| `<Document>` | Оформление протокола (необязателен) |
| `RowColorBy` | Цвет строк таблицы из оформления протокола: `TopicStatus`, `TopicType`, `Priority`, `Labels` (нет атрибута / пусто — выкл.). Пишется даже без пользовательских полей. Цвета значений — из Настроек / `tag-colors.xml` |
| `<Report>` | Контейнер полей отчёта |
| `<Field>` | Одно поле; текст элемента — значение |
| `Id` | Id в каталоге → актуальное имя из настроек |
| `Name` | Имя, если `Id` пуст или не найден |
| `Section` | Заголовок блока в протоколе |

Нужен хотя бы один из `Id` / `Name`.

**Чтение:** `*.xml` в `Documents/` (пропускаем `documents.xml`, `tag-colors.xml`, `report-table.xml`). Также принимаются:

- `<Field>` сразу под `<CustomFields>`;
- устаревшие поля внутри `<Topic>` (поднимаются на уровень отчёта);
- плоский «ключ — значение», например `<ProjectInfo><Дата>…</Дата></ProjectInfo>`.

Дубликаты по `Id` (или по `Name`) отбрасываются; ошибка разбора не ломает открытие. При сохранении пишется канонический `custom-fields.xml`; если полей нет и оформление дефолтное (в т.ч. `RowColorBy` выкл.) — файл удаляется. Только цвет строк / шапка без полей — файл всё равно сохраняется.

В интерфейсе: [Руководство — Пользовательские поля](user-guide.ru.md#пользовательские-поля).

---

## 3. `Documents/tag-colors.xml`

**Зачем:** в BCF `extensions.xml` только **имена** списков. Цвета чипов в UI брались из настроек пользователя и не ехали вместе с общим `.bcf`.

**Что пишем:** текущие цвета статусов, типов, приоритетов и меток.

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

**Чтение:** после слияния имён из `extensions.xml` (цвета известных имён сохраняются) накладываем списки из этого файла на сессию. Пустые/отсутствующие секции не трогаем. В `%LocalAppData%\BCFier\settings.config` ничего не пишем.

---

## 4. `Documents/report-table.xml`

**Зачем:** состав, **порядок** и видимость колонок, а также размер миниатюр жили только в глобальных настройках; при повторном открытии отчёта, сделанного Smart BCFier, раскладка таблицы не восстанавливалась.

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
  <!-- … остальные колонки; Order задаёт последовательность слева направо -->
</ReportTable>
```

| Атрибут | Смысл |
|---------|--------|
| `SnapshotMaxHeight` (на корне) | Высота миниатюры снимка в таблице (DIP, 48–400) |
| `Id` | Стабильный id колонки (нужен для нескольких колонок Comments) |
| `Kind` | Тип поля (`Title`, `Priority`, `Comments`, …) |
| `Visible` | Показывать ли колонку |
| `Order` | Порядок колонки слева направо (0, 1, 2, …); при чтении восстанавливается |
| `DisplayName` | Свой заголовок; пусто — локализованное имя по `Kind` / scope |
| `TextAlign` | `Left` / `Center` / `Right` |
| `CommentScope` / `CommentUser` / `CommentGroupId` | Фильтр колонок комментариев |
| `ShowCommentAuthor` / `ShowCommentDate` / `ShowCommentTime` | Формат строки комментария |

Колонки пишутся в XML уже отсортированными по `Order`. Оформление протокола (`<Document>`) по-прежнему в `custom-fields.xml`.

**Чтение:** применяем состав, порядок и видимость колонок к табличной вкладке этого BCF; если файла нет — глобальный дефолт пользователя. Неизвестные/новые `Kind` из приложения, которых ещё нет в файле, дополняются в конец. Ошибка разбора не ломает открытие.

---

## Совместимость

| Кто читает | Доп. файлы |
|------------|------------|
| Другие BCF-приложения | Игнорируют sidecar / неизвестный XML в Documents; камеру из `.bcfv` используют |
| Старые сборки / форки | Могли писать `SheetCamera` внутрь `.bcfv` — мы это ещё читаем; новые Documents XML пропускают |
| Smart BCFier (сейчас) | Пишет sidecar + `Documents/custom-fields.xml` + `tag-colors.xml` + `report-table.xml` |
