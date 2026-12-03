; Inno Setup 6 script (https://jrsoftware.org/isinfo.php). Build with Build-Installer.ps1 (needs ISCC.exe).
; Per-user install (no admin), clean uninstall, in-place upgrade (same AppId), user settings in %AppData%\PCDynamicIsland are kept.
#ifndef AppVersion
  #define AppVersion "0.2.0"
#endif
#define AppName "PC Dynamic Island"
#define AppExe "PCDynamicIsland.exe"

[Setup]
AppId={{6C1E3F52-7B0A-4E39-9D4B-2A8F5C7D1E64}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=PC Dynamic Island
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\{#AppName}
DefaultGroupName={#AppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts
OutputBaseFilename=PCDynamicIsland-Setup-{#AppVersion}
SetupIconFile=..\src\PCDynamicIsland\Assets\AppIcon.ico
UninstallDisplayIcon={app}\{#AppExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
; Code signing: pass /Smysign="signtool.exe sign ..." to ISCC and uncomment the next line (see docs/PACKAGING_AND_SIGNING.md)
; SignTool=mysign

[Files]
Source: "..\artifacts\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; remove the autostart entry written by the app (Settings > Start with Windows) on uninstall
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "PCDynamicIsland"; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Launch {#AppName}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{cmd}"; Parameters: "/C taskkill /IM {#AppExe} /F"; Flags: runhidden; RunOnceId: "KillIsland"

[Code]
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and (not UninstallSilent) then
    if MsgBox('Also delete your PC Dynamic Island settings and logs?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
      DelTree(ExpandConstant('{userappdata}\PCDynamicIsland'), True, True, True);
end;
