; LunaDrome Windows installer (Inno Setup 6).
; Build:  ISCC.exe /DAppVersion=2.0.0 /DSourceDir=<publish folder> installer\windows\LunaDrome.iss
; The publish folder comes from:
;   dotnet publish app/LunaDrome/LunaDrome.csproj -f net10.0-desktop -c Release -r win-x64 --self-contained true -o publish/LunaDrome
; Output: installer\output\LunaDrome-Setup-<version>.exe (with uninstaller + Apps & features entry).

#ifndef AppVersion
  #define AppVersion "2.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\..\publish\LunaDrome"
#endif
; /DTest: the LunaDrome-Test flavor (built with -p:LunaTest=true, exe renamed to LunaDrome-Test.exe).
; Its own AppId, folder and shortcuts, so it installs beside the real app.
#ifdef Test
  #define AppTitle "LunaDrome Test"
  #define AppExe "LunaDrome-Test.exe"
  #define AppFolder "LunaDrome-Test"
  #define IconFileName "lunadrome-test.ico"
#else
  #define AppTitle "LunaDrome"
  #define AppExe "LunaDrome.exe"
  #define AppFolder "LunaDrome"
  #define IconFileName "lunadrome.ico"
#endif

[Setup]
; Fixed AppId: keeps upgrades/uninstall tied to the same installation across versions. Never change it.
#ifdef Test
AppId={{B7D1E5A2-94C3-4F6B-8E2A-5C1D7F3B9A64}
#else
AppId={{6E4C2A8B-3F1D-4B7E-9C5A-2D8F1E7B4A93}
#endif
AppName={#AppTitle}
AppVersion={#AppVersion}
AppVerName={#AppTitle} {#AppVersion}
AppPublisher=LunAstra
AppPublisherURL=https://github.com/Lun-Astra/LunaDrome
AppSupportURL=https://github.com/Lun-Astra/LunaDrome/issues
DefaultDirName={autopf}\{#AppFolder}
DefaultGroupName={#AppTitle}
DisableProgramGroupPage=yes
; Per-user install by default (no admin prompt); the user can choose all-users in the dialog.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\output
OutputBaseFilename={#AppFolder}-Setup-{#AppVersion}
SetupIconFile=..\..\app\LunaDrome\Assets\{#IconFileName}
UninstallDisplayIcon={app}\{#AppExe}
UninstallDisplayName={#AppTitle}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
; Close a running LunaDrome before upgrading/uninstalling instead of failing on locked files.
CloseApplications=yes
RestartApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "dutch"; MessagesFile: "compiler:Languages\Dutch.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\{#AppTitle}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#AppTitle}"; Filename: "{app}\{#AppExe}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppTitle}}"; Flags: nowait postinstall skipifsilent
; The app's built-in updater runs this setup with /SILENT after closing itself: start it again.
Filename: "{app}\{#AppExe}"; Flags: nowait; Check: WizardSilent

; Settings (server URL, remembered login) live in the user's profile, not {app}, so they survive
; uninstall/reinstall on purpose - uninstalling the app shouldn't sign you out of your server.
