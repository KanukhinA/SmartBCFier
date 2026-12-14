; Maintained template; prefer regenerating via build/Build-Installer.ps1
; Paths are relative to this .iss file (InnoSetup\).
#define MyAppName      "Smart BCFier"
#define MyAppVersion   "1.1.1"
#define MyAppPublisher "Kanukhin A."
#define MyAppExeName   "BCFier.Win.exe"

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
OutputDir=..\dist
OutputBaseFilename=SmartBCFier-{#MyAppVersion}-Setup
SetupIconFile=..\Assets\icon.ico
Compression=lzma
SolidCompression=yes
WizardImageFile=..\Assets\bcfier-banner.bmp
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
russian.KsErrReassignClash=Клавиша переназначения не должна совпадать с VB/SS (или выбранными клавишами BCFier).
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
Name: "revit2022"; Description: "Add-in for Autodesk Revit 2022"; Types: full custom
Name: "revit2023"; Description: "Add-in for Autodesk Revit 2023"; Types: full custom
Name: "revit2025"; Description: "Add-in for Autodesk Revit 2025"; Types: full custom
Name: "revit2026"; Description: "Add-in for Autodesk Revit 2026"; Types: full custom
Name: "standalone"; Description: "BCFier for Windows (просмотр BCF без Revit)"; Types: full custom

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked; Components: standalone

[Files]
Source: "..\Assets\icon.ico"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\R2022\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2022"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2022; Excludes: "README.txt,Install-Standalone.ps1"
Source: "..\dist\R2023\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2023"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2023; Excludes: "README.txt,Install-Standalone.ps1"
Source: "..\dist\R2025\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2025"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2025; Excludes: "README.txt,Install-Standalone.ps1"
Source: "..\dist\R2026\*"; DestDir: "{userappdata}\Autodesk\Revit\Addins\2026"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: revit2026; Excludes: "README.txt,Install-Standalone.ps1"
Source: "..\dist\Win\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Components: standalone; Excludes: "*.pdb"
Source: "..\dist\Open\SmartBcfier.Open.exe"; DestDir: "{app}"; Flags: ignoreversion; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Source: "..\dist\Open\SmartBcfier.Open.exe.config"; DestDir: "{app}"; Flags: ignoreversion skipifsourcedoesntexist; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Source: "Update-RevitKeyboardShortcuts.ps1"; DestDir: "{tmp}"; Flags: dontcopy noencryption

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Components: standalone
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon; Components: standalone

[Registry]
; Двойной клик / «Открыть с помощью» → SmartBcfier.Open (выбор Revit или Viewer)
Root: HKCU; Subkey: "Software\Classes\.bcf"; ValueType: string; ValueName: ""; ValueData: "SmartBcfier.Bcf"; Flags: uninsdeletevalue; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\.bcf\OpenWithProgids"; ValueType: string; ValueName: "SmartBcfier.Bcf"; ValueData: ""; Flags: uninsdeletevalue; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\.bcfzip"; ValueType: string; ValueName: ""; ValueData: "SmartBcfier.Bcf"; Flags: uninsdeletevalue; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\.bcfzip\OpenWithProgids"; ValueType: string; ValueName: "SmartBcfier.Bcf"; ValueData: ""; Flags: uninsdeletevalue; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf"; ValueType: string; ValueName: ""; ValueData: "BCF File"; Flags: uninsdeletekey; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\icon.ico"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\Application"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\Application"; ValueType: string; ValueName: "ApplicationIcon"; ValueData: "{app}\icon.ico"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SmartBcfier.Open.exe"" ""%1"""; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\shell\OpenInRevit"; ValueType: string; ValueName: ""; ValueData: "Open in Revit / Открыть в Revit"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\SmartBcfier.Bcf\shell\OpenInRevit\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SmartBcfier.Open.exe"" ""%1"""; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe"; ValueType: string; ValueName: "FriendlyAppName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\DefaultIcon"; ValueType: string; ValueName: ""; ValueData: "{app}\icon.ico"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\SupportedTypes"; ValueType: string; ValueName: ".bcf"; ValueData: ""; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\SupportedTypes"; ValueType: string; ValueName: ".bcfzip"; ValueData: ""; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\Classes\Applications\SmartBcfier.Open.exe\shell\open\command"; ValueType: string; ValueName: ""; ValueData: """{app}\SmartBcfier.Open.exe"" ""%1"""; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities"; ValueType: string; ValueName: "ApplicationName"; ValueData: "{#MyAppName}"; Flags: uninsdeletekey; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities"; ValueType: string; ValueName: "ApplicationDescription"; ValueData: "Smart BCFier — BIM Collaboration Format (BCF)"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bcf"; ValueData: "SmartBcfier.Bcf"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\SmartBCFier\Capabilities\FileAssociations"; ValueType: string; ValueName: ".bcfzip"; ValueData: "SmartBcfier.Bcf"; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone
Root: HKCU; Subkey: "Software\RegisteredApplications"; ValueType: string; ValueName: "SmartBCFier"; ValueData: "Software\SmartBCFier\Capabilities"; Flags: uninsdeletevalue; Components: revit2022 or revit2023 or revit2025 or revit2026 or standalone

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent; Components: standalone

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
    { Refresh conflict labels when arriving next time after component changes }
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
