; Inno Setup-skript för Diktera (SiffraLabs). Diktera hette DiktoFlow till och med 0.1.0.
#define MyAppName "Diktera"
#define MyAppVersion "0.4.0"
#define MyAppPublisher "SiffraLabs"
#define MyAppURL "https://github.com/SiffraLabs/diktera"
#define MyAppExeName "Diktera.exe"

[Setup]
; Samma AppId som DiktoFlow: Diktera ersätter DiktoFlow i Installerade appar i stället för att ligga bredvid.
AppId={{8D7C2A4E-6E41-4A1E-B3C9-4F2B9A1D7E20}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL=https://github.com/SiffraLabs/diktera/releases
DefaultDirName={localappdata}\Programs\{#MyAppName}
UsePreviousAppDir=no
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir=Output
OutputBaseFilename=Diktera-Setup-{#MyAppVersion}
SetupIconFile=..\DikteraTray\Resurser\diktera.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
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
Name: "autostart"; Description: "Starta Diktera automatiskt med Windows"; GroupDescription: "Tillägg:"

[InstallDelete]
; DiktoFlow 0.1.0: programmappen och genvägarna tas bort. Inställningar, ordlista och språkmodell flyttar Diktera själv.
Type: filesandordirs; Name: "{localappdata}\Programs\DiktoFlow"
Type: files; Name: "{autoprograms}\DiktoFlow.lnk"
Type: files; Name: "{autodesktop}\DiktoFlow.lnk"

[Files]
Source: "..\..\dist\tray\Diktera.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\..\dist\diktera-server\*"; DestDir: "{app}\server"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\DikteraTray\Resurser\OFL.txt"; DestDir: "{app}"; DestName: "OFL-BeVietnamPro.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: none; ValueName: "DiktoFlow"; Flags: deletevalue
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Diktera"; ValueData: """{app}\{#MyAppExeName}"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "Starta {#MyAppName} nu"; Flags: nowait postinstall skipifsilent
; Uppdateringen inifrån Diktera kör installationen tyst med /starta=1: Diktera startas igen när filerna är bytta
Filename: "{app}\{#MyAppExeName}"; Flags: nowait; Check: StartaEfterUppdatering

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM Diktera.exe /T"; Flags: runhidden; RunOnceId: "StoppaDiktera"

[Code]
function StartaEfterUppdatering: Boolean;
begin
  Result := ExpandConstant('{param:starta|0}') = '1';
end;

// En körande DiktoFlow eller Diktera stängs innan filerna byts, annars är de låsta.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Kod: Integer;
begin
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM DiktoFlow.exe', '', SW_HIDE, ewWaitUntilTerminated, Kod);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /T /IM Diktera.exe', '', SW_HIDE, ewWaitUntilTerminated, Kod);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM diktoflow-server.exe', '', SW_HIDE, ewWaitUntilTerminated, Kod);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM diktera-server.exe', '', SW_HIDE, ewWaitUntilTerminated, Kod);
  Sleep(500);
  Result := '';
end;
