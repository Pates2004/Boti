#ifndef PayloadDir
  #error Run Build.ps1 to prepare the application files.
#endif
#ifndef BuildVersion
  #define BuildVersion "1.0.2"
#endif

[Setup]
AppId={{DB49CF71-F01B-4B5A-A88C-8E9FC2D10217}
AppName=Boti
AppVersion={#BuildVersion}
VersionInfoVersion={#BuildVersion}
DefaultDirName={autopf}\Boti Windows
DisableDirPage=no
UsePreviousAppDir=yes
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
Source: "..\..\readme.txt"; DestDir: "{app}"; DestName: "Instrukcja.txt"; Flags: ignoreversion; AfterInstall: RelocatePreviousInstallation

[Icons]
Name: "{autoprograms}\Boti\Boti"; Filename: "{app}\Boti.exe"; WorkingDir: "{app}"
Name: "{autoprograms}\Boti\Ustawienia"; Filename: "{app}\Boti.exe"; Parameters: "--settings"; WorkingDir: "{app}"
Name: "{autoprograms}\Boti\Instrukcja"; Filename: "{app}\Instrukcja.txt"

[Run]
Filename: "{app}\Boti.exe"; Description: "Otwórz Boti"; Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallDelete]
Type: files; Name: "{app}\.boti-install"

[Code]
const
  UninstallKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{DB49CF71-F01B-4B5A-A88C-8E9FC2D10217}_is1';

var
  ResumeService: Boolean;
  RuntimeChecked: Boolean;
  InstallCompleted: Boolean;
  PreviousDir: String;
  PreviousUninstaller: String;

function RunServiceSetup(Command: String; var ExitCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{app}\Boti.exe'), Command, ExpandConstant('{app}'),
    SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

function RunSetupHelper(Command: String; var ExitCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{tmp}\Boti.exe'), Command, ExpandConstant('{tmp}'),
    SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

procedure InitializeWizard();
begin
  if RegQueryStringValue(HKLM64, UninstallKey, 'Inno Setup: App Path', PreviousDir) then
  begin
    RegQueryStringValue(HKLM64, UninstallKey, 'UninstallString', PreviousUninstaller);
    PreviousUninstaller := RemoveQuotes(PreviousUninstaller);
  end
  else if not RegQueryStringValue(HKLM64, 'SOFTWARE\Boti Windows', 'InstallDirectory', PreviousDir) then
  begin
    if FileExists(ExpandConstant('{autopf}\Boti Windows\Data\settings.json')) or
       FileExists(ExpandConstant('{autopf}\Boti Windows\Boti.exe')) then
      PreviousDir := ExpandConstant('{autopf}\Boti Windows');
  end;
  PreviousDir := RemoveBackslashUnlessRoot(PreviousDir);
  if (PreviousUninstaller = '') and not DirExists(PreviousDir) then
    PreviousDir := '';
end;

function IsRelocation(): Boolean;
begin
  Result := (PreviousDir <> '') and
    (CompareText(PreviousDir, RemoveBackslashUnlessRoot(WizardDirValue)) <> 0);
end;

function EnsureDesktopRuntime(): Boolean;
var
  ExitCode: Integer;
begin
  Result := True;
  if RuntimeChecked then
    Exit;
  if not FileExists(ExpandConstant('{tmp}\Boti.exe')) then
    ExtractTemporaryFile('Boti.exe');
  RuntimeChecked := Exec(ExpandConstant('{tmp}\Boti.exe'), '--setup-check-runtime', ExpandConstant('{tmp}'),
    SW_SHOWNORMAL, ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
  Result := RuntimeChecked;
end;

function CheckDestination(Command: String): String;
var
  ExitCode: Integer;
begin
  Result := '';
  if not EnsureDesktopRuntime then
  begin
    Result := 'Zainstaluj .NET Desktop Runtime 10 (x64) i ponów instalację Boti.';
    Exit;
  end;
  if not RunSetupHelper(Command + ' "' + RemoveBackslashUnlessRoot(WizardDirValue) + '" "' + PreviousDir + '"',
    ExitCode) or (ExitCode <> 0) then
    Result := 'Wybierz osobny, zabezpieczony folder na lokalnym dysku NTFS. Możesz użyć domyślnego folderu lub wpisać ścieżkę nowego folderu.';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  ErrorText: String;
begin
  Result := True;
  if CurPageID <> wpSelectDir then
    Exit;
  ErrorText := CheckDestination('--setup-check-directory');
  if ErrorText <> '' then
  begin
    MsgBox(ErrorText, mbError, MB_OK);
    Result := False;
  end;
end;

procedure RegisterExtraCloseApplicationsResources();
begin
  if IsRelocation and FileExists(AddBackslash(PreviousDir) + 'Boti.exe') then
    RegisterExtraCloseApplicationsResource(False, AddBackslash(PreviousDir) + 'Boti.exe');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ExitCode: Integer;
begin
  Result := CheckDestination('--setup-prepare');
  if Result <> '' then
    Exit;
  if (PreviousDir <> '') and not IsRelocation then
  begin
    if not RunSetupHelper('--setup-stop "' + PreviousDir + '"', ExitCode) or
       ((ExitCode <> 0) and (ExitCode <> 10)) then
      Result := 'Nie udało się zatrzymać poprzedniej usługi Boti.'
    else
      ResumeService := ResumeService or (ExitCode = 10);
  end;
end;

procedure RelocatePreviousInstallation();
var
  ExitCode: Integer;
begin
  if not IsRelocation then
    Exit;
  if not RunServiceSetup('--setup-relocate "' + PreviousDir + '" "' + PreviousUninstaller + '"', ExitCode) or
     ((ExitCode <> 0) and (ExitCode <> 10)) then
    RaiseException('Nie udało się przenieść istniejącej instalacji Boti. Sprawdź log instalatora.');
  ResumeService := ExitCode = 10;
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
    Command := Command + ' --resume'
  else if IsRelocation and (PreviousUninstaller <> '') then
    Command := Command + ' --keep-stopped';
  if not RunServiceSetup(Command, ExitCode) or (ExitCode <> 0) then
    RaiseException('Windows nie przygotował usługi pomocnika Boti.');
  InstallCompleted := True;
  if IsRelocation then
    if not RunServiceSetup('--setup-clean-source "' + PreviousDir + '"', ExitCode) or (ExitCode <> 0) then
      Log('Boti kept the previous profile files because safe cleanup could not be confirmed.');
end;

procedure DeinitializeSetup();
var
  ExitCode: Integer;
begin
  if ResumeService and (PreviousDir <> '') and not InstallCompleted then
    RunSetupHelper('--setup-resume-at "' + PreviousDir + '"', ExitCode);
end;

function InitializeUninstall(): Boolean;
var
  ExitCode: Integer;
begin
  Result := RunServiceSetup('--setup-remove', ExitCode) and (ExitCode = 0);
  if not Result then
    MsgBox('Windows nie usunął usługi pomocnika Boti. Sprawdź ją w usługach Windows.', mbError, MB_OK);
end;
