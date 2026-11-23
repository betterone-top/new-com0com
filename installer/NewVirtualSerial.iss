; Inno Setup script for NewVirtualSerial (setup tools for the com0com virtual serial port driver).
; Build with build.ps1 -Installer (or: ISCC.exe installer\NewVirtualSerial.iss after build.ps1).
; Mirrors the original NSIS installer: copy files, then setupc preinstall/update/infclean, optional port
; pairs. Uninstalling removes only what this package installed (setupcn uninstall-package): the com0com
; driver and the port pairs stay when the driver was there before or an original com0com still uses it.

; Version = UTC build time (e.g. 26.11.20.1526); build.ps1 passes the same stamp it gave the programs.
#ifndef AppVersion
  #error Build with build.ps1 -Installer, or pass /DAppVersion=<version> to ISCC.
#endif
#define DistDir "..\dist"
#define AppName "NewVirtualSerial"
; AppId GUID; [Setup] needs "{{" for a literal brace, [Code] doesn't (see IsUpgrade).
; The product was called NewVirtualCOMPair before: same AppId, so this upgrades such an installation in place
; (into its folder). The old service, registry key, log folder and shortcuts are replaced/removed.
#define LegacyName "NewVirtualCOMPair"
#define AppGuid "6E0C5D3A-2F7B-4C61-9A3E-0C0C0C0C0C31"

[Setup]
; Own AppId: this package must not hijack the uninstall entry of an original com0com installation.
AppId={{{#AppGuid}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Big Mouse
AppComments=Unofficial setup tools for the com0com virtual serial port driver by Vyacheslav Frolov.
AppCopyright=Copyright (c) 2026 Big Mouse. com0com driver (c) 2004-2012 Vyacheslav Frolov.
AppPublisherURL=https://github.com/betterone-top/new-com0com
AppSupportURL=https://github.com/betterone-top/new-com0com/issues
AppUpdatesURL=https://github.com/betterone-top/new-com0com/releases
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
; Use the new Start menu folder name also when upgrading from NewVirtualCOMPair (old folder removed below).
UsePreviousGroup=no
LicenseFile=..\LICENSE
SetupIconFile=..\src\com0com.ico
UninstallDisplayIcon={app}\setupgn.exe
UninstallDisplayName={#AppName} (virtual serial port pairs, com0com driver)
OutputDir=..\release
OutputBaseFilename={#AppName}-setup-{#AppVersion}-x64
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
CloseApplications=yes
ShowLanguageDialog=auto

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "zh"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[CustomMessages]
en.PairsGroup=Install virtual ports:
zh.PairsGroup=安装虚拟串口：
en.PairComClass=COM# <-> COM# (Windows picks free COM numbers; recommended)
zh.PairComClass=COM# <-> COM#（由 Windows 分配空闲 COM 号，推荐）
en.PairCnc=CNCA0 <-> CNCB0 (named by identifier)
zh.PairCnc=CNCA0 <-> CNCB0（以编号命名）
en.Loopback=Loopback port COM# (Windows picks a free COM number; gets back what it sends, echoed by a background service)
zh.Loopback=回环串口 COM#（由 Windows 分配空闲 COM 号；发出的数据会收回来，由后台服务回显）
en.Shortcuts=Start menu shortcuts
zh.Shortcuts=开始菜单快捷方式
en.Desktop=Desktop shortcut for NewVirtualSerial
zh.Desktop=桌面快捷方式（NewVirtualSerial）
en.StatusDriver=Installing the com0com driver...
zh.StatusDriver=正在安装 com0com 驱动...
en.StatusPair=Installing a port pair...
zh.StatusPair=正在安装虚拟串口对...
en.StatusLoopback=Installing the loopback port and service...
zh.StatusLoopback=正在安装回环串口和回显服务...
en.StatusUninstall=Removing the loopback ports (and the com0com driver if this package installed it)...
zh.StatusUninstall=正在删除回环串口（如驱动由本程序安装，同时删除 com0com 驱动）...
en.DriverKept=The com0com driver and the port pairs were kept: the driver was installed before %1 or an original com0com installation still uses it. The loopback ports were removed.
zh.DriverKept=已保留 com0com 驱动和虚拟串口对：驱动在安装 %1 之前就已存在，或原版 com0com 仍在使用它。回环串口已删除。
en.StatusService=Removing the loopback service...
zh.StatusService=正在删除回显服务...
en.LaunchGui=Open NewVirtualSerial
zh.LaunchGui=打开 NewVirtualSerial
en.OriginalFound=Another installation of the original com0com (by Vyacheslav Frolov) was found in:%n%n%1%n%nIt is recommended to uninstall it first. Continue anyway?
zh.OriginalFound=检测到已安装的原版 com0com（Vyacheslav Frolov 的安装包）：%n%n%1%n%n建议先卸载它。仍然继续？
en.SetupGui=NewVirtualSerial
zh.SetupGui=NewVirtualSerial
en.SetupGuiClassic=NewVirtualSerial (classic)
zh.SetupGuiClassic=NewVirtualSerial（经典界面）
en.SetupCmd=NewVirtualSerial command prompt
zh.SetupCmd=NewVirtualSerial 命令行

[Tasks]
Name: "pair_com"; Description: "{cm:PairComClass}"; GroupDescription: "{cm:PairsGroup}"; Check: not IsUpgrade
Name: "pair_cnc"; Description: "{cm:PairCnc}"; GroupDescription: "{cm:PairsGroup}"; Flags: unchecked; Check: not IsUpgrade
Name: "loopback"; Description: "{cm:Loopback}"; GroupDescription: "{cm:PairsGroup}"; Check: not IsUpgrade
Name: "shortcuts"; Description: "{cm:Shortcuts}"
Name: "desktop"; Description: "{cm:Desktop}"; Flags: unchecked

[Files]
Source: "{#DistDir}\setupgn.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\setupg.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\setupc.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\setupcn.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
; Signed driver package: must be copied unchanged (the catalog hashes these files).
Source: "{#DistDir}\com0com.sys"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\com0com.cat"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\com0com.inf"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\cncport.inf"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#DistDir}\comport.inf"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\README.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[InstallDelete]
; Shortcuts of the earlier name (NewVirtualCOMPair).
Type: filesandordirs; Name: "{commonprograms}\{#LegacyName}"
Type: files; Name: "{commondesktop}\{#LegacyName}.lnk"
Type: files; Name: "{userdesktop}\{#LegacyName}.lnk"

[Icons]
Name: "{group}\{cm:SetupGui}"; Filename: "{app}\setupgn.exe"; Tasks: shortcuts
Name: "{group}\{cm:SetupGuiClassic}"; Filename: "{app}\setupg.exe"; Tasks: shortcuts
Name: "{group}\{cm:SetupCmd}"; Filename: "{cmd}"; Parameters: "/k cd /d ""{app}"" && setupc help"; WorkingDir: "{app}"; IconFilename: "{app}\setupc.exe"; Tasks: shortcuts
Name: "{group}\{cm:UninstallProgram,{#AppName}}"; Filename: "{uninstallexe}"; Tasks: shortcuts
Name: "{autodesktop}\{cm:SetupGui}"; Filename: "{app}\setupgn.exe"; Tasks: desktop

[Run]
; Same sequence as the original installer. Output goes to {app}\setup.log.
Filename: "{app}\setupc.exe"; Parameters: "{code:Silent} --output ""{app}\setup.log"" preinstall"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusDriver}"; Flags: runhidden waituntilterminated
Filename: "{app}\setupc.exe"; Parameters: "{code:Silent} --output ""{app}\setup.log"" update"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusDriver}"; Flags: runhidden waituntilterminated
Filename: "{app}\setupc.exe"; Parameters: "{code:Silent} --output ""{app}\setup.log"" infclean"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusDriver}"; Flags: runhidden waituntilterminated
Filename: "{app}\setupc.exe"; Parameters: "{code:Silent} --output ""{app}\setup.log"" install PortName=COM# PortName=COM#"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusPair}"; Tasks: pair_com; Flags: runhidden waituntilterminated
Filename: "{app}\setupc.exe"; Parameters: "{code:Silent} --output ""{app}\setup.log"" install 0 - -"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusPair}"; Tasks: pair_cnc; Flags: runhidden waituntilterminated
; setupcn always gets --silent: it runs hidden and would wait for console input otherwise.
Filename: "{app}\setupcn.exe"; Parameters: "--silent --output ""{app}\setup.log"" loopback add"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusLoopback}"; Tasks: loopback; Flags: runhidden waituntilterminated
; Upgrade: the service was stopped before the files were replaced; point it to the new setupcn.exe and start it.
Filename: "{app}\setupcn.exe"; Parameters: "--silent --output ""{app}\setup.log"" loopback service install"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusLoopback}"; Check: ServiceWasInstalled; Flags: runhidden waituntilterminated
; postinstall entries run as the original (non-admin) user by default, but setupgn requires admin
; (error 740 "requires elevation"): keep Setup's elevated rights.
Filename: "{app}\setupgn.exe"; Description: "{cm:LaunchGui}"; Flags: postinstall nowait skipifsilent runascurrentuser

[UninstallRun]
; The loopback service first, so that it doesn't hold the echo ports while the pairs are removed.
Filename: "{app}\setupcn.exe"; Parameters: "--silent loopback service uninstall"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusService}"; RunOnceId: "RemoveLoopbackService"; Flags: runhidden waituntilterminated
; Only what this package installed: the decision (driver installed by this package, no original com0com)
; is made by setupcn at uninstall time ([UninstallRun] checks are evaluated at install time).
; Same RunOnceId as the "setupc uninstall" entry of earlier versions, which this one replaces.
Filename: "{app}\setupcn.exe"; Parameters: "--silent --output ""{app}\setup.log"" uninstall-package"; WorkingDir: "{app}"; StatusMsg: "{cm:StatusUninstall}"; RunOnceId: "RemoveDriver"; Flags: runhidden waituntilterminated

[Registry]
; Loopback port list (setupcn loopback) and DriverPreinstalled (see CurStepChanged); removed with the program.
Root: HKLM; Subkey: "Software\{#AppName}"; Flags: uninsdeletekey
; Left from NewVirtualCOMPair if its service was never replaced; removed with the program.
Root: HKLM; Subkey: "Software\{#LegacyName}"; Flags: uninsdeletekey dontcreatekey

[UninstallDelete]
Type: files; Name: "{app}\setup.log"
Type: dirifempty; Name: "{app}"
Type: files; Name: "{commonappdata}\{#AppName}\loopback.log"
Type: dirifempty; Name: "{commonappdata}\{#AppName}"
Type: files; Name: "{commonappdata}\{#LegacyName}\loopback.log"
Type: dirifempty; Name: "{commonappdata}\{#LegacyName}"

[Code]
const
  ProductKey = 'Software\NewVirtualSerial';
  Com0comServiceKey = 'SYSTEM\CurrentControlSet\Services\com0com';

var
  ServiceInstalled: Boolean;
  WasUpgrade: Boolean;
  DriverExisted: Boolean;
  KeepDriver: Boolean;

{ The loopback service runs setupcn.exe: stop it so the file can be replaced (started again in [Run]). }
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  rc: Integer;
begin
  Result := '';
  DriverExisted := RegKeyExists(HKLM, Com0comServiceKey);
  { The service of the earlier name too: setupcn "loopback service install" in [Run] replaces it. }
  ServiceInstalled := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\{#AppName}Loopback') or
                      RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\{#LegacyName}Loopback');
  if ServiceInstalled then
  begin
    Exec(ExpandConstant('{sys}\net.exe'), 'stop {#AppName}Loopback', '', SW_HIDE, ewWaitUntilTerminated, rc);
    Exec(ExpandConstant('{sys}\net.exe'), 'stop {#LegacyName}Loopback', '', SW_HIDE, ewWaitUntilTerminated, rc);
  end;
end;

function ServiceWasInstalled(): Boolean;
begin
  Result := ServiceInstalled;
end;

{ True when this package is already installed: like the original, don't add port pairs on upgrade. }
function IsUpgrade(): Boolean;
var
  s: String;
begin
  Result := RegQueryStringValue(HKLM, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#AppGuid}}_is1',
    'InstallLocation', s);
end;

{ --silent for setupc when the installer itself runs silently (no message boxes). }
function Silent(Param: String): String;
begin
  if WizardSilent then Result := '--silent' else Result := '';
end;

{ Folder of an original com0com installation (NSIS package), in either registry view. }
function OriginalCom0comDir(var dir: String): Boolean;
begin
  Result := RegQueryStringValue(HKLM64, 'SOFTWARE\com0com', 'Install_Dir', dir) or
            RegQueryStringValue(HKLM32, 'SOFTWARE\com0com', 'Install_Dir', dir);
end;

{ Warn about an installation of the original com0com (NSIS package). }
function InitializeSetup(): Boolean;
var
  dir: String;
begin
  Result := True;
  WasUpgrade := IsUpgrade;
  if not WasUpgrade and OriginalCom0comDir(dir) then
    Result := SuppressibleMsgBox(FmtMessage(CustomMessage('OriginalFound'), [dir]),
      mbConfirmation, MB_YESNO or MB_DEFBUTTON2, IDNO) = IDYES;
end;

{ Remember on the first installation whether the com0com driver was already there (from an original
  com0com, for example): then uninstalling this package keeps it (setupcn uninstall-package).
  Earlier versions of this package didn't record it; they always installed the driver themselves. }
procedure CurStepChanged(CurStep: TSetupStep);
var
  v: Cardinal;
begin
  if (CurStep = ssPostInstall) and not RegQueryDWordValue(HKLM, ProductKey, 'DriverPreinstalled', v) then
  begin
    if DriverExisted and not WasUpgrade then v := 1 else v := 0;
    RegWriteDWordValue(HKLM, ProductKey, 'DriverPreinstalled', v);
  end;
end;

{ Same decision as setupcn uninstall-package (made before it runs, while ProductKey still exists), only to
  tell the user afterwards that the driver was kept on purpose. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  v: Cardinal;
  dir: String;
begin
  if CurUninstallStep = usUninstall then
    KeepDriver := (RegQueryDWordValue(HKLM, ProductKey, 'DriverPreinstalled', v) and (v <> 0)) or
                  (OriginalCom0comDir(dir) and FileExists(AddBackslash(dir) + 'setupc.exe'));
  if (CurUninstallStep = usPostUninstall) and KeepDriver and not UninstallSilent then
    MsgBox(FmtMessage(CustomMessage('DriverKept'), ['{#AppName}']), mbInformation, MB_OK);
end;
