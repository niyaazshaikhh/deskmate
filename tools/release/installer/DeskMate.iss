; DeskMate Windows Per-User Installer Script (Inno Setup 6)
; Compiles cleanly without UAC administrator elevation and bundles TERMS.md + third-party notices.
; Invoke via tools/release/installer/Build-Installer.ps1 (or iscc.exe directly).

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif

#ifndef PublishDir
  #error "PublishDir must be defined (path to self-contained DeskMate.App Release publish output)."
#endif

#ifndef RepoRoot
  #define RepoRoot "..\..\.."
#endif

#ifndef OutputDir
  #define OutputDir "..\..\..\artifacts\release\packages"
#endif

#ifndef AppArch
  #define AppArch "x64"
#endif

#if AppArch == "arm64"
  #define InnoArchAllowed "arm64"
  #define InnoArchInstallMode "arm64"
  #define OutputInstallerName "DeskMate-v" + AppVersion + "-win-arm64-setup"
#else
  #define InnoArchAllowed "x64compatible"
  #define InnoArchInstallMode "x64compatible"
  #define OutputInstallerName "DeskMate-v" + AppVersion + "-win-x64-setup"
#endif

[Setup]
AppId={{8D6B4A3C-92F1-4D87-A4F1-8E65B1A7B5C2}
AppName=DeskMate
AppVersion={#AppVersion}
AppVerName=DeskMate v{#AppVersion}
AppPublisher=DeskMate
DefaultDirName={localappdata}\Programs\DeskMate
DefaultGroupName=DeskMate
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=commandline
ArchitecturesAllowed={#InnoArchAllowed}
ArchitecturesInstallIn64BitMode={#InnoArchInstallMode}
AllowNoIcons=yes
LicenseFile={#RepoRoot}\TERMS.md
SetupIconFile={#RepoRoot}\src\DeskMate.App\Assets\Brand\DeskMateTaskbarIcon.ico
UninstallDisplayIcon={app}\DeskMate.App.exe
UninstallDisplayName=DeskMate
OutputDir={#OutputDir}
OutputBaseFilename={#OutputInstallerName}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
; Optional Authenticode signing hook (configured by CI or signing workstation via Inno Setup SignTool):
; #ifdef UseSignTool
; SignTool=signtool sign /fd SHA256 /tr http://timestamp.digicert.com /td SHA256 $f
; SignedUninstaller=yes
; #endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Create a &Desktop shortcut"; GroupDescription: "Additional options:"; Flags: unchecked
Name: "launchatsignin"; Description: "Launch DeskMate automatically when you sign in to Windows"; GroupDescription: "Additional options:"; Flags: unchecked

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RepoRoot}\TERMS.md"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#RepoRoot}\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\DeskMate\DeskMate"; Filename: "{app}\DeskMate.App.exe"; WorkingDir: "{app}"; IconFilename: "{app}\DeskMate.App.exe"
Name: "{autodesktop}\DeskMate"; Filename: "{app}\DeskMate.App.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DeskMate"; ValueData: """{app}\DeskMate.App.exe"""; Flags: uninsdeletevalue; Tasks: launchatsignin

[Run]
Filename: "{app}\DeskMate.App.exe"; Description: "{cm:LaunchProgram,DeskMate}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM DeskMate.App.exe /F"; Flags: runhidden; RunOnceId: "StopDeskMateBeforeUninstall"
