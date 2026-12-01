#Requires -Version 5.1
<#
.SYNOPSIS
  Adds Smart BCFier keyboard shortcuts into Revit KeyboardShortcuts.xml files.

.DESCRIPTION
  Default: VB = Замечания BCF, SS = Quick BCF.
  Frees conflicting keys (optionally reassigns the previous owner to another shortcut).
  Writes CommandIds for both RU and EN ribbon panel titles (locale-stable button names).
#>
[CmdletBinding()]
param(
    # Один или несколько годов. Из Inno/ -File удобнее CSV: -Years "2022,2023,2025"
    [Parameter(Mandatory = $true)]
    [string[]] $Years,

    [string] $BcfShortcut = 'VB',
    [string] $QuickShortcut = 'SS',

    # "CommandId=NEWKEY" или "CommandId=" (пусто = только освободить). Несколько через ';':
    # -Reassign "id1=;id2=QQ"
    [string[]] $Reassign = @(),

    # Куда писать итог/ошибку для MsgBox установщика
    [string] $ResultLog = '',

    [switch] $WhatIf
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# -File не разбивает -Years 2022,2023 на массив — нормализуем CSV сами
$Years = @(
    $Years |
        ForEach-Object { $_ -split '[,;]+' } |
        ForEach-Object { $_.Trim() } |
        Where-Object { $_ }
)
if ($Years.Count -eq 0) { throw 'Years is empty' }

$Reassign = @(
    $Reassign |
        ForEach-Object { $_ -split ';' } |
        ForEach-Object { $_.Trim() } |
        Where-Object { $_ }
)

function Write-ResultLog([string] $text) {
    if ([string]::IsNullOrWhiteSpace($ResultLog)) { return }
    $dir = Split-Path -Parent $ResultLog
    if ($dir -and -not (Test-Path -LiteralPath $dir)) {
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
    }
    Set-Content -LiteralPath $ResultLog -Value $text -Encoding UTF8
}

# QWERTY → ЙЦУКЕН (как в KeyboardShortcuts.xml Revit: VB#ми, SS#ыы)
$script:LatinToRu = @{
    'Q' = 'й'; 'W' = 'ц'; 'E' = 'у'; 'R' = 'к'; 'T' = 'е'; 'Y' = 'н'; 'U' = 'г'; 'I' = 'ш'; 'O' = 'щ'; 'P' = 'з'
    'A' = 'ф'; 'S' = 'ы'; 'D' = 'в'; 'F' = 'а'; 'G' = 'п'; 'H' = 'р'; 'J' = 'о'; 'K' = 'л'; 'L' = 'д'
    'Z' = 'я'; 'X' = 'ч'; 'C' = 'с'; 'V' = 'м'; 'B' = 'и'; 'N' = 'т'; 'M' = 'ь'
}

function Normalize-Shortcut([string] $s) {
    if ($null -eq $s) { return '' }
    $s = ($s.Trim() -replace '\s+', '')
    if (-not $s) { return '' }
    $chars = $s.ToCharArray()
    for ($i = 0; $i -lt $chars.Length; $i++) {
        $c = $chars[$i]
        if ($c -ge 'a' -and $c -le 'z') {
            $chars[$i] = [char]::ToUpperInvariant($c)
        }
        elseif ([int][char]$c -ge 0x0400 -and [int][char]$c -le 0x04FF) {
            # Revit хранит кириллические хоткеи в нижнем регистре (ми, ыы)
            $chars[$i] = [char]::ToLowerInvariant($c)
        }
    }
    return -join $chars
}

function Get-CyrillicLayoutTwin([string] $shortcut) {
    $shortcut = Normalize-Shortcut $shortcut
    if (-not $shortcut) { return '' }
    # Только простые буквенно-цифровые хоткеи без модификаторов (VB, SS, DI…)
    if ($shortcut -notmatch '^[A-Z0-9]+$') { return '' }
    $chars = New-Object System.Collections.Generic.List[char]
    foreach ($ch in $shortcut.ToCharArray()) {
        $key = [string]$ch
        if ($script:LatinToRu.ContainsKey($key)) {
            [void]$chars.Add([char]$script:LatinToRu[$key])
        }
        elseif ($ch -ge '0' -and $ch -le '9') {
            [void]$chars.Add($ch)
        }
        else {
            return ''
        }
    }
    return -join $chars.ToArray()
}

# Латиница + кириллический дубль на тех же физических клавишах (VB#ми)
function Expand-ShortcutLayouts([string] $shortcut) {
    $n = Normalize-Shortcut $shortcut
    if (-not $n) { return @() }
    $list = New-Object System.Collections.Generic.List[string]
    [void]$list.Add($n)
    $twin = Get-CyrillicLayoutTwin $n
    if ($twin -and ($twin -cne $n)) {
        [void]$list.Add($twin)
    }
    return @($list)
}

function Get-ShortcutParts([string] $shortcutsAttr) {
    if ([string]::IsNullOrWhiteSpace($shortcutsAttr)) { return @() }
    return @(
        $shortcutsAttr.Split('#') |
            ForEach-Object { Normalize-Shortcut $_ } |
            Where-Object { $_ }
    )
}

function Join-ShortcutParts([string[]] $parts) {
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    $norm = New-Object System.Collections.Generic.List[string]
    foreach ($p in $parts) {
        $n = Normalize-Shortcut $p
        if (-not $n) { continue }
        if ($seen.Add($n)) { [void]$norm.Add($n) }
    }
    if ($norm.Count -eq 0) { return $null }
    return ($norm -join '#')
}

function Get-RuPanelName {
    # «Замечания BCF» — без кириллицы в исходнике (BOM/encoding PS 5.1)
    -join @(
        [char]0x0417, [char]0x0430, [char]0x043C, [char]0x0435, [char]0x0447,
        [char]0x0430, [char]0x043D, [char]0x0438, [char]0x044F, [char]0x0020,
        [char]0x0042, [char]0x0043, [char]0x0046
    )
}

function Get-RuQuickButtonName {
    # «Быстрый BCF»
    -join @(
        [char]0x0411, [char]0x044B, [char]0x0441, [char]0x0442, [char]0x0440,
        [char]0x044B, [char]0x0439, [char]0x0020, [char]0x0042, [char]0x0043, [char]0x0046
    )
}

function Get-RuSharedPanelName {
    # «Общие» (панель SP)
    -join @(
        [char]0x041E, [char]0x0431, [char]0x0449, [char]0x0438, [char]0x0435
    )
}

function Get-BcfierCommandIdSets {
    $panelRu = Get-RuPanelName
    $quickRu = Get-RuQuickButtonName
    $spPanel = Get-RuSharedPanelName
    $panels = @($panelRu, 'BCF Remarks')

    $main = New-Object System.Collections.Generic.List[string]
    $quick = New-Object System.Collections.Generic.List[string]
    # Id, с которых нужно снять VB/SS (иначе несколько команд с одним SS → Revit ждёт Enter)
    $clear = New-Object System.Collections.Generic.List[string]

    foreach ($panel in $panels) {
        # Только актуальные Add-Ins PushButton: ДВА CustomCtrl_% (как eTransmit).
        [void]$main.Add("CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFier")
        [void]$quick.Add("CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFierQuickBcf")

        # Старый Split / ошибочный третий CustomCtrl_ — только очистка
        [void]$clear.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFierSplit%BCFier")
        [void]$clear.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFierSplit%BCFierQuickBcf")
        [void]$clear.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFier")
        [void]$clear.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFierQuickBcf")
    }

    # SP не трогаем назначением: тот же SS/VB + кнопка Add-Ins = конфликт и Enter после SS.
    # Снимаем то, что успели прописать ранее.
    [void]$clear.Add("CustomCtrl_%CustomCtrl_%SP%$spPanel%$panelRu")
    [void]$clear.Add("CustomCtrl_%CustomCtrl_%SP%$spPanel%$quickRu")
    [void]$clear.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%SP%$spPanel%BcfToolsSplit%$panelRu")
    [void]$clear.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%SP%$spPanel%BcfToolsSplit%$quickRu")

    return @{
        Main        = @($main)
        Quick       = @($quick)
        LegacyWrong = @($clear)
        All         = @($main + $quick + $clear)
    }
}

function Get-ShortcutsFile([string] $year) {
    Join-Path $env:APPDATA "Autodesk\Revit\Autodesk Revit $year\KeyboardShortcuts.xml"
}

function Ensure-ShortcutsRoot([xml] $doc) {
    if ($null -eq $doc.DocumentElement -or $doc.DocumentElement.Name -ne 'Shortcuts') {
        throw "Unexpected KeyboardShortcuts root (expected <Shortcuts>)"
    }
}

function Find-ItemsWithKey([xml] $doc, [string] $key) {
    $keys = @(Expand-ShortcutLayouts $key)
    if ($keys.Count -eq 0) { return @() }
    $result = @()
    foreach ($item in $doc.SelectNodes('/Shortcuts/ShortcutItem')) {
        $parts = Get-ShortcutParts $item.GetAttribute('Shortcuts')
        foreach ($k in $keys) {
            if ($parts -ccontains $k) {
                $result += $item
                break
            }
        }
    }
    return $result
}

function Remove-KeyFromItem([System.Xml.XmlElement] $item, [string] $key) {
    $remove = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::Ordinal)
    foreach ($k in Expand-ShortcutLayouts $key) { [void]$remove.Add($k) }
    $parts = @(Get-ShortcutParts $item.GetAttribute('Shortcuts') | Where-Object { -not $remove.Contains($_) })
    $joined = Join-ShortcutParts $parts
    if ($null -eq $joined) {
        [void]$item.RemoveAttribute('Shortcuts')
    }
    else {
        $item.SetAttribute('Shortcuts', $joined)
    }
}

function Set-ItemShortcut([System.Xml.XmlElement] $item, [string] $key) {
    $expanded = @(Expand-ShortcutLayouts $key)
    if ($expanded.Count -eq 0) {
        [void]$item.RemoveAttribute('Shortcuts')
        return
    }
    # VB#ми / SS#ыы — латиница и кириллическая раскладка на тех же клавишах
    $item.SetAttribute('Shortcuts', (Join-ShortcutParts $expanded))
}

function Ensure-CommandItem([xml] $doc, [string] $commandId) {
    $escapedId = $commandId.Replace("'", "''")
    $existing = $doc.SelectSingleNode("/Shortcuts/ShortcutItem[@CommandId='$escapedId']")
    if ($existing) { return [System.Xml.XmlElement]$existing }

    $el = $doc.CreateElement('ShortcutItem')
    $el.SetAttribute('CommandId', $commandId)
    $root = $doc.DocumentElement
    # Keep a line break before appended nodes so the file stays readable
    if ($root.HasChildNodes) {
        [void]$root.AppendChild($doc.CreateTextNode([Environment]::NewLine + '  '))
    }
    [void]$root.AppendChild($el)
    return $el
}

function Parse-Reassign([string[]] $items) {
    $map = @{}
    foreach ($raw in $items) {
        if ([string]::IsNullOrWhiteSpace($raw)) { continue }
        $idx = $raw.IndexOf('=')
        if ($idx -lt 1) {
            throw "Invalid -Reassign entry '$raw' (expected CommandId=KEY)"
        }
        $id = $raw.Substring(0, $idx)
        $key = Normalize-Shortcut ($raw.Substring($idx + 1))
        $map[$id] = $key
    }
    return $map
}

try {
    $BcfShortcut = Normalize-Shortcut $BcfShortcut
    $QuickShortcut = Normalize-Shortcut $QuickShortcut
    if (-not $BcfShortcut) { throw 'BcfShortcut is empty' }
    if (-not $QuickShortcut) { throw 'QuickShortcut is empty' }
    if ($BcfShortcut -eq $QuickShortcut) { throw 'BcfShortcut and QuickShortcut must differ' }

    $reassignMap = Parse-Reassign $Reassign
    $idSets = Get-BcfierCommandIdSets
    $allIds = @($idSets.All)
    $bcfIds = @($idSets.Main)
    $quickIds = @($idSets.Quick)
    $legacyWrongIds = @($idSets.LegacyWrong)

    $results = @()
    $failedPaths = New-Object System.Collections.Generic.List[string]

    foreach ($year in $Years) {
        $path = Get-ShortcutsFile $year
        try {
            if (-not (Test-Path -LiteralPath $path)) {
                $dir = Split-Path -Parent $path
                if (-not (Test-Path -LiteralPath $dir)) {
                    $results += [pscustomobject]@{ Year = $year; Path = $path; Status = 'SkippedMissingProfile'; Message = 'Revit profile folder not found' }
                    continue
                }
                if (-not $WhatIf) {
                    @"
<?xml version="1.0" encoding="utf-8"?>
<Shortcuts>
</Shortcuts>
"@ | Set-Content -LiteralPath $path -Encoding UTF8
                }
            }

            $doc = New-Object System.Xml.XmlDocument
            $doc.PreserveWhitespace = $false
            $doc.Load($path)
            Ensure-ShortcutsRoot $doc

            # 1) Явные переназначения снятых команд
            foreach ($cmdId in $reassignMap.Keys) {
                $escapedId = $cmdId.Replace("'", "''")
                $item = $doc.SelectSingleNode("/Shortcuts/ShortcutItem[@CommandId='$escapedId']")
                if (-not $item) { continue }
                $newKey = $reassignMap[$cmdId]
                Remove-KeyFromItem $item $BcfShortcut
                Remove-KeyFromItem $item $QuickShortcut
                if ($newKey) {
                    foreach ($other in Find-ItemsWithKey $doc $newKey) {
                        if ($other.GetAttribute('CommandId') -ne $cmdId) {
                            Remove-KeyFromItem $other $newKey
                        }
                    }
                    Set-ItemShortcut $item $newKey
                }
            }

            # 2) Освободить целевые клавиши у остальных команд
            foreach ($key in @($BcfShortcut, $QuickShortcut)) {
                foreach ($item in Find-ItemsWithKey $doc $key) {
                    $id = $item.GetAttribute('CommandId')
                    if ($allIds -contains $id) { continue }
                    Remove-KeyFromItem $item $key
                }
            }

            # 3) Убрать Shortcuts у ошибочных id (лишний CustomCtrl_)
            foreach ($id in $legacyWrongIds) {
                $escapedId = $id.Replace("'", "''")
                $item = $doc.SelectSingleNode("/Shortcuts/ShortcutItem[@CommandId='$escapedId']")
                if ($item) {
                    [void]$item.RemoveAttribute('Shortcuts')
                }
            }

            # 4) Назначить актуальные команды (Smart BCFier + SP)
            foreach ($id in $bcfIds) {
                $item = Ensure-CommandItem $doc $id
                Set-ItemShortcut $item $BcfShortcut
            }
            foreach ($id in $quickIds) {
                $item = Ensure-CommandItem $doc $id
                Set-ItemShortcut $item $QuickShortcut
            }

            if ($WhatIf) {
                $results += [pscustomobject]@{ Year = $year; Path = $path; Status = 'WhatIf'; Message = 'OK' }
            }
            else {
                $backup = "$path.bcfier-bak"
                if (-not (Test-Path -LiteralPath $backup)) {
                    Copy-Item -LiteralPath $path -Destination $backup -Force
                }
                $settings = New-Object System.Xml.XmlWriterSettings
                $settings.Encoding = New-Object System.Text.UTF8Encoding($false)
                $settings.Indent = $true
                $settings.OmitXmlDeclaration = $false
                $writer = [System.Xml.XmlWriter]::Create($path, $settings)
                try {
                    $doc.Save($writer)
                }
                finally {
                    $writer.Dispose()
                }
                $results += [pscustomobject]@{ Year = $year; Path = $path; Status = 'Updated'; Message = 'OK' }
            }
        }
        catch {
            $failedPaths.Add($path)
            $results += [pscustomobject]@{
                Year    = $year
                Path    = $path
                Status  = 'Failed'
                Message = $_.Exception.Message
            }
        }
    }

    $results | ForEach-Object {
        Write-Output ("{0}`t{1}`t{2}`t{3}" -f $_.Year, $_.Status, $_.Path, $_.Message)
    }

    if ($failedPaths.Count -gt 0) {
        $unique = @($failedPaths | Select-Object -Unique)
        Write-ResultLog ($unique -join [Environment]::NewLine)
        throw ("Failed to update: " + ($unique -join '; '))
    }

    $okPaths = @($results | Where-Object { $_.Status -in @('Updated', 'WhatIf') } | ForEach-Object { $_.Path } | Select-Object -Unique)
    if ($okPaths.Count -gt 0) {
        Write-ResultLog ($okPaths -join [Environment]::NewLine)
    }
    else {
        Write-ResultLog 'No KeyboardShortcuts.xml updated (Revit profile folders not found).'
    }
}
catch {
    if (-not $ResultLog -or -not (Test-Path -LiteralPath $ResultLog)) {
        Write-ResultLog $_.Exception.Message
    }
    throw
}
