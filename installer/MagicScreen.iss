; ============================================================================
;  MagicScreen 安装包脚本（Inno Setup 6）
;  按用户安装到 %LOCALAPPDATA%\Programs\MagicScreen（无需管理员权限，
;  程序配置/日志/拓扑快照都写在安装目录，因此不能装进 Program Files）
;  编译：ISCC.exe installer\MagicScreen.iss  →  dist\MagicScreen-Setup-*.exe
; ============================================================================

#define MyAppName "MagicScreen 魔屏"
#define MyAppVersion "2.1.0"
#define MyAppExeName "MagicScreen.exe"

[Setup]
AppId={{8E5B7A64-2D3C-4A4F-9C7E-5B1E9D6F2A31}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=MagicScreen
DefaultDirName={localappdata}\Programs\MagicScreen
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=..\dist
OutputBaseFilename=MagicScreen-Setup-{#MyAppVersion}
SetupIconFile=..\src\app.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; 不设 AppMutex：运行中的实例交给 RestartManager（CloseApplications）处理，
; 否则静默安装会因"程序正在运行"直接失败
CloseApplications=yes

[Languages]
Name: "chinesesimplified"; MessagesFile: "ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\MagicScreen.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\MagicScreen.ini"
Type: files; Name: "{app}\MagicScreen.log"
Type: files; Name: "{app}\topology.snapshot"
Type: files; Name: "{app}\topology.snapshot.tmp"
Type: files; Name: "{app}\MagicScreen.selftest.txt"
Type: files; Name: "{app}\MagicScreen.topology.txt"
Type: files; Name: "{app}\overlay.*"
