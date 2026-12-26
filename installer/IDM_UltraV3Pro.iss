#define MyAppId "{{2B03F5B3-65AE-4A39-A071-6649CF7D1358}"
#define MyAppName "IDM Ultra V3 Pro"
#define MyAppVersion "3.1.0"
#define MyAppPublisher "IDM Ultra V3 Pro contributors"
#define MyAppExeName "IDM_UltraV3Pro.exe"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion} RC1
ShowLanguageDialog=yes
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}.0
VersionInfoCompany={#MyAppPublisher}
VersionInfoDescription={#MyAppName} installer
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
DefaultDirName={localappdata}\Programs\IDM Ultra V3 Pro
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern
Compression=lzma2
SolidCompression=yes
CloseApplications=yes
RestartApplications=no
UsePreviousAppDir=yes
UsePreviousTasks=yes
UninstallDisplayIcon={app}\{#MyAppExeName}
OutputDir=..\artifacts\installer
OutputBaseFilename=IDM_UltraV3Pro_Setup_3.1.0
SetupIconFile=..\Resources\IDM_UltraV3Pro.ico
AppMutex=Local\IDM_UltraV3Pro_2B03F5B3-65AE-4A39-A071-6649CF7D1358
MinVersion=10.0
#ifdef SignToolName
SignTool={#SignToolName}
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "compiler:Default.isl,ChineseSimplified.isl"

[CustomMessages]
english.SetupTools=Launch %1 and configure tools
chinesesimp.SetupTools=启动 %1 并配置依赖
english.NoDowngrade=Newer version %1 is installed. Setup will exit without downgrading.
chinesesimp.NoDowngrade=已安装更新的版本 %1。为避免降级覆盖，安装程序将退出。
english.RemoveTools=Also remove the cache and application-managed tools?%n%nChoose No to keep them. Settings, history and downloaded files are preserved.
chinesesimp.RemoveTools=是否同时移除缓存和应用管理的工具？%n%n选择“否”可保留它们。设置、历史和下载文件将保留。

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

; Omit source modification times on compilers that support reproducible file metadata.
#if VER >= EncodeVer(6, 6, 1)
  #define FileTimeFlag "notimestamp"
#else
  #define FileTimeFlag ""
#endif

[Files]
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Excludes: "Logs\*,logs\*,Log\*,log\*,Cache\*,cache\*,Temp\*,temp\*,Cookies\*,cookies\*,UserData\*,userdata\*,user-data\*,TestResults\*,test-results\*,codex-backup-*\*,*.log,\settings.json,\download-history.json,\download_history.json,\history.json,\statistics.json,\*.db,\*.sqlite,\*.sqlite3,\*.partial,\*.part,\*.trx,\*.broken-backup,\*.corrupted.*,\*.bak,\*.7z,\cookies.txt,\_cookies.txt,\youtube-cookies*.txt,*\cookies.txt,*\_cookies.txt,*\youtube-cookies*.txt"; Flags: ignoreversion recursesubdirs createallsubdirs {#FileTimeFlag}

; Exclude private files from the payload above. Never erase unknown files in
; a user-selected install directory during an upgrade.

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"; Check: CanCreateUninstallLink
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--bootstrap-dependencies"; Description: "{cm:SetupTools,{#MyAppName}}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  UninstallRegistryKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{2B03F5B3-65AE-4A39-A071-6649CF7D1358}_is1';

var
  RemoveManagedData: Boolean;
  PreviousUninstaller: String;

function IsReparsePoint(const Path: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(Path, Entry) then
  begin
    Result := (Entry.Attributes and FILE_ATTRIBUTE_REPARSE_POINT) <> 0;
    FindClose(Entry);
  end;
end;

function IsOurUninstallLink(const Path: String): Boolean;
var
  Shell, Link: Variant;
begin
  Result := False;
  if IsReparsePoint(ExtractFileDir(Path)) or IsReparsePoint(Path) or not FileExists(Path) then
    Exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(Path);
    Result := SameText(Link.TargetPath, ExpandConstant('{uninstallexe}')) and
              (Link.Arguments = '');
  except
    Log('Cannot verify uninstall shortcut; leaving it untouched.');
  end;
end;

function CanCreateUninstallLink: Boolean;
var
  Selected: String;
begin
  Selected := ExpandConstant('{group}\{cm:UninstallProgram,{#MyAppName}}.lnk');
  Result := not IsReparsePoint(ExtractFileDir(Selected)) and not IsReparsePoint(Selected) and
            (not FileOrDirExists(Selected) or IsOurUninstallLink(Selected));
  if not Result then
    Log('Uninstall shortcut name in use; preserving the existing entry.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Selected, Obsolete: String;
begin
  if CurStep = ssInstall then
    RegQueryStringValue(HKCU, UninstallRegistryKey, 'UninstallString', PreviousUninstaller);
  if CurStep <> ssPostInstall then
    Exit;

  { 3.0.3 used a Chinese name even for English installs. Only retire a
    duplicate for this same installation after its replacement exists. }
  if not SameText(RemoveQuotes(PreviousUninstaller), ExpandConstant('{uninstallexe}')) then
    Exit;
  Selected := ExpandConstant('{group}\{cm:UninstallProgram,{#MyAppName}}.lnk');
  if ActiveLanguage = 'english' then
    Obsolete := ExpandConstant('{group}\卸载 {#MyAppName}.lnk')
  else
    Obsolete := ExpandConstant('{group}\Uninstall {#MyAppName}.lnk');
  if not SameText(Selected, Obsolete) and IsOurUninstallLink(Selected) and
     IsOurUninstallLink(Obsolete) then
    if not DeleteFile(Obsolete) then
      Log('Could not retire duplicate uninstall shortcut.');
end;

function NextVersionPart(var Version: String): Integer;
var
  Separator: Integer;
  Part: String;
begin
  Separator := Pos('.', Version);
  if Separator = 0 then
  begin
    Part := Version;
    Version := '';
  end
  else
  begin
    Part := Copy(Version, 1, Separator - 1);
    Delete(Version, 1, Separator);
  end;

  Result := StrToIntDef(Part, 0);
end;

function CompareVersions(LeftVersion, RightVersion: String): Integer;
var
  Index: Integer;
  LeftPart: Integer;
  RightPart: Integer;
begin
  Result := 0;
  for Index := 1 to 4 do
  begin
    LeftPart := NextVersionPart(LeftVersion);
    RightPart := NextVersionPart(RightVersion);
    if LeftPart < RightPart then
    begin
      Result := -1;
      Exit;
    end;

    if LeftPart > RightPart then
    begin
      Result := 1;
      Exit;
    end;
  end;
end;

function InitializeSetup(): Boolean;
var
  InstalledVersion: String;
begin
  Result := True;
  if RegQueryStringValue(HKCU, UninstallRegistryKey, 'DisplayVersion', InstalledVersion) and
     (CompareVersions(InstalledVersion, '{#MyAppVersion}') > 0) then
  begin
    SuppressibleMsgBox(FmtMessage(CustomMessage('NoDowngrade'), [InstalledVersion]),
      mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  RemoveManagedData := False;
  if not UninstallSilent then
  begin
    RemoveManagedData := MsgBox(CustomMessage('RemoveTools'),
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and RemoveManagedData then
  begin
    DelTree(ExpandConstant('{localappdata}\IDM_UltraV3Pro\Cache'), True, True, True);
    DelTree(ExpandConstant('{localappdata}\IDM_UltraV3Pro\Tools'), True, True, True);
  end;
end;
