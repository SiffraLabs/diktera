; Inno Setup Script for DiktoFlow (by SiffraLabs)
#define MyAppName "DiktoFlow"
#define MyAppVersion "0.1.0"
#define MyAppPublisher "SiffraLabs"
#define MyAppURL "https://siffralabs.se/verktyg/diktoflow"
#define MyAppExeName "DiktoFlow.exe"

[Setup]
AppId={{8D7C2A4E-6E41-4A1E-B3C9-4F2B9A1D7E20}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL=https://github.com/siffralabs/diktoflow/releases
DefaultDirName={localappdata}\Programs\{#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=Output
OutputBaseFilename=DiktoFlow-Setup-{#MyAppVersion}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible

[Languages]
Name: "swedish"; MessagesFile: "compiler:Languages\Swedish.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "Skapa genväg på skrivbordet"; GroupDescription: "Tillägg:"
Name: "autostart"; Description: "Starta DiktoFlow automatiskt med Windows"; GroupDescription: "Tillägg:"

[Files]
Source: "..\..\dist\tray\DiktoFlow.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\dist\diktoflow-server\*"; DestDir: "{app}\server"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "DiktoFlow"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Starta {#MyAppName} nu"; Flags: nowait postinstall skipifsilent
