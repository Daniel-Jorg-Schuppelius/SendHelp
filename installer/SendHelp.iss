; Installer für SendHelp, das Programm am PC des Betreuers (Inno Setup). Aufruf über bauen.ps1.
;
; Installiert ohne Administratorrechte nur für den angemeldeten Benutzer. So darf sich SendHelp später selbst aktualisieren,
; siehe Selbsttausch.cs. Adresse des Servers und Schlüssel fragt das Programm beim ersten Start ab.

#ifndef AppVersion
  #error Bitte über bauen.ps1 bauen.
#endif

; Mit /DProbe entsteht ein Setup zum Ausprobieren neben dem echten. Es berührt weder dessen Autostart noch dessen Einstellungen.
#ifdef Probe
  #define Id "{8E0B1D57-60B2-4C1C-9F0E-5E2D4E1F7E57}"
  #define Titel "SendHelp Probe"
  #define Zweig "Software\SendHelp.Test"
  #define Sperre "SendHelp.Empfaenger.Test"
#else
  #define Id "{5D2F6C1A-94B7-4E0D-8A3C-2B7E61F0C9D4}"
  #define Titel "SendHelp"
  #define Zweig "Software\Microsoft\Windows\CurrentVersion"
  #define Sperre "SendHelp.Empfaenger"
#endif

[Setup]
; Die AppId darf sich nie ändern, sonst gilt eine neue Version als zweite Installation. Sie steht auch in Installation.cs.
AppId={{#Id}
AppName={#Titel}
AppVersion={#AppVersion}
AppPublisher=Daniel Jörg Schuppelius
AppPublisherURL=https://schuppelius.org
VersionInfoVersion={#AppVersion}
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#Titel}
DisableDirPage=yes
DisableProgramGroupPage=yes
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#Ziel}
OutputBaseFilename=SendHelp-Setup-{#AppVersion}
SetupIconFile=..\bibliotheken\netSendHelpClasses\src\SendHelp.Oberflaeche\sendhelp.ico
UninstallDisplayIcon={app}\SendHelp.exe
UninstallDisplayName={#Titel}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
; Das macht ProgrammBeenden: SendHelp kann auch aus einem anderen Ordner laufen, etwa aus den Downloads.
CloseApplications=no
; Ob es mit Windows startet, lässt sich im Programm umstellen. Es zählt der jetzige Stand, nicht der vom letzten Setup.
UsePreviousTasks=no
#ifdef Signieren
; Installer und Deinstallationsprogramm. SendHelp.exe signiert bauen.ps1 vorher.
SignTool=signatur
SignedUninstaller=yes
#endif

[Languages]
Name: "de"; MessagesFile: "compiler:Languages\German.isl"

[Tasks]
Name: "autostart"; Description: "Mit Windows starten"
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
Source: "{#Exe}"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#Titel}"; Filename: "{app}\SendHelp.exe"
Name: "{autodesktop}\{#Titel}"; Filename: "{app}\SendHelp.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SendHelp.exe"; Flags: nowait

[UninstallDelete]
; Reste eines unterbrochenen Updates.
Type: files; Name: "{app}\SendHelp.neu.exe*"
Type: files; Name: "{app}\SendHelp.exe.alt"

[Code]
const
  { Dieselben Einträge wie in Autostart.cs. }
  Start = '{#Zweig}\Run';
  Freigabe = '{#Zweig}\Explorer\StartupApproved\Run';
  Eintrag = 'SendHelp';

var
  Gefragt: Boolean;

{ Ungerade heißt: im Task-Manager abgeschaltet. }
function AutostartAn: Boolean;
var
  Befehl: String;
  Stand: AnsiString;
begin
  Result := RegQueryStringValue(HKCU, Start, Eintrag, Befehl);
  if Result and RegQueryBinaryValue(HKCU, Freigabe, Eintrag, Stand) and (Length(Stand) > 0) then
    Result := Ord(Stand[1]) mod 2 = 0;
end;

procedure AutostartEntfernen;
begin
  RegDeleteValue(HKCU, Start, Eintrag);
  RegDeleteValue(HKCU, Freigabe, Eintrag);
end;

{ Beendet SendHelp.exe, beim Installieren auch die aus einem anderen Ordner: Sonst zeigte die neue nur deren Fenster. }
function ProgrammBeenden(NurHier: Boolean): Boolean;
var
  Wmi, Liste, Prozess: Variant;
  Pfad, Suche: String;
  I, Versuch: Integer;
begin
  Result := False;
  Pfad := ExpandConstant('{app}\');
  StringChangeEx(Pfad, '\', '\\', True);
  Suche := 'SELECT * FROM Win32_Process WHERE ';
  if NurHier then
    Suche := Suche + 'ExecutablePath = "' + Pfad + 'SendHelp.exe"'
  else
    Suche := Suche + 'Name = "SendHelp.exe"';
  try
    Wmi := CreateOleObject('WbemScripting.SWbemLocator');
    Wmi := Wmi.ConnectServer('.', 'root\cimv2');
    for Versuch := 1 to 20 do begin
      Liste := Wmi.ExecQuery(Suche);
      { Die eines anderen Benutzers lässt sich nicht beenden und stört auch nicht. }
      if (Liste.Count = 0) or (not NurHier and not CheckForMutexes('{#Sperre}')) then begin
        Result := True;
        Exit;
      end;
      for I := 0 to Liste.Count - 1 do begin
        Prozess := Liste.ItemIndex(I);
        Prozess.Terminate;
      end;
      Sleep(250);
    end;
  except
    Log('Beenden: ' + GetExceptionMessage);
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpSelectTasks) and not Gefragt then begin
    Gefragt := True;
    if FileExists(ExpandConstant('{app}\SendHelp.exe')) and not AutostartAn then
      WizardSelectTasks('!autostart');
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if CheckForMutexes('{#Sperre}') and not WizardSilent then
    if MsgBox('SendHelp läuft gerade und wird für die Installation beendet. Noch nicht gesendeter Text geht dabei verloren.' + #13#10#13#10 + 'Fortfahren?', mbConfirmation, MB_YESNO) <> IDYES then begin
      Result := 'SendHelp läuft noch. Es wurde nichts geändert.';
      Exit;
    end;
#ifdef Probe
  if not ProgrammBeenden(True) then
#else
  if not ProgrammBeenden(False) then
#endif
    Result := 'SendHelp ließ sich nicht beenden. Bitte über das Symbol im Infobereich beenden und erneut versuchen.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then begin
    AutostartEntfernen;
    if WizardIsTaskSelected('autostart') then
      if not RegWriteStringValue(HKCU, Start, Eintrag, '"' + ExpandConstant('{app}\SendHelp.exe') + '"') then
        Log('Der Autostart ließ sich nicht eintragen.');
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Befehl: String;
begin
  if CurUninstallStep = usUninstall then begin
    ProgrammBeenden(True);
    { Ein Eintrag für eine Datei an anderer Stelle gehört nicht zu dieser Installation. }
    if RegQueryStringValue(HKCU, Start, Eintrag, Befehl) and (CompareText(Befehl, '"' + ExpandConstant('{app}\SendHelp.exe') + '"') = 0) then
      AutostartEntfernen;
#ifndef Probe
    if FileExists(ExpandConstant('{userappdata}\SendHelp\empfaenger.dat')) and not UninstallSilent then
      if MsgBox('Auch die Verbindung zum Server löschen? Bei einer neuen Installation brauchst du dann wieder die Adresse und einen Schlüssel.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then begin
        DeleteFile(ExpandConstant('{userappdata}\SendHelp\empfaenger.dat'));
        RemoveDir(ExpandConstant('{userappdata}\SendHelp'));
      end;
#endif
  end;
end;
