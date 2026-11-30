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
    [Parameter(Mandatory = $true)]
    [string[]] $Years,

    [string] $BcfShortcut = 'VB',
    [string] $QuickShortcut = 'SS',

    # "CommandId=NEWKEY" or "CommandId=" (empty = only free the key)
    [string[]] $Reassign = @(),

    [switch] $WhatIf
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Normalize-Shortcut([string] $s) {
    if ($null -eq $s) { return '' }
    $s = $s.Trim().ToUpperInvariant() -replace '\s+', ''
    return $s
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
    $norm = @(
        $parts |
            ForEach-Object { Normalize-Shortcut $_ } |
            Where-Object { $_ } |
            Select-Object -Unique
    )
    if ($norm.Count -eq 0) { return $null }
    return ($norm -join '#')
}

function Get-BcfierCommandIds {
    # «Замечания BCF» via char codes so the script stays correct even without UTF-8 BOM
    $panelRu = -join @(
        [char]0x0417, [char]0x0430, [char]0x043C, [char]0x0435, [char]0x0447,
        [char]0x0430, [char]0x043D, [char]0x0438, [char]0x044F, [char]0x0020,
        [char]0x0042, [char]0x0043, [char]0x0046
    )
    $panels = @($panelRu, 'BCF Remarks')
    $ids = New-Object System.Collections.Generic.List[string]
    foreach ($panel in $panels) {
        $ids.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFierSplit%BCFier")
        $ids.Add("CustomCtrl_%CustomCtrl_%CustomCtrl_%Add-Ins%$panel%BCFierSplit%BCFierQuickBcf")
    }
    return $ids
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
    $key = Normalize-Shortcut $key
    $result = @()
    foreach ($item in $doc.SelectNodes('/Shortcuts/ShortcutItem')) {
        $parts = Get-ShortcutParts $item.GetAttribute('Shortcuts')
        if ($parts -contains $key) {
            $result += $item
        }
    }
    return $result
}

function Remove-KeyFromItem([System.Xml.XmlElement] $item, [string] $key) {
    $key = Normalize-Shortcut $key
    $parts = @(Get-ShortcutParts $item.GetAttribute('Shortcuts') | Where-Object { $_ -ne $key })
    $joined = Join-ShortcutParts $parts
    if ($null -eq $joined) {
        [void]$item.RemoveAttribute('Shortcuts')
    }
    else {
        $item.SetAttribute('Shortcuts', $joined)
    }
}

function Set-ItemShortcut([System.Xml.XmlElement] $item, [string] $key) {
    $key = Normalize-Shortcut $key
    if (-not $key) {
        [void]$item.RemoveAttribute('Shortcuts')
        return
    }
    $item.SetAttribute('Shortcuts', $key)
}

function Ensure-CommandItem([xml] $doc, [string] $commandId) {
    $existing = $doc.SelectSingleNode("/Shortcuts/ShortcutItem[@CommandId='$commandId']")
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

$BcfShortcut = Normalize-Shortcut $BcfShortcut
$QuickShortcut = Normalize-Shortcut $QuickShortcut
if (-not $BcfShortcut) { throw 'BcfShortcut is empty' }
if (-not $QuickShortcut) { throw 'QuickShortcut is empty' }
if ($BcfShortcut -eq $QuickShortcut) { throw 'BcfShortcut and QuickShortcut must differ' }

$reassignMap = Parse-Reassign $Reassign
$allIds = Get-BcfierCommandIds
$bcfIds = @($allIds | Where-Object { $_.EndsWith('%BCFier') })
$quickIds = @($allIds | Where-Object { $_.EndsWith('%BCFierQuickBcf') })

$results = @()

foreach ($year in $Years) {
    $path = Get-ShortcutsFile $year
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

    # 1) Apply explicit reassignments for displaced commands
    foreach ($cmdId in $reassignMap.Keys) {
        $item = $doc.SelectSingleNode("/Shortcuts/ShortcutItem[@CommandId='$cmdId']")
        if (-not $item) { continue }
        $newKey = $reassignMap[$cmdId]
        # Drop our target keys from this item first, then set replacement (may be empty)
        Remove-KeyFromItem $item $BcfShortcut
        Remove-KeyFromItem $item $QuickShortcut
        if ($newKey) {
            # Also free the replacement key elsewhere
            foreach ($other in Find-ItemsWithKey $doc $newKey) {
                if ($other.GetAttribute('CommandId') -ne $cmdId) {
                    Remove-KeyFromItem $other $newKey
                }
            }
            Set-ItemShortcut $item $newKey
        }
    }

    # 2) Free target keys from every other command
    foreach ($key in @($BcfShortcut, $QuickShortcut)) {
        foreach ($item in Find-ItemsWithKey $doc $key) {
            $id = $item.GetAttribute('CommandId')
            if ($allIds -contains $id) { continue }
            Remove-KeyFromItem $item $key
        }
    }

    # 3) Assign our commands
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

$results | ForEach-Object {
    Write-Output ("{0}`t{1}`t{2}`t{3}" -f $_.Year, $_.Status, $_.Path, $_.Message)
}
