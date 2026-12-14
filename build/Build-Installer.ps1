param(
    [ValidateSet("R2022", "R2023", "R2025", "R2026")]
    [string[]]$Configurations = @("R2022", "R2025"),

    [switch]$SkipInstaller,
    [switch]$SkipPackage,
    [switch]$IncludeWin
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$packageScript = Join-Path $PSScriptRoot "Package-Standalone.ps1"
$packageOpenScript = Join-Path $PSScriptRoot "Package-Open.ps1"

if (-not $SkipPackage) {
    foreach ($cfg in $Configurations) {
        Write-Host "=== Packaging $cfg ==="
        & $packageScript -Configuration $cfg
        if ($LASTEXITCODE -ne 0) { throw "Package failed for $cfg" }
    }

    Write-Host "=== Packaging SmartBcfier.Open ==="
    & $packageOpenScript
    if ($LASTEXITCODE -ne 0) { throw "Package failed for Open helper" }
}

$version = "1.0.0"
$versionFile = Join-Path $root "AssemblyVersionInfo.cs"
$m = Select-String -Path $versionFile -Pattern '^\s*\[assembly:\s*AssemblyVersion\("([^"]+)"\)\]' | Select-Object -First 1
if ($m) { $version = $m.Matches[0].Groups[1].Value }

# Собираем только те конфигурации, для которых есть dist\
$available = @()
foreach ($cfg in $Configurations) {
    $dir = Join-Path $root "dist\$cfg"
    if ((Test-Path $dir) -and (Test-Path (Join-Path $dir "BCFier.Revit.Addin.dll"))) {
        $available += $cfg
    }
}
if ($available.Count -eq 0) { throw "No packaged configurations in dist\" }

$distRoot = Join-Path $root "dist"
$winDir = Join-Path $distRoot "Win"
if ($IncludeWin -or (Test-Path (Join-Path $winDir "BCFier.Win.exe"))) {
    $IncludeWin = $true
}

$components = New-Object System.Collections.Generic.List[string]
$files = New-Object System.Collections.Generic.List[string]
foreach ($cfg in $available) {
    $year = $cfg.Substring(1)
    $cfgDir = Join-Path $distRoot $cfg
    $components.Add("Name: `"revit$year`"; Description: `"Add-in for Autodesk Revit $year`"; Types: full custom")
    $files.Add("Source: `"$cfgDir\*`"; DestDir: `"{userappdata}\Autodesk\Revit\Addins\$year`"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit$year; Excludes: `"README.txt,Install-Standalone.ps1`"")
}

if ($IncludeWin) {
    $components.Add('Name: "standalone"; Description: "BCFier for Windows (просмотр BCF без Revit)"; Types: full custom')
    $files.Add("Source: `"$winDir\*`"; DestDir: `"{app}`"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: standalone; Excludes: `"*.pdb`"")
}

$openDir = Join-Path $distRoot "Open"
$openExe = Join-Path $openDir "SmartBcfier.Open.exe"
if (-not (Test-Path $openExe)) {
    Write-Host "Open helper missing — building via Package-Open.ps1"
    & $packageOpenScript
    if ($LASTEXITCODE -ne 0) { throw "Package failed for Open helper" }
}
if (-not (Test-Path $openExe)) {
    throw "Missing $openExe — run build/Package-Open.ps1"
}

$openComponents = New-Object System.Collections.Generic.List[string]
foreach ($cfg in $available) {
    $openComponents.Add("revit" + $cfg.Substring(1))
}
if ($IncludeWin) {
    $openComponents.Add("standalone")
}
$openComponentsExpr = ($openComponents -join " or ")
$files.Add("Source: `"$openExe`"; DestDir: `"{app}`"; Flags: ignoreversion; Components: $openComponentsExpr")
$openConfig = Join-Path $openDir "SmartBcfier.Open.exe.config"
if (Test-Path $openConfig) {
    $files.Add("Source: `"$openConfig`"; DestDir: `"{app}`"; Flags: ignoreversion; Components: $openComponentsExpr")
}

$registry = @"
[Registry]
Root: HKCU; Subkey: "Software\Classes\.bcf"; ValueType: string; ValueName: ""; ValueData: "SmartBcfier.Bcf"; Flags: uninsdeletevalue; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\.bcf\OpenWithProgids"; ValueType: string; ValueName: "SmartBcfier.Bcf"; ValueData: ""; Flags: uninsdeletevalue; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\.bcfzip"; ValueType: string; ValueName: ""; ValueData: "SmartBcfier.Bcf"; Flags: uninsdeletevalue; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\.bcfzip\OpenWithProgids"; ValueType: string; ValueName: "SmartBcfier.Bcf"; ValueData: ""; Flags: uninsdeletevalue; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf"; ValueType: string; ValueName: ""; ValueData: "BCF File"; Flags: uninsdeletekey; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\icon.ico"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\Application"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\Application"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\icon.ico"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SmartBcfier.Open.exe"" ""%1"""; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\shell\OpenInRevit"; ValueType: string; ValueName: ""; ValueData: "Open in Revit / Открыть в Revit"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\shell\OpenInRevit\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SmartBcfier.Open.exe"" ""%1"""; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\icon.ico"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\SupportedTypes"; ValueType: string; ValueName: ".bcf"; ValueData: ""; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\SupportedTypes"; ValueType: string; ValueName: ".bcfzip"; ValueData: ""; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SmartBcfier.Open.exe"" ""%1"""; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Smart BCFier — BIM Collaboration Format (BCF)"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bcf"; ValueData: "SmartBcfier.Bcf"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bcfzip"; ValueData: "SmartBcfier.Bcf"; Components: $openComponentsExpr
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "SmartBCFier"; ValueData: "Software\SmartBCFier\Capabilities"; Flags: uninsdeletevalue; Components: $openComponentsExpr
"@

$iconPath = Join-Path $root "Assets\icon.ico"
$bannerPath = Join-Path $root "Assets\bcfier-banner.bmp"
$outDir = $distRoot
$innoDir = Join-Path $root "InnoSetup"
$ksScript = Join-Path $innoDir "Update-RevitKeyboardShortcuts.ps1"
if (-not (Test-Path $ksScript)) { throw "Missing $ksScript" }
if (-not (Test-Path (Join-Path $innoDir "KeyboardShortcutsWizard.iss"))) {
    throw "Missing KeyboardShortcutsWizard.iss"
}
if (-not (Test-Path (Join-Path $innoDir "AppLanguage.iss"))) {
    throw "Missing AppLanguage.iss"
}

$tasks = ''
$icons = ''
$run = ''
$exeDefine = ''
if ($IncludeWin) {
    $exeDefine = '#define MyAppExeName   "BCFier.Win.exe"'
    $tasks = @'
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked; Components: standalone
'@
    $icons = @'
[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Components: standalone
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Components: standalone
'@
    $run = @'
[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent; Components: standalone
'@
}

$iss = @"
; Generated by build/Build-Installer.ps1
#define MyAppName      "Smart BCFier"
#define MyAppVersion   "$version"
#define MyAppPublisher "Kanukhin A."
$exeDefine

[Setup]
AppId={{A3C8E2F1-9B4D-4F7A-8C1E-2D5B6A9F0E31}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={localappdata}\SmartBCFier
DisableDirPage=yes
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
DisableWelcomePage=no
ShowLanguageDialog=yes
OutputDir=$outDir
OutputBaseFilename=SmartBCFier-{#MyAppVersion}-Setup
SetupIconFile=$iconPath
Compression=lzma
SolidCompression=yes
WizardImageFile=$bannerPath
PrivilegesRequired=lowest
UninstallDisplayIcon={app}\icon.ico
ArchitecturesInstallIn64BitMode=x64compatible
ChangesAssociations=yes

[Languages]
Name: "russian"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[CustomMessages]
russian.KsPageCaption=Горячие клавиши Revit
russian.KsPageDescription=Назначение клавиш для кнопок «Замечания BCF» и Quick BCF
russian.KsEnable=Добавить горячие клавиши в текущий файл KeyboardShortcuts.xml
russian.KsInfo=По умолчанию: Замечания BCF = VB, Quick BCF = SS. Если клавиша занята — задайте другую для нашей команды или переназначьте текущую команду.
russian.KsBcfLabel=Замечания BCF:
russian.KsQuickLabel=Quick BCF:
russian.KsConflictFree=Свободно
russian.KsConflictOccupied=Занято:
russian.KsReassignLabel=Новая клавиша для текущей команды (пусто = снять):
russian.KsErrEmpty=Укажите горячую клавишу: %1
russian.KsErrInvalid=Некорректная горячая клавиша для «%1»: %2
russian.KsErrSame=Клавиши для Замечаний BCF и Quick BCF должны различаться.
russian.KsErrReassignClash=Клавиша переназначения не должна совпадать с выбранными клавишами BCFier.
russian.KsApplyFailed=Не удалось обновить файл горячих клавиш Revit. Назначьте их вручную: Options → Keyboard Shortcuts.
russian.KsApplyFailedPath=Файл:

english.KsPageCaption=Revit keyboard shortcuts
english.KsPageDescription=Assign keys for the BCF Remarks and Quick BCF ribbon buttons
english.KsEnable=Add shortcuts to the current KeyboardShortcuts.xml file
english.KsInfo=Defaults: BCF Remarks = VB, Quick BCF = SS. If a key is taken, change ours or reassign the existing command.
english.KsBcfLabel=BCF Remarks:
english.KsQuickLabel=Quick BCF:
english.KsConflictFree=Available
english.KsConflictOccupied=In use by:
english.KsReassignLabel=New key for current command (empty = clear):
english.KsErrEmpty=Enter a shortcut for: %1
english.KsErrInvalid=Invalid shortcut for "%1": %2
english.KsErrSame=BCF Remarks and Quick BCF shortcuts must be different.
english.KsErrReassignClash=Reassigned key must not match the BCFier shortcuts.
english.KsApplyFailed=Could not update Revit keyboard shortcuts. Assign them manually: Options → Keyboard Shortcuts.
english.KsApplyFailedPath=File:

[Types]
Name: "full"; Description: "Полная установка / Full install"
Name: "custom"; Description: "Выборочная / Custom"; Flags: iscustom

[Components]
$($components -join "`r`n")

$tasks

[Files]
Source: "$iconPath"; DestDir: "{app}"; Flags: ignoreversion
$($files -join "`r`n")
Source: "$ksScript"; DestDir: "{tmp}"; Flags: dontcopy noencryption

$icons

$registry

$run

[Code]
#include "KeyboardShortcutsWizard.iss"
#include "AppLanguage.iss"

procedure InitializeWizard;
begin
  KsCreatePage;
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := False;
  if (KsPage <> nil) and (PageID = KsPage.ID) then
    Result := KsShouldSkipPage;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if (KsPage <> nil) and (CurPageID = KsPage.ID) then
    Result := KsValidatePage
  else if CurPageID = wpSelectComponents then
  begin
    if KsPage <> nil then
      KsRefreshConflicts;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (KsPage <> nil) and (CurPageID = KsPage.ID) then
    KsRefreshConflicts;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    ApplyDefaultAppLanguage;
    KsApplyShortcuts;
  end;
end;
"@

$generatedIss = Join-Path $innoDir "Smart BCFier.generated.iss"
# UTF-8 with BOM — нужен Inno Setup для кириллицы в CustomMessages
$utf8Bom = New-Object System.Text.UTF8Encoding $true
[System.IO.File]::WriteAllText($generatedIss, $iss, $utf8Bom)
Copy-Item $generatedIss (Join-Path $innoDir "Smart BCFier.iss") -Force

if ($SkipInstaller) {
    Write-Host "SkipInstaller: zip packages ready in dist"
    Get-ChildItem (Join-Path $root "dist") -Filter "*.zip" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $($_.Name)" }
    exit 0
}

$iscc = @(
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
    Write-Host "Trying to install Inno Setup 6 via winget..."
    winget install --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements
    $iscc = @(
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
}

if (-not $iscc) {
    Write-Warning "Inno Setup 6 (ISCC.exe) not found - setup exe was not built."
    Write-Warning "ZIP packages are ready in dist and can be copied to contractors."
    Get-ChildItem (Join-Path $root "dist") -Filter "*.zip" -ErrorAction SilentlyContinue | ForEach-Object { Write-Host "  $($_.FullName)" }
    exit 0
}

Write-Host "Compiling installer with $iscc ..."
Push-Location $innoDir
try {
    & $iscc $generatedIss
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed with code $LASTEXITCODE" }
}
finally {
    Pop-Location
}

$setup = Join-Path $root "dist\SmartBCFier-$version-Setup.exe"
if (Test-Path $setup) {
    Write-Host "Installer ready: $setup"
}
else {
    Get-ChildItem (Join-Path $root "dist") -Filter "*Setup*.exe" | ForEach-Object {
        Write-Host "Installer: $($_.FullName)"
    }
}
