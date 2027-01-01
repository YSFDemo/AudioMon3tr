; AudioMon3tr 安装包（Inno Setup 6）——经典向导外观
; 编译： "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\inno\AudioMon3tr.iss
; 载荷复用 installer\build\payload（由 installer\build.ps1 生成）

#define MyAppName "AudioMon3tr 音频管家"
#define MyAppVersion "1.0.0"
#define MyAppExe "AudioMon3tr.exe"
#define Payload "..\build\payload"

[Setup]
AppId={{7B2F1C63-1F0E-4E2A-9D44-1C0B7A9E2F11}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=自用
DefaultDirName={code:GetDefaultDir}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
AllowNoIcons=yes
OutputDir=..\out
OutputBaseFilename=AudioMon3tr-Setup-Inno
Compression=lzma2/max
SolidCompression=yes
WizardStyle=classic
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
AppMutex=AudioMon3tr.SingleInstance.v1
CloseApplications=yes
RestartApplications=no

UninstallDisplayIcon={app}\{#MyAppExe}
UninstallDisplayName={#MyAppName}
SetupLogging=yes
ShowLanguageDialog=no

[Languages]
Name: "cn"; MessagesFile: "ChineseSimplified.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："
Name: "autostart"; Description: "开机自动启动（最小化到托盘）"; GroupDescription: "附加任务："

[Files]
Source: "{#Payload}\AudioMon3tr.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#Payload}\FluentFlyout\*"; DestDir: "{app}\FluentFlyout"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#Payload}\defaults\audiomon3tr.txt"; DestDir: "{app}"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#Payload}\defaults\tuning.txt"; DestDir: "{userappdata}\AudioMon3tr"; Flags: onlyifdoesntexist uninsneveruninstall
Source: "{#Payload}\EqualizerAPO-x64-1.4.2.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "{#Payload}\fxsound\fxsound_setup.exe"; DestDir: "{tmp}"; Flags: deleteafterinstall
Source: "{#Payload}\plugins\fxdsp_vst.dll"; DestDir: "{commonpf}\EqualizerAPO\VSTPlugins"; Flags: ignoreversion skipifsourcedoesntexist; Check: EapoInstalled
Source: "{#Payload}\plugins\reacomp-standalone.dll"; DestDir: "{commonpf}\EqualizerAPO\VSTPlugins"; Flags: ignoreversion skipifsourcedoesntexist; Check: EapoInstalled
Source: "post-install.ps1"; DestDir: "{tmp}"; Flags: deleteafterinstall
[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"
Name: "{group}\卸载 {#MyAppName}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExe}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "AudioMon3tr"; ValueData: """{app}\{#MyAppExe}"" --tray"; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{tmp}\EqualizerAPO-x64-1.4.2.exe"; Parameters: "/S"; StatusMsg: "正在安装 Equalizer APO…"; Flags: waituntilterminated; Check: not EapoInstalled
Filename: "{tmp}\fxsound_setup.exe"; Parameters: "/exenoui /qn /norestart"; StatusMsg: "正在安装 FxSound…"; Flags: waituntilterminated; Check: not FxSoundInstalled
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{tmp}\post-install.ps1"" -AppDir ""{app}"""; StatusMsg: "正在写入配置…"; Flags: waituntilterminated runhidden
Filename: "{app}\{#MyAppExe}"; Parameters: "--tray"; Description: "立即启动 {#MyAppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; 卸载前先清"以前版本"的残留：老 AudioMon3tr / HotkeysPro 的自启项、快捷方式、
; 「应用和功能」登记、Equalizer APO 里的链路、老安装目录。只清理、不删自己。
Filename: "{app}\AudioMon3tr.exe"; Parameters: "--cleanup-only"; Flags: runhidden waituntilterminated; RunOnceId: "CleanLegacyResidue"

[Code]
function GetDefaultDir(Param: string): string;
begin
  if DirExists('F:\') then
    Result := 'F:\自制切音频\AudioMon3tr'
  else
    Result := ExpandConstant('{localappdata}\Programs\AudioMon3tr');
end;

function EapoInstalled(): Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf}\EqualizerAPO\EqualizerAPO.dll'));
end;

function FxSoundInstalled(): Boolean;
begin
  Result := FileExists(ExpandConstant('{commonpf}\FxSound LLC\FxSound\FxSound.exe'));
end;
