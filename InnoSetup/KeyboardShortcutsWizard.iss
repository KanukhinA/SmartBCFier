{ Wizard page + post-install patch for Revit KeyboardShortcuts.xml
  Included from SmartBcfier.iss ([Code] section)
  Defaults: BCF Remarks = VB, Quick BCF = SS }

var
  KsPage: TWizardPage;
  KsEnableCheck: TNewCheckBox;
  KsBcfLabel: TNewStaticText;
  KsBcfEdit: TNewEdit;
  KsBcfConflictLabel: TNewStaticText;
  KsBcfReassignLabel: TNewStaticText;
  KsBcfReassignEdit: TNewEdit;
  KsQuickLabel: TNewStaticText;
  KsQuickEdit: TNewEdit;
  KsQuickConflictLabel: TNewStaticText;
  KsQuickReassignLabel: TNewStaticText;
  KsQuickReassignEdit: TNewEdit;
  KsInfoLabel: TNewStaticText;
  KsBcfConflictId: string;
  KsQuickConflictId: string;
  KsUpdatingUi: Boolean;

function KsNormalizeShortcut(const S: string): string;
var
  I: Integer;
  C: Char;
  T: string;
begin
  { Латиницу в UPPER, кириллицу в lower — как в KeyboardShortcuts.xml Revit (VB#ми). }
  T := Trim(S);
  Result := '';
  for I := 1 to Length(T) do
  begin
    C := T[I];
    if C = ' ' then
      Continue;
    if (C >= 'a') and (C <= 'z') then
      C := Chr(Ord(C) - 32)
    else if (Ord(C) >= $0410) and (Ord(C) <= $042F) then
      C := Chr(Ord(C) + 32) { А..Я → а..я }
    else if Ord(C) = $0401 then
      C := Chr($0451); { Ё → ё }
    Result := Result + C;
  end;
end;

{ ЙЦУКЕН-дубль для простой латинской комбинации (VB→ми, SS→ыы). }
function KsCyrillicTwin(const Key: string): string;
var
  I: Integer;
  C, Mapped: Char;
  N: string;
begin
  Result := '';
  N := KsNormalizeShortcut(Key);
  if N = '' then Exit;
  for I := 1 to Length(N) do
  begin
    C := N[I];
    if (C >= '0') and (C <= '9') then
    begin
      Result := Result + C;
      Continue;
    end;
    if (C < 'A') or (C > 'Z') then
    begin
      Result := '';
      Exit;
    end;
    case C of
      'Q': Mapped := 'й';
      'W': Mapped := 'ц';
      'E': Mapped := 'у';
      'R': Mapped := 'к';
      'T': Mapped := 'е';
      'Y': Mapped := 'н';
      'U': Mapped := 'г';
      'I': Mapped := 'ш';
      'O': Mapped := 'щ';
      'P': Mapped := 'з';
      'A': Mapped := 'ф';
      'S': Mapped := 'ы';
      'D': Mapped := 'в';
      'F': Mapped := 'а';
      'G': Mapped := 'п';
      'H': Mapped := 'р';
      'J': Mapped := 'о';
      'K': Mapped := 'л';
      'L': Mapped := 'д';
      'Z': Mapped := 'я';
      'X': Mapped := 'ч';
      'C': Mapped := 'с';
      'V': Mapped := 'м';
      'B': Mapped := 'и';
      'N': Mapped := 'т';
      'M': Mapped := 'ь';
    else
      begin
        Result := '';
        Exit;
      end;
    end;
    Result := Result + Mapped;
  end;
end;

function KsIsRevitComponentSelected: Boolean;
begin
  Result :=
    WizardIsComponentSelected('revit2022') or
    WizardIsComponentSelected('revit2023') or
    WizardIsComponentSelected('revit2025') or
    WizardIsComponentSelected('revit2026');
end;

function KsGetSelectedYears: string;
begin
  Result := '';
  if WizardIsComponentSelected('revit2022') then Result := Result + '2022;';
  if WizardIsComponentSelected('revit2023') then Result := Result + '2023;';
  if WizardIsComponentSelected('revit2025') then Result := Result + '2025;';
  if WizardIsComponentSelected('revit2026') then Result := Result + '2026;';
end;

function KsShortcutsPath(const Year: string): string;
begin
  Result := ExpandConstant('{userappdata}') + '\Autodesk\Revit\Autodesk Revit ' + Year + '\KeyboardShortcuts.xml';
end;

function KsShortcutListContains(const ShortcutsAttr, Key: string): Boolean;
var
  Parts, Part, Twin: string;
  P: Integer;
begin
  Result := False;
  if (ShortcutsAttr = '') or (Key = '') then Exit;
  Twin := KsCyrillicTwin(Key);
  Parts := ShortcutsAttr + '#';
  while Parts <> '' do
  begin
    P := Pos('#', Parts);
    Part := KsNormalizeShortcut(Copy(Parts, 1, P - 1));
    Delete(Parts, 1, P);
    if (Part = Key) or ((Twin <> '') and (Part = Twin)) then
    begin
      Result := True;
      Exit;
    end;
  end;
end;

function KsExtractAttr(const Line, AttrName: string): string;
var
  Needle, Rest: string;
  P1, P2: Integer;
begin
  Result := '';
  Needle := AttrName + '="';
  P1 := Pos(Needle, Line);
  if P1 = 0 then Exit;
  Rest := Copy(Line, P1 + Length(Needle), MaxInt);
  P2 := Pos('"', Rest);
  if P2 = 0 then Exit;
  Result := Copy(Rest, 1, P2 - 1);
end;

{ Returns first conflicting CommandId|CommandName across selected years. }
function KsFindConflict(const Key: string; var OutId, OutName: string): Boolean;
var
  Years, Year, Path, Line, Sid, Sname, Skeys: string;
  Lines: TArrayOfString;
  I, P: Integer;
begin
  Result := False;
  OutId := '';
  OutName := '';
  if Key = '' then Exit;

  Years := KsGetSelectedYears;
  while Years <> '' do
  begin
    P := Pos(';', Years);
    Year := Copy(Years, 1, P - 1);
    Delete(Years, 1, P);
    Path := KsShortcutsPath(Year);
    if not FileExists(Path) then
      Continue;
    if not LoadStringsFromFile(Path, Lines) then
      Continue;
    for I := 0 to GetArrayLength(Lines) - 1 do
    begin
      Line := Lines[I];
      if Pos('<ShortcutItem', Line) = 0 then
        Continue;
      Sid := KsExtractAttr(Line, 'CommandId');
      if Sid = '' then
        Continue;
      { Ignore our own future command ids }
      { Свои команды (отдельные кнопки и старый Split) не считаем конфликтом }
      if Pos('%BCFier', Sid) > 0 then
        Continue;
      Skeys := KsExtractAttr(Line, 'Shortcuts');
      if not KsShortcutListContains(Skeys, Key) then
        Continue;
      Sname := KsExtractAttr(Line, 'CommandName');
      OutId := Sid;
      if Sname <> '' then
        OutName := Sname
      else
        OutName := Sid;
      Result := True;
      Exit;
    end;
  end;
end;

procedure KsSetConflictControls(
  const Key: string;
  ConflictLabel: TNewStaticText;
  ReassignLabel: TNewStaticText;
  ReassignEdit: TNewEdit;
  var ConflictId: string);
var
  Id, Name: string;
begin
  if KsFindConflict(Key, Id, Name) then
  begin
    ConflictId := Id;
    ConflictLabel.Caption := ExpandConstant('{cm:KsConflictOccupied}') + ' ' + Name;
    ConflictLabel.Font.Color := clMaroon;
    ReassignLabel.Visible := True;
    ReassignEdit.Visible := True;
    if not ReassignEdit.Enabled then
      ReassignEdit.Enabled := True;
  end
  else
  begin
    ConflictId := '';
    ConflictLabel.Caption := ExpandConstant('{cm:KsConflictFree}');
    ConflictLabel.Font.Color := clGreen;
    ReassignLabel.Visible := False;
    ReassignEdit.Visible := False;
    ReassignEdit.Text := '';
  end;
end;

procedure KsRefreshConflicts;
var
  BcfKey, QuickKey: string;
begin
  if KsUpdatingUi or (KsPage = nil) then Exit;
  if not KsEnableCheck.Checked then
  begin
    KsBcfConflictLabel.Caption := '';
    KsQuickConflictLabel.Caption := '';
    KsBcfReassignLabel.Visible := False;
    KsBcfReassignEdit.Visible := False;
    KsQuickReassignLabel.Visible := False;
    KsQuickReassignEdit.Visible := False;
    Exit;
  end;

  BcfKey := KsNormalizeShortcut(KsBcfEdit.Text);
  QuickKey := KsNormalizeShortcut(KsQuickEdit.Text);
  KsSetConflictControls(BcfKey, KsBcfConflictLabel, KsBcfReassignLabel, KsBcfReassignEdit, KsBcfConflictId);
  KsSetConflictControls(QuickKey, KsQuickConflictLabel, KsQuickReassignLabel, KsQuickReassignEdit, KsQuickConflictId);
end;

procedure KsEnableCheckClick(Sender: TObject);
begin
  KsBcfEdit.Enabled := KsEnableCheck.Checked;
  KsQuickEdit.Enabled := KsEnableCheck.Checked;
  KsRefreshConflicts;
end;

procedure KsShortcutEditChange(Sender: TObject);
begin
  KsRefreshConflicts;
end;

procedure KsCreatePage;
var
  TopY: Integer;
begin
  KsUpdatingUi := True;
  KsPage := CreateCustomPage(
    wpSelectComponents,
    ExpandConstant('{cm:KsPageCaption}'),
    ExpandConstant('{cm:KsPageDescription}'));

  TopY := ScaleY(8);
  KsEnableCheck := TNewCheckBox.Create(KsPage);
  KsEnableCheck.Parent := KsPage.Surface;
  KsEnableCheck.Left := ScaleX(0);
  KsEnableCheck.Top := TopY;
  KsEnableCheck.Width := KsPage.SurfaceWidth;
  KsEnableCheck.Caption := ExpandConstant('{cm:KsEnable}');
  KsEnableCheck.Checked := True;
  KsEnableCheck.OnClick := @KsEnableCheckClick;

  TopY := TopY + ScaleY(28);
  KsInfoLabel := TNewStaticText.Create(KsPage);
  KsInfoLabel.Parent := KsPage.Surface;
  KsInfoLabel.Left := ScaleX(0);
  KsInfoLabel.Top := TopY;
  KsInfoLabel.Width := KsPage.SurfaceWidth;
  KsInfoLabel.Height := ScaleY(32);
  KsInfoLabel.WordWrap := True;
  KsInfoLabel.Caption := ExpandConstant('{cm:KsInfo}');

  TopY := TopY + ScaleY(40);
  KsBcfLabel := TNewStaticText.Create(KsPage);
  KsBcfLabel.Parent := KsPage.Surface;
  KsBcfLabel.Left := ScaleX(0);
  KsBcfLabel.Top := TopY + ScaleY(3);
  KsBcfLabel.Caption := ExpandConstant('{cm:KsBcfLabel}');

  KsBcfEdit := TNewEdit.Create(KsPage);
  KsBcfEdit.Parent := KsPage.Surface;
  KsBcfEdit.Left := ScaleX(200);
  KsBcfEdit.Top := TopY;
  KsBcfEdit.Width := ScaleX(80);
  KsBcfEdit.Text := 'VB';
  KsBcfEdit.MaxLength := 32;
  KsBcfEdit.OnChange := @KsShortcutEditChange;

  TopY := TopY + ScaleY(28);
  KsBcfConflictLabel := TNewStaticText.Create(KsPage);
  KsBcfConflictLabel.Parent := KsPage.Surface;
  KsBcfConflictLabel.Left := ScaleX(0);
  KsBcfConflictLabel.Top := TopY;
  KsBcfConflictLabel.Width := KsPage.SurfaceWidth;
  KsBcfConflictLabel.Caption := '';

  TopY := TopY + ScaleY(22);
  KsBcfReassignLabel := TNewStaticText.Create(KsPage);
  KsBcfReassignLabel.Parent := KsPage.Surface;
  KsBcfReassignLabel.Left := ScaleX(0);
  KsBcfReassignLabel.Top := TopY;
  KsBcfReassignLabel.Width := KsPage.SurfaceWidth;
  KsBcfReassignLabel.AutoSize := False;
  KsBcfReassignLabel.WordWrap := True;
  KsBcfReassignLabel.Caption := ExpandConstant('{cm:KsReassignLabel}');
  KsBcfReassignLabel.Visible := False;

  TopY := TopY + ScaleY(20);
  KsBcfReassignEdit := TNewEdit.Create(KsPage);
  KsBcfReassignEdit.Parent := KsPage.Surface;
  KsBcfReassignEdit.Left := ScaleX(0);
  KsBcfReassignEdit.Top := TopY;
  KsBcfReassignEdit.Width := ScaleX(120);
  KsBcfReassignEdit.MaxLength := 32;
  KsBcfReassignEdit.Visible := False;

  TopY := TopY + ScaleY(36);
  KsQuickLabel := TNewStaticText.Create(KsPage);
  KsQuickLabel.Parent := KsPage.Surface;
  KsQuickLabel.Left := ScaleX(0);
  KsQuickLabel.Top := TopY + ScaleY(3);
  KsQuickLabel.Caption := ExpandConstant('{cm:KsQuickLabel}');

  KsQuickEdit := TNewEdit.Create(KsPage);
  KsQuickEdit.Parent := KsPage.Surface;
  KsQuickEdit.Left := ScaleX(200);
  KsQuickEdit.Top := TopY;
  KsQuickEdit.Width := ScaleX(80);
  KsQuickEdit.Text := 'SS';
  KsQuickEdit.MaxLength := 32;
  KsQuickEdit.OnChange := @KsShortcutEditChange;

  TopY := TopY + ScaleY(28);
  KsQuickConflictLabel := TNewStaticText.Create(KsPage);
  KsQuickConflictLabel.Parent := KsPage.Surface;
  KsQuickConflictLabel.Left := ScaleX(0);
  KsQuickConflictLabel.Top := TopY;
  KsQuickConflictLabel.Width := KsPage.SurfaceWidth;
  KsQuickConflictLabel.Caption := '';

  TopY := TopY + ScaleY(22);
  KsQuickReassignLabel := TNewStaticText.Create(KsPage);
  KsQuickReassignLabel.Parent := KsPage.Surface;
  KsQuickReassignLabel.Left := ScaleX(0);
  KsQuickReassignLabel.Top := TopY;
  KsQuickReassignLabel.Width := KsPage.SurfaceWidth;
  KsQuickReassignLabel.AutoSize := False;
  KsQuickReassignLabel.WordWrap := True;
  KsQuickReassignLabel.Caption := ExpandConstant('{cm:KsReassignLabel}');
  KsQuickReassignLabel.Visible := False;

  TopY := TopY + ScaleY(20);
  KsQuickReassignEdit := TNewEdit.Create(KsPage);
  KsQuickReassignEdit.Parent := KsPage.Surface;
  KsQuickReassignEdit.Left := ScaleX(0);
  KsQuickReassignEdit.Top := TopY;
  KsQuickReassignEdit.Width := ScaleX(120);
  KsQuickReassignEdit.MaxLength := 32;
  KsQuickReassignEdit.Visible := False;

  KsUpdatingUi := False;
end;

function KsValidateShortcutText(const S, FieldName: string): Boolean;
var
  N: string;
  I: Integer;
  C: Char;
begin
  Result := False;
  N := KsNormalizeShortcut(S);
  if N = '' then
  begin
    MsgBox(FmtMessage(ExpandConstant('{cm:KsErrEmpty}'), [FieldName]), mbError, MB_OK);
    Exit;
  end;
  for I := 1 to Length(N) do
  begin
    C := N[I];
    { Allow A-Z, 0-9, + and common modifier words already uppercased as CTRL+... }
    if not (((C >= 'A') and (C <= 'Z')) or ((C >= '0') and (C <= '9')) or (C = '+')) then
    begin
      MsgBox(FmtMessage(ExpandConstant('{cm:KsErrInvalid}'), [FieldName, N]), mbError, MB_OK);
      Exit;
    end;
  end;
  Result := True;
end;

function KsShouldSkipPage: Boolean;
begin
  Result := not KsIsRevitComponentSelected;
end;

function KsValidatePage: Boolean;
var
  BcfKey, QuickKey, ReBcf, ReQuick: string;
begin
  Result := True;
  if KsShouldSkipPage then Exit;
  if not KsEnableCheck.Checked then Exit;

  if not KsValidateShortcutText(KsBcfEdit.Text, ExpandConstant('{cm:KsBcfLabel}')) then
  begin
    Result := False;
    WizardForm.ActiveControl := KsBcfEdit;
    Exit;
  end;
  if not KsValidateShortcutText(KsQuickEdit.Text, ExpandConstant('{cm:KsQuickLabel}')) then
  begin
    Result := False;
    WizardForm.ActiveControl := KsQuickEdit;
    Exit;
  end;

  BcfKey := KsNormalizeShortcut(KsBcfEdit.Text);
  QuickKey := KsNormalizeShortcut(KsQuickEdit.Text);
  if BcfKey = QuickKey then
  begin
    MsgBox(ExpandConstant('{cm:KsErrSame}'), mbError, MB_OK);
    Result := False;
    Exit;
  end;

  KsRefreshConflicts;

  if (KsBcfConflictId <> '') and (KsBcfReassignEdit.Visible) then
  begin
    ReBcf := KsNormalizeShortcut(KsBcfReassignEdit.Text);
    if ReBcf <> '' then
    begin
      if not KsValidateShortcutText(KsBcfReassignEdit.Text, ExpandConstant('{cm:KsReassignLabel}')) then
      begin
        Result := False;
        Exit;
      end;
      if (ReBcf = BcfKey) or (ReBcf = QuickKey) then
      begin
        MsgBox(ExpandConstant('{cm:KsErrReassignClash}'), mbError, MB_OK);
        Result := False;
        Exit;
      end;
    end;
  end;

  if (KsQuickConflictId <> '') and (KsQuickReassignEdit.Visible) then
  begin
    ReQuick := KsNormalizeShortcut(KsQuickReassignEdit.Text);
    if ReQuick <> '' then
    begin
      if not KsValidateShortcutText(KsQuickReassignEdit.Text, ExpandConstant('{cm:KsReassignLabel}')) then
      begin
        Result := False;
        Exit;
      end;
      if (ReQuick = BcfKey) or (ReQuick = QuickKey) then
      begin
        MsgBox(ExpandConstant('{cm:KsErrReassignClash}'), mbError, MB_OK);
        Result := False;
        Exit;
      end;
    end;
  end;
end;

function KsBuildReassignArgs: string;
var
  ReBcf, ReQuick, Parts: string;
begin
  { Один -Reassign с ';' — иначе PowerShell 5.1 ругается на повтор параметра }
  Parts := '';
  if KsBcfConflictId <> '' then
  begin
    ReBcf := KsNormalizeShortcut(KsBcfReassignEdit.Text);
    Parts := KsBcfConflictId + '=' + ReBcf;
  end;
  if KsQuickConflictId <> '' then
  begin
    ReQuick := KsNormalizeShortcut(KsQuickReassignEdit.Text);
    if Parts <> '' then
      Parts := Parts + ';';
    Parts := Parts + KsQuickConflictId + '=' + ReQuick;
  end;
  if Parts = '' then
    Result := ''
  else
    Result := ' -Reassign "' + Parts + '"';
end;

function KsBuildYearsArgs: string;
var
  Years, Year, List: string;
  P: Integer;
begin
  { Один -Years с CSV — повтор -Years 2022 -Years 2023 ломает -File в PS 5.1 }
  List := '';
  Years := KsGetSelectedYears;
  while Years <> '' do
  begin
    P := Pos(';', Years);
    Year := Copy(Years, 1, P - 1);
    Delete(Years, 1, P);
    if Year <> '' then
    begin
      if List <> '' then
        List := List + ',';
      List := List + Year;
    end;
  end;
  if List = '' then
    Result := ''
  else
    Result := ' -Years "' + List + '"';
end;

function KsReadApplyLog(const LogPath: string): string;
var
  Lines: TArrayOfString;
  I: Integer;
begin
  Result := '';
  if not FileExists(LogPath) then Exit;
  if not LoadStringsFromFile(LogPath, Lines) then Exit;
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    if Trim(Lines[I]) = '' then Continue;
    if Result <> '' then
      Result := Result + #13#10;
    Result := Result + Lines[I];
  end;
end;

procedure KsShowApplyFailed(const Detail: string);
var
  Msg: string;
begin
  Msg := ExpandConstant('{cm:KsApplyFailed}');
  if Detail <> '' then
    Msg := Msg + #13#10#13#10 + ExpandConstant('{cm:KsApplyFailedPath}') + #13#10 + Detail;
  MsgBox(Msg, mbError, MB_OK);
end;

procedure KsApplyShortcuts;
var
  ScriptPath, Cmd, BcfKey, QuickKey, ResultLog, Detail: string;
  ResultCode: Integer;
begin
  if not KsIsRevitComponentSelected then Exit;
  if (KsEnableCheck = nil) or (not KsEnableCheck.Checked) then Exit;

  BcfKey := KsNormalizeShortcut(KsBcfEdit.Text);
  QuickKey := KsNormalizeShortcut(KsQuickEdit.Text);
  if (BcfKey = '') or (QuickKey = '') then Exit;

  ExtractTemporaryFile('Update-RevitKeyboardShortcuts.ps1');
  ScriptPath := ExpandConstant('{tmp}\Update-RevitKeyboardShortcuts.ps1');
  ResultLog := ExpandConstant('{tmp}\SmartBcfier-ks-result.txt');
  if FileExists(ResultLog) then
    DeleteFile(ResultLog);

  Cmd :=
    '-NoProfile -ExecutionPolicy Bypass -File "' + ScriptPath + '"' +
    KsBuildYearsArgs +
    ' -BcfShortcut "' + BcfKey + '"' +
    ' -QuickShortcut "' + QuickKey + '"' +
    KsBuildReassignArgs +
    ' -ResultLog "' + ResultLog + '"';

  if not Exec('powershell.exe', Cmd, '', SW_HIDE, ewWaitUntilTerminated, ResultCode) then
  begin
    Log('Keyboard shortcuts: failed to start PowerShell');
    Detail := '';
    if WizardIsComponentSelected('revit2022') then Detail := Detail + KsShortcutsPath('2022') + #13#10;
    if WizardIsComponentSelected('revit2023') then Detail := Detail + KsShortcutsPath('2023') + #13#10;
    if WizardIsComponentSelected('revit2025') then Detail := Detail + KsShortcutsPath('2025') + #13#10;
    if WizardIsComponentSelected('revit2026') then Detail := Detail + KsShortcutsPath('2026') + #13#10;
    KsShowApplyFailed(Trim(Detail));
    Exit;
  end;

  if ResultCode <> 0 then
  begin
    Log('Keyboard shortcuts: PowerShell exit code ' + IntToStr(ResultCode));
    Detail := KsReadApplyLog(ResultLog);
    if Detail = '' then
    begin
      if WizardIsComponentSelected('revit2022') then Detail := Detail + KsShortcutsPath('2022') + #13#10;
      if WizardIsComponentSelected('revit2023') then Detail := Detail + KsShortcutsPath('2023') + #13#10;
      if WizardIsComponentSelected('revit2025') then Detail := Detail + KsShortcutsPath('2025') + #13#10;
      if WizardIsComponentSelected('revit2026') then Detail := Detail + KsShortcutsPath('2026') + #13#10;
      Detail := Trim(Detail);
    end;
    KsShowApplyFailed(Detail);
    Exit;
  end;

  Log('Keyboard shortcuts applied: BCF=' + BcfKey + ' Quick=' + QuickKey);
end;
