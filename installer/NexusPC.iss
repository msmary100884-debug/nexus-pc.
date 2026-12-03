#define AppName "NEXUS PC"
#define AppVersion "1.0.0"
[Setup]
AppId={{7B1E5C52-4C1D-4E0B-9B64-3A0C6F2D9A11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=NEXUS PC
DefaultDirName={autopf}\NEXUS PC
DefaultGroupName=NEXUS PC
UninstallDisplayIcon={app}\PCControlCenter.exe
OutputDir=..\dist
OutputBaseFilename=NEXUS-PC-Setup
SetupIconFile=..\src\PCControlCenter\Assets\app.ico
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog
DisableDirPage=no
[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; Flags: checkedonce
[Files]
Source: "..\publish\*"; DestDir: "{app}"; Flags: recursesubdirs ignoreversion
[Icons]
Name: "{group}\NEXUS PC"; Filename: "{app}\PCControlCenter.exe"
Name: "{group}\Uninstall NEXUS PC"; Filename: "{uninstallexe}"
Name: "{autodesktop}\NEXUS PC"; Filename: "{app}\PCControlCenter.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\PCControlCenter.exe"; Description: "Launch NEXUS PC"; Flags: nowait postinstall skipifsilent
[UninstallRun]
Filename: "{sys}\schtasks.exe"; Parameters: "/Delete /TN ""PCControlCenter Maintenance"" /F"; Flags: runhidden; RunOnceId: "DelTask"
[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueName: "PCControlCenter"; Flags: uninsdeletevalue dontcreatekey
