; Inno Setup-skript för Diktera (SiffraLabs). Diktera hette DiktoFlow till och med 0.1.0.
#define MyAppName "Diktera"
#define MyAppVersion "0.6.5"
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
; Motorns mapp töms före varje installation, så att filer från äldre versioner (en annan Python-version, gamla
; paketversioner) inte ligger kvar bredvid de nya. Inställningar, ordlista, loggar och språkmodell ligger utanför {app}.
Type: filesandordirs; Name: "{app}\server"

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
; Uppdateringen inifrån Diktera kör installationen tyst med /starta=1: Diktera startas igen när filerna är bytta och
; säger själv att den nya versionen är installerad (--uppdaterad)
Filename: "{app}\{#MyAppExeName}"; Parameters: "--uppdaterad"; Flags: nowait; Check: StartaEfterUppdatering

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/F /IM Diktera.exe /T"; Flags: runhidden; RunOnceId: "StoppaDiktera"

[Code]
function StartaEfterUppdatering: Boolean;
begin
  Result := ExpandConstant('{param:starta|0}') = '1';
end;

// Diktera stängs innan filerna byts, annars är de låsta. Uppdateringen inifrån Diktera stänger Diktera
// själv; här väntas på att den släppt sin mutex (högst 20 s). Det som ändå är kvar i programmappen, och en gammal
// DiktoFlow, stängs genom WMI i stället för med taskkill, så att inget konsolfönster blinkar fram.
procedure Stang(Namn: String; BaraIMapp: Boolean);
var
  Wmi, Lista, P: Variant;
  I, Pid: Integer;
  Mapp, Sokvag: String;
begin
  Mapp := Lowercase(AddBackslash(ExpandConstant('{app}')));
  try
    Wmi := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Wmi.ConnectServer('.', 'root\CIMV2');
    Lista := Wmi.ExecQuery('SELECT ProcessId, ExecutablePath FROM Win32_Process WHERE Name = ''' + Namn + '''');
    for I := 0 to Lista.Count - 1 do
    begin
      P := Lista.ItemIndex(I);
      Sokvag := '';
      if not VarIsNull(P.ExecutablePath) then Sokvag := P.ExecutablePath;
      Sokvag := Lowercase(Sokvag);
      Pid := P.ProcessId;
      if (not BaraIMapp) or (Pos(Mapp, Sokvag) = 1) then
      begin
        Log('Stänger ' + Namn + ' (' + IntToStr(Pid) + ')');
        P.Terminate();
      end;
    end;
  except
    Log('WMI: ' + GetExceptionMessage);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  I: Integer;
begin
  I := 0;
  while CheckForMutexes('Global\DikteraTrayApp') and (I < 100) do
  begin
    Sleep(200);
    I := I + 1;
  end;
  Log('Väntade ' + IntToStr(I * 200) + ' ms på att Diktera stängde sig');
  Stang('Diktera.exe', True);
  Stang('diktera-server.exe', True);
  Stang('DiktoFlow.exe', False);
  Stang('diktoflow-server.exe', False);
  Sleep(300);
  Result := '';
end;
