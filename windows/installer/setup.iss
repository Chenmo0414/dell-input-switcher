#define AppVersion "2.0.0"
#define PreviewBuild "13"
#define AppExe "DellInputSwitcher.exe"
#define ProjectUrl "https://github.com/Chenmo0414/dell-input-switcher"

[Setup]
AppId={{6FE51080-A933-4BD5-850C-0EDE580D9DC9}
AppName=Input Tandem · 屏幕联动
AppVersion={#AppVersion}-preview.{#PreviewBuild}
AppPublisher=Chenmo
AppPublisherURL={#ProjectUrl}
AppSupportURL={#ProjectUrl}/issues
AppUpdatesURL={#ProjectUrl}/releases
DefaultDirName={localappdata}\Programs\DellInputSwitcher
PrivilegesRequired=lowest
DisableProgramGroupPage=yes
DisableWelcomePage=no
MinVersion=10.0
WizardStyle=modern
SetupIconFile=..\assets\tray.ico
UninstallDisplayIcon={app}\{#AppExe}
LicenseFile=..\..\LICENSE
OutputDir=..\dist
OutputBaseFilename=InputTandem-Setup-{#AppVersion}-preview.{#PreviewBuild}
Compression=lzma2
SolidCompression=yes
CloseApplications=no
RestartApplications=no
SetupMutex=DellInputSwitcher.Setup
VersionInfoVersion={#AppVersion}.{#PreviewBuild}
VersionInfoDescription=Input Tandem · 屏幕联动安装程序
UninstallDisplayName=Input Tandem · 屏幕联动

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimplified"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Tasks]
Name: "autostart"; Description: "登录 Windows 后自动启动"; Flags: unchecked

[Files]
Source: "..\dist\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\README.zh-CN.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\dist\{#AppExe}"; DestName: "DellInputSwitcher-Control.exe"; Flags: dontcopy

Source: "..\..\THIRD_PARTY.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\shared-config\profiles.xml"; DestDir: "{app}"; DestName: "profiles.example.xml"; Flags: ignoreversion

[Icons]
Name: "{userprograms}\Input Tandem · 屏幕联动"; Filename: "{app}\{#AppExe}"; Parameters: "--settings"; WorkingDir: "{app}"; IconFilename: "{app}\{#AppExe}"; AppUserModelID: "Chenmo.DellInputSwitcher"

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DellInputSwitcher"; ValueData: """{app}\{#AppExe}"" --startup"; Flags: uninsdeletevalue; Tasks: autostart
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DellInputSwitcher"; Flags: deletevalue; Tasks: not autostart

[Run]
Filename: "{app}\{#AppExe}"; Description: "启动 Input Tandem · 屏幕联动"; Flags: nowait postinstall skipifsilent

[Code]
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Result := '';
  ExtractTemporaryFile('DellInputSwitcher-Control.exe');
  if not Exec(ExpandConstant('{tmp}\DellInputSwitcher-Control.exe'), '--quit', '', SW_HIDE,
    ewWaitUntilTerminated, ResultCode) then
    Result := '无法关闭正在运行的 Input Tandem · 屏幕联动，请退出托盘程序后重试。'
  else if ResultCode <> 0 then
    Result := 'Input Tandem · 屏幕联动正在处理任务，请退出托盘程序后重试。';
end;

function InitializeUninstall(): Boolean;
var
  ResultCode: Integer;
begin
  Result := True;
  if FileExists(ExpandConstant('{app}\{#AppExe}')) then
  begin
    Result := Exec(ExpandConstant('{app}\{#AppExe}'), '--quit', '', SW_HIDE,
      ewWaitUntilTerminated, ResultCode);
    if Result then
      Result := ResultCode = 0;
    if not Result then
      MsgBox('请退出 Input Tandem · 屏幕联动后重新卸载。', mbError, MB_OK);
  end;
end;
