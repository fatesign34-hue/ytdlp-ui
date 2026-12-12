#define MyAppId "{{2B03F5B3-65AE-4A39-A071-6649CF7D1358}"
#define MyAppName "IDM Ultra V3 Pro"
#define MyAppVersion "3.0.3"
#define MyAppPublisher "IDM Ultra V3 Pro contributors"
#define MyAppExeName "IDM_UltraV3Pro.exe"

[Setup]
AppId={#MyAppId}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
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
OutputBaseFilename=IDM_UltraV3Pro_Setup_3.0.3
SetupIconFile=..\Resources\IDM_UltraV3Pro.ico
AppMutex=Local\IDM_UltraV3Pro_2B03F5B3-65AE-4A39-A071-6649CF7D1358
MinVersion=10.0
#ifdef SignToolName
SignTool={#SignToolName}
SignedUninstaller=yes
#endif

[Languages]
#ifdef ChineseLanguageAvailable
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
#endif
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加快捷方式："; Flags: unchecked

[Files]
Source: "..\artifacts\publish\win-x64\*"; DestDir: "{app}"; Excludes: "Logs\*,logs\*,Log\*,log\*,Cache\*,cache\*,Temp\*,temp\*,Cookies\*,cookies\*,UserData\*,userdata\*,user-data\*,TestResults\*,test-results\*,codex-backup-*\*,*.log,\settings.json,\download-history.json,\download_history.json,\history.json,\statistics.json,\*.db,\*.sqlite,\*.sqlite3,\*.partial,\*.part,\*.trx,\*.broken-backup,\*.corrupted.*,\*.bak,\*.7z,\cookies.txt,\_cookies.txt,\youtube-cookies*.txt,*\cookies.txt,*\_cookies.txt,*\youtube-cookies*.txt"; Flags: ignoreversion recursesubdirs createallsubdirs

[InstallDelete]
Type: filesandordirs; Name: "{app}\Logs"
Type: filesandordirs; Name: "{app}\logs"
Type: filesandordirs; Name: "{app}\Log"
Type: filesandordirs; Name: "{app}\log"
Type: filesandordirs; Name: "{app}\Cache"
Type: filesandordirs; Name: "{app}\cache"
Type: filesandordirs; Name: "{app}\Temp"
Type: filesandordirs; Name: "{app}\temp"
Type: filesandordirs; Name: "{app}\UserData"
Type: filesandordirs; Name: "{app}\userdata"
Type: filesandordirs; Name: "{app}\user-data"
Type: files; Name: "{app}\*.log"
Type: files; Name: "{app}\settings.json"
Type: files; Name: "{app}\download-history.json"
Type: files; Name: "{app}\download_history.json"
Type: files; Name: "{app}\history.json"
Type: files; Name: "{app}\statistics.json"
Type: files; Name: "{app}\*.db"
Type: files; Name: "{app}\*.sqlite"
Type: files; Name: "{app}\*.sqlite3"
Type: files; Name: "{app}\*.partial"

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Parameters: "--bootstrap-dependencies"; Description: "启动 {#MyAppName} 并配置依赖"; Flags: nowait postinstall skipifsilent unchecked

[Code]
const
  UninstallRegistryKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{2B03F5B3-65AE-4A39-A071-6649CF7D1358}_is1';

var
  RemoveManagedData: Boolean;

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
    MsgBox(
      '检测到更新版本 ' + InstalledVersion + '。为避免降级覆盖，本安装程序将退出。',
      mbError,
      MB_OK);
    Result := False;
  end;
end;

function InitializeUninstall(): Boolean;
begin
  Result := True;
  RemoveManagedData := False;
  if not UninstallSilent then
  begin
    RemoveManagedData := MsgBox(
      '是否同时删除应用缓存和由应用管理的第三方工具？' + #13#10 + #13#10 +
      '“否”会保留缓存、工具、设置和历史记录。无论选择哪一项，都不会删除下载的文件。',
      mbConfirmation,
      MB_YESNO) = IDYES;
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
