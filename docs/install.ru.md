# Установка

[English](install.md) | [Русский](install.ru.md)

← [README (RU)](../README.ru.md)

## Скачать

Установщики и ZIP публикуются в **GitHub Releases** (папка `dist/` в git не хранится):

**[Последний релиз](https://github.com/KanukhinA/SmartBcfier/releases/latest)** · [Все релизы](https://github.com/KanukhinA/SmartBcfier/releases)

| Файл | Назначение |
|------|------------|
| `SmartBCFier-*-Setup.exe` | Рекомендуется: add-in Revit и/или Windows Viewer |
| `SmartBCFier-*-R20xx.zip` | Ручная установка add-in на один год Revit |

---

## Setup.exe (рекомендуется)

1. Закройте Revit, если ставите add-in (иначе `KeyboardShortcuts.xml` может не обновиться).
2. Запустите `SmartBCFier-*-Setup.exe`.
3. Выберите язык установки (**English** / **Русский**). Он же станет языком интерфейса add-in и Windows Viewer по умолчанию (ключ `Language` в `%LocalAppData%\BCFier\settings.config`). Потом его можно сменить в настройках.
4. Выберите компоненты:
   - Add-in for Autodesk Revit 2022 / 2023 / 2025 / 2026
   - **BCFier for Windows** (Viewer без Revit)
5. Опционально горячие клавиши (по умолчанию):
   - **VB:** панель «Замечания BCF»
   - **SS:** Quick BCF  
   Если клавиша занята, мастер предложит сменить нашу или переназначить чужую команду.
6. Revit: запустите Revit → лента **«Замечания BCF»**.  
   Viewer: меню «Пуск» (и опционально рабочий стол) → `BCFier.Win.exe`.

Установка **per-user**, права администратора не нужны.

| Компонент | Куда ставится |
|-----------|----------------|
| Revit add-in | `%AppData%\Autodesk\Revit\Addins\{год}\` |
| Windows Viewer | `%LocalAppData%\SmartBCFier\` |
| `SmartBcfier.Open.exe` | `%LocalAppData%\SmartBCFier\` (ассоциации `.bcf` / `.bcfzip` → открытие в Revit или Viewer) |

Исходник установщика: [`InnoSetup/SmartBcfier.iss`](../InnoSetup/SmartBcfier.iss).

---

## ZIP / вручную

1. Соберите пакеты скриптами `build/Package-Standalone.ps1` / `build/Build-Installer.ps1` или скачайте ZIP с Releases.
2. **Revit:** скопируйте содержимое `R20xx\` (или распакованный архив) в `%AppData%\Autodesk\Revit\Addins\{год}\` при закрытом Revit.
3. **Viewer:** скопируйте `Win\` в любую папку и запустите `BCFier.Win.exe`.

---

## Удаление

- После Setup: «Установка и удаление программ» / Apps & features.
- Вручную: удалите файлы add-in в `Addins\{год}\` и/или папку Viewer.

Настройки остаются в `%LocalAppData%\BCFier\settings.config`, пока вы их не удалите.
