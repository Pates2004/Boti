#ifndef PayloadDir
  #error Run Build.ps1 to prepare the application files.
#endif
#ifndef BuildVersion
  #define BuildVersion "1.0.1"
#endif

[Setup]
AppId={{DB49CF71-F01B-4B5A-A88C-8E9FC2D10217}
AppName=Boti
AppVersion={#BuildVersion}
VersionInfoVersion={#BuildVersion}
DefaultDirName={autopf}\Boti Windows
DisableDirPage=yes
UsePreviousAppDir=no
DefaultGroupName=Boti
DisableProgramGroupPage=yes
DisableWelcomePage=no
PrivilegesRequired=admin
ArchitecturesAllowed=x64
ArchitecturesInstallIn64BitMode=x64
MinVersion=10.0.17763
UninstallDisplayIcon={app}\Boti.exe
CloseApplications=yes
CloseApplicationsFilter=Boti.exe
RestartApplications=no
SetupIconFile=Boti.ico
OutputDir=..\..\Installfiles
OutputBaseFilename=Boti-{#BuildVersion}-Setup-x64
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Languages]
Name: "polish"; MessagesFile: "compiler:Languages\Polish.isl"

[Files]
Source: "{#PayloadDir}\desktop\Boti.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PayloadDir}\BotiAgent\*"; DestDir: "{app}\Agent"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#PayloadDir}\Licenses\*.txt"; DestDir: "{app}\Licenses"; Flags: ignoreversion
Source: "..\..\readme.txt"; DestDir: "{app}"; DestName: "Instrukcja.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\Boti\Boti"; Filename: "{app}\Boti.exe"; WorkingDir: "{app}"
Name: "{autoprograms}\Boti\Ustawienia"; Filename: "{app}\Boti.exe"; Parameters: "--settings"; WorkingDir: "{app}"
Name: "{autoprograms}\Boti\Instrukcja"; Filename: "{app}\Instrukcja.txt"

[Run]
Filename: "{app}\Boti.exe"; Description: "Otwórz Boti"; Flags: postinstall nowait skipifsilent runasoriginaluser

[Code]
var
  ResumeService: Boolean;

function RunServiceSetup(Command: String; var ExitCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{app}\Boti.exe'), Command, ExpandConstant('{app}'),
    SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := '';
  ResumeService := False;
  if CompareText(ExpandConstant('{app}'), ExpandConstant('{autopf}\Boti Windows')) <> 0 then
  begin
    Result := 'Boti wymaga własnego folderu w Program Files.';
    Exit;
  end;
  if not FileExists(ExpandConstant('{tmp}\Boti.exe')) then
    ExtractTemporaryFile('Boti.exe');
  if not Exec(ExpandConstant('{tmp}\Boti.exe'), '--setup-check-runtime', ExpandConstant('{tmp}'),
    SW_SHOWNORMAL, ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) then
  begin
    Result := 'Zainstaluj .NET Desktop Runtime 10 (x64) i ponów instalację Boti.';
    Exit;
  end;
  if FileExists(ExpandConstant('{app}\Boti.exe')) then
  begin
    if not RunServiceSetup('--setup-stop', ExitCode) or ((ExitCode <> 0) and (ExitCode <> 10)) then
      Result := 'Nie udało się zatrzymać poprzedniej usługi Boti.'
    else
      ResumeService := ExitCode = 10;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Command: String;
  ExitCode: Integer;
begin
  if CurStep <> ssPostInstall then
    Exit;
  Command := '--setup-install';
  if ResumeService then
    Command := Command + ' --resume';
  if not RunServiceSetup(Command, ExitCode) or (ExitCode <> 0) then
    RaiseException('Windows nie przygotował usługi pomocnika Boti.');
end;

function InitializeUninstall(): Boolean;
var
  ExitCode: Integer;
begin
  Result := RunServiceSetup('--setup-remove', ExitCode) and (ExitCode = 0);
  if not Result then
    MsgBox('Windows nie usunął usługi pomocnika Boti. Sprawdź ją w usługach Windows.', mbError, MB_OK);
end;
