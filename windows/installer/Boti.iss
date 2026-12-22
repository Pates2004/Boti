#ifndef PayloadDir
  #error Run Build.ps1 to prepare the application files.
#endif
#ifndef BuildVersion
  #define BuildVersion "1.0.3"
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
SetupLogging=yes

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
Filename: "{app}\Boti.exe"; Description: "Otwórz Boti"; Flags: postinstall nowait skipifsilent runasoriginaluser; Check: CanOpenBoti

[UninstallDelete]
Type: files; Name: "{app}\.boti-install"

[Code]
const
  UninstallKey = 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{DB49CF71-F01B-4B5A-A88C-8E9FC2D10217}_is1';

var
  ResumeService: Boolean;
  RuntimeChecked: Boolean;
  InstallCompleted: Boolean;
  InstallFailed: Boolean;
  PreviousDir: String;
  PreviousUninstaller: String;
  HelperError: String;

function RunHelper(Folder, Command: String; var ExitCode: Integer): Boolean;
var
  ReportFile: String;
  Details: TArrayOfString;
  Index: Integer;
begin
  ReportFile := ExpandConstant('{tmp}\boti-helper-error.txt');
  DeleteFile(ReportFile);
  HelperError := '';
  Result := Exec(AddBackslash(Folder) + 'Boti.exe', Command + ' --setup-report "' + ReportFile + '"', Folder,
    SW_HIDE, ewWaitUntilTerminated, ExitCode);
  if not Result then
    HelperError := SysErrorMessage(ExitCode)
  else if LoadStringsFromFile(ReportFile, Details) then
  begin
    for Index := 0 to GetArrayLength(Details) - 1 do
    begin
      if Index > 0 then
        HelperError := HelperError + #13#10;
      HelperError := HelperError + Details[Index];
    end;
  end;
  if HelperError <> '' then
    Log('Boti ' + Command + ': ' + HelperError)
  else if not Result or ((ExitCode <> 0) and (ExitCode <> 10)) then
  begin
    HelperError := Format('Pomocnik Boti zwrócił kod %d.', [ExitCode]);
    Log('Boti ' + Command + ': ' + HelperError);
  end;
end;

function RunServiceSetup(Command: String; var ExitCode: Integer): Boolean;
begin
  Result := RunHelper(ExpandConstant('{app}'), Command, ExitCode);
end;

function RunSetupHelper(Command: String; var ExitCode: Integer): Boolean;
begin
  Result := RunHelper(ExpandConstant('{tmp}'), Command, ExitCode);
end;

function SetupFailure(MessageText: String): String;
begin
  Result := MessageText;
  if HelperError <> '' then
    Result := Result + #13#10#13#10 + HelperError;
end;

function CanOpenBoti(): Boolean;
begin
  Result := not InstallFailed;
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
    Result := SetupFailure('Instalator nie może użyć wybranego folderu.');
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
  if IsRelocation then
  begin
    if not RunSetupHelper('--setup-check-source "' + PreviousDir + '" "' + PreviousUninstaller + '"', ExitCode) or
       (ExitCode <> 0) then
      Result := SetupFailure('Nie udało się sprawdzić poprzedniej instalacji Boti.');
  end
  else if PreviousDir <> '' then
  begin
    if not RunSetupHelper('--setup-stop "' + PreviousDir + '"', ExitCode) or
       ((ExitCode <> 0) and (ExitCode <> 10)) then
      Result := SetupFailure('Nie udało się zatrzymać poprzedniej usługi Boti.')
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
    RaiseException(SetupFailure('Nie udało się przenieść istniejącej instalacji Boti.'));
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
  if not RunServiceSetup(Command, ExitCode) or ((ExitCode <> 0) and (ExitCode <> 11)) then
  begin
    InstallFailed := True;
    SuppressibleMsgBox(SetupFailure('Instalacja Boti jest niekompletna. Windows nie przygotował usługi pomocnika.'),
      mbError, MB_OK, IDOK);
    Exit;
  end;
  InstallCompleted := True;
  if ExitCode = 11 then
    SuppressibleMsgBox(SetupFailure('Zainstalowano Boti. Windows zgłosił problem z ustawieniami lub uruchomieniem pomocnika.'),
      mbInformation, MB_OK, IDOK);
  if IsRelocation then
    if not RunServiceSetup('--setup-clean-source "' + PreviousDir + '"', ExitCode) or (ExitCode <> 0) then
      Log('Boti kept the previous profile files because safe cleanup could not be confirmed.');
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if (CurPageID = wpFinished) and InstallFailed then
  begin
    WizardForm.FinishedHeadingLabel.Caption := 'Nie ukończono instalacji Boti';
    WizardForm.FinishedLabel.Caption := 'Szczegóły błędu zapisano w logu instalatora w folderze tymczasowym Windows.';
  end;
end;

function GetCustomSetupExitCode(): Integer;
begin
  Result := 0;
  if InstallFailed then
    Result := 20;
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
    SuppressibleMsgBox(SetupFailure('Windows nie usunął usługi pomocnika Boti.'), mbError, MB_OK, IDOK);
end;
