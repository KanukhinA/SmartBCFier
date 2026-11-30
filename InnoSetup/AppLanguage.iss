{ Пишет язык UI плагина/Viewer в %LocalAppData%\BCFier\settings.config
  по выбранному языку мастера установки (ActiveLanguage).
  Included from SmartBcfier.iss / generated iss ([Code] section). }

function LangGetAppCode: string;
begin
  if CompareText(ActiveLanguage, 'english') = 0 then
    Result := 'en'
  else
    Result := 'ru';
end;

function LangNodeExists(Node: Variant): Boolean;
begin
  Result := not (VarIsClear(Node) or VarIsNull(Node));
end;

function LangEnsureAppSettings(Xml: Variant): Variant;
var
  Root, Node: Variant;
begin
  Root := Xml.documentElement;
  if not LangNodeExists(Root) then
  begin
    Xml.loadXML('<?xml version="1.0" encoding="utf-8"?>' + #13#10 +
      '<configuration>' + #13#10 +
      '  <appSettings />' + #13#10 +
      '</configuration>');
    Root := Xml.documentElement;
  end;

  Node := Root.selectSingleNode('appSettings');
  if not LangNodeExists(Node) then
  begin
    Node := Xml.createElement('appSettings');
    Root.appendChild(Node);
  end;
  Result := Node;
end;

procedure LangSetOrAddKey(AppSettings, Xml: Variant; const Key, Value: string);
var
  Node, Attr: Variant;
  Nodes: Variant;
  I: Integer;
  Found: Boolean;
  ExistingKey: string;
begin
  Found := False;
  Nodes := AppSettings.selectNodes('add');
  for I := 0 to Integer(Nodes.length) - 1 do
  begin
    Node := Nodes.item(I);
    Attr := Node.attributes.getNamedItem('key');
    if LangNodeExists(Attr) then
    begin
      ExistingKey := Attr.nodeValue;
      if CompareText(ExistingKey, Key) = 0 then
      begin
        Node.setAttribute('value', Value);
        Found := True;
        Break;
      end;
    end;
  end;

  if not Found then
  begin
    Node := Xml.createElement('add');
    Node.setAttribute('key', Key);
    Node.setAttribute('value', Value);
    AppSettings.appendChild(Node);
  end;
end;

{ Пишет ключ Language (en/ru). Не затирает прочие настройки. }
procedure ApplyDefaultAppLanguage;
var
  Xml: Variant;
  AppSettings: Variant;
  DirPath, ConfigPath, Lang: string;
begin
  Lang := LangGetAppCode;
  DirPath := ExpandConstant('{localappdata}') + '\BCFier';
  ConfigPath := DirPath + '\settings.config';

  try
    if not DirExists(DirPath) then
      ForceDirectories(DirPath);

    Xml := CreateOleObject('MSXML2.DOMDocument.6.0');
    Xml.async := False;
    Xml.preserveWhiteSpace := True;

    if FileExists(ConfigPath) then
    begin
      if not Xml.load(ConfigPath) then
      begin
        Log('AppLanguage: cannot parse settings.config, skip Language write');
        Exit;
      end;
    end
    else
    begin
      Xml.loadXML('<?xml version="1.0" encoding="utf-8"?>' + #13#10 +
        '<configuration>' + #13#10 +
        '  <appSettings />' + #13#10 +
        '</configuration>');
    end;

    AppSettings := LangEnsureAppSettings(Xml);
    LangSetOrAddKey(AppSettings, Xml, 'Language', Lang);
    Xml.save(ConfigPath);
    Log('AppLanguage: Language=' + Lang + ' -> ' + ConfigPath);
  except
    Log('AppLanguage: failed to write Language (' + GetExceptionMessage + ')');
  end;
end;
