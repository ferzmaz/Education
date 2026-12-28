; The Windows installer, also used by the Update button. Built by release.ps1 with Inno Setup.
;   <folder>\app   the program, exchanged as a whole
;   <folder>\data  the learner's words and statistics, never touched here, not even when uninstalling
#ifndef Version
  #error Pass /DVersion=1.2.3
#endif
#ifndef Candidate
  #error Pass /DCandidate=<folder with the checked program>
#endif

[Setup]
AppId={{6E6B2B0E-6B0B-4E0C-9C53-7A3C2D5F9A41}
AppName=Education
AppVersion={#Version}
AppVerName=Education {#Version}
AppPublisher=ferzmaz
AppPublisherURL=https://github.com/ferzmaz/Education
AppSupportURL=https://github.com/ferzmaz/Education/issues
AppUpdatesURL=https://github.com/ferzmaz/Education/releases
VersionInfoVersion={#Version}
DefaultDirName={localappdata}\Programs\Education
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
DisableProgramGroupPage=yes
DirExistsWarning=no
UsePreviousAppDir=yes
UninstallFilesDir={app}\uninstall
UninstallDisplayIcon={app}\app\Education.exe
UninstallDisplayName=Education
SetupIconFile=..\src\Education.Desktop\Education.ico
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
CloseApplications=no
SetupMutex={code:Lock}
OutputBaseFilename=Education-Setup

[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "ru"; MessagesFile: "compiler:Languages\Russian.isl"
Name: "uk"; MessagesFile: "compiler:Languages\Ukrainian.isl"
Name: "sk"; MessagesFile: "compiler:Languages\Slovak.isl"

[CustomMessages]
en.Running=Education is still running. Exit it: right-click its icon near the clock, then Exit application. Then try again.
ru.Running=Education ещё работает. Закройте программу: правой кнопкой по значку возле часов, затем «Выйти из приложения». После этого повторите.
uk.Running=Education ще працює. Закрийте програму: правою кнопкою по значку біля годинника, потім «Выйти из приложения» або Exit application. Після цього повторіть.
sk.Running=Education ešte beží. Ukončite ho: pravým tlačidlom na ikonu pri hodinách a Exit application. Potom to skúste znova.
en.Foreign=This folder already contains another program in its "app" folder. Please choose a different folder.
ru.Foreign=В этой папке уже есть другая программа в папке app. Выберите другое место.
uk.Foreign=У цій теці вже є інша програма в теці app. Виберіть інше місце.
sk.Foreign=V tomto priečinku už je iný program v priečinku app. Vyberte iné miesto.
en.Broken=The new version does not start on this computer. If Education was installed before, that version is back.
ru.Broken=Новая версия не запускается на этом компьютере. Если Education уже была установлена, прежняя версия возвращена.
uk.Broken=Нова версія не запускається на цьому комп'ютері. Якщо Education вже була встановлена, попередню версію повернуто.
sk.Broken=Nová verzia sa na tomto počítači nespustí. Ak bol Education už nainštalovaný, vrátila sa predchádzajúca verzia.
en.Kept=Your words and statistics were not deleted. They are in:
ru.Kept=Слова и статистика не удалены. Они лежат здесь:
uk.Kept=Слова і статистику не видалено. Вони тут:
sk.Kept=Vaše slová a štatistiky neboli odstránené. Nájdete ich tu:

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: "{#Candidate}\*"; DestDir: "{app}\app"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{autoprograms}\Education"; Filename: "{app}\app\Education.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Education"; Filename: "{app}\app\Education.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\app\Education.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,Education}"; Flags: nowait postinstall skipifsilent; Check: Installed

[UninstallDelete]
Type: filesandordirs; Name: "{app}\app"

[Code]
var
  First, Moved, Finished, Passed: Boolean;

function Current: String; begin Result := ExpandConstant('{app}\app'); end;
function Previous: String; begin Result := ExpandConstant('{app}\app.previous'); end;
{ The two files every version of this program has. Another program with an Education.exe is not ours to replace. }
function Ours(Folder: String): Boolean; begin Result := FileExists(Folder + '\Education.exe') and FileExists(Folder + '\Education.Core.dll'); end;
function IsUpdate: Boolean; begin Result := ExpandConstant('{param:UPDATE|0}') = '1'; end;

{ Windows does not move a folder that is the working folder of a process, and versions before 1.3.1 start this installer in their own "app".
  So an update first starts itself again in a neutral folder and leaves. Only the second one holds the lock of a real installation. }
function Second: Boolean; begin Result := ExpandConstant('{param:SECOND|0}') = '1'; end;
function Lock(Param: String): String;
begin
  Result := 'Education-Setup-6E6B2B0E';
  if IsUpdate and not Second then Result := Result + '-first';
end;
function InitializeSetup: Boolean;
var
  Code, I: Integer;
  Dir, Report: String;
begin
  Result := True;
  Dir := RemoveBackslashUnlessRoot(ExpandConstant('{param:DIR|}'));
  if not IsUpdate or Second or (Dir = '') then Exit;
  Report := ExpandConstant('{param:LOG|}');
  if Report <> '' then Report := ' /LOG="' + ChangeFileExt(Report, '') + '-2.log"';
  { Windows refuses to start this file directly from here, but not through cmd. When even cmd does not start, the installation is tried from here. }
  Passed := Exec(ExpandConstant('{cmd}'), '/d /c start "" /D "' + ExpandConstant('{win}') + '" "' + ExpandConstant('{srcexe}') + '" /SILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE=1 /SECOND=1 /DIR="' + Dir + '"' + Report, ExpandConstant('{win}'), SW_HIDE, ewWaitUntilTerminated, Code);
  Result := not Passed;
  if not Passed then Exit;
  for I := 1 to 240 do
  begin
    if CheckForMutexes('Education-Setup-6E6B2B0E') then begin Log('started again in a neutral folder'); Exit; end;
    Sleep(250);
  end;
  { It never came. The learner gets the program back; should it still come, it finds the program running and changes nothing. }
  Log('was not started again');
  if FileExists(Dir + '\app\Education.exe') then Exec(Dir + '\app\Education.exe', '', Dir, SW_SHOWNORMAL, ewNoWait, Code);
end;

{ How far an installation is, so that the next one can continue after a power cut. Without this file the folders are not ours to change.
  first: there was no program, or it was being removed; "app" may be partial. update: the previous program is whole, in "app.previous" or still in "app".
  clean: the new program in "app" has been checked, "app.previous" may be partial. }
function StateFile: String; begin Result := ExpandConstant('{app}\install.state'); end;
function State: String;
var
  Text: AnsiString;
begin
  Result := '';
  if not FileExists(StateFile) then Exit;
  if not LoadStringFromFile(StateFile, Text) then begin Result := 'locked'; Exit; end;
  Result := Trim(String(Text));
  { An empty note after a power cut. SettleUpdate finds out what is whole. }
  if (Result <> 'first') and (Result <> 'clean') then Result := 'update';
end;
function SetState(Text: String): Boolean; begin Result := SaveStringToFile(StateFile, AnsiString(Text), False); end;

{ Each returns True only when everything is as it was before the installation. }
function Recover: Boolean;
begin
  if DirExists(Previous) then
  begin
    if DirExists(Current) then DelTree(Current, True, True, True);
    Result := not DirExists(Current) and RenameFile(Previous, Current);
  end
  else Result := True;
  if Result then DeleteFile(StateFile);
end;
function RemovePartial: Boolean;
begin
  if DirExists(Current) then DelTree(Current, True, True, True);
  Result := not DirExists(Current);
  if Result then DeleteFile(StateFile);
end;
function RemovePrevious: Boolean;
begin
  if DirExists(Previous) then DelTree(Previous, True, True, True);
  Result := not DirExists(Previous);
  if Result then DeleteFile(StateFile);
end;

{ Starts the program without a window and without data. The previous one stays until this has worked with the new one. }
function SetEnvironmentVariable(Name, Value: String): Boolean; external 'SetEnvironmentVariableW@kernel32.dll stdcall';
function Runs(Folder: String): Boolean;
var
  Code: Integer;
begin
  SetEnvironmentVariable('DOTNET_DISABLE_GUI_ERRORS', '1');
  Result := Ours(Folder) and Exec(Folder + '\Education.exe', '--self-check', Folder, SW_HIDE, ewWaitUntilTerminated, Code) and (Code = 0);
  Log(ExtractFileName(Folder) + ', the program starts: ' + IntToStr(Ord(Result)));
end;

{ Fails while the program runs, because Windows does not move a folder with files in use. }
function SetAside(Seconds: Integer): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 0 to Seconds * 2 do
  begin
    if RenameFile(Current, Previous) then begin Result := True; Exit; end;
    Sleep(500);
  end;
end;

{ A power cut can also lose the last note, so "update" may be left although one of the folders is already partly deleted. }
function SettleUpdate: Boolean;
begin
  if DirExists(Previous) then
  begin
    if Runs(Previous) or (Ours(Previous) and not Runs(Current)) then begin Result := Recover; Exit; end;
    if Ours(Current) then begin Result := RemovePrevious; Exit; end;
    if DirExists(Previous) then DelTree(Previous, True, True, True);
    Result := not DirExists(Previous) and RemovePartial;
  end
  else if Ours(Current) then Result := Recover
  else Result := RemovePartial;
end;

{ Finishes what an interrupted installation or removal has left. }
function Settle: Boolean;
begin
  if State = 'first' then Result := RemovePartial
  else if State = 'update' then Result := SettleUpdate
  else if State = 'clean' then Result := RemovePrevious
  else Result := State = '';
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Wait: Integer;
begin
  Result := '';
  if not Settle then begin Result := CustomMessage('Running'); Exit; end;
  if DirExists(Previous) or (DirExists(Current) and not Ours(Current)) then begin Result := CustomMessage('Foreign'); Exit; end;
  ForceDirectories(ExpandConstant('{app}'));
  if not DirExists(Current) then
  begin
    First := SetState('first');
    if not First then Result := SysErrorMessage(DLLGetLastError);
    Exit;
  end;
  if not SetState('update') then begin Result := SysErrorMessage(DLLGetLastError); Exit; end;
  if IsUpdate then Wait := 120 else Wait := 2;
  Moved := SetAside(Wait);
  if not Moved then begin DeleteFile(StateFile); Result := CustomMessage('Running'); end;
end;

{ Nothing half done stays: the previous program is back, or there is none if there was none. }
procedure GiveUp;
begin
  if Moved then Moved := not Recover;
  if First then
  begin
    First := not RemovePartial;
    RemoveDir(ExpandConstant('{app}'));
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Code: Integer;
begin
  if CurStep = ssPostInstall then
  begin
    Finished := Runs(Current);
    if Finished then
    begin
      if SetState('clean') then RemovePrevious;
    end
    else
    begin
      GiveUp;
      SuppressibleMsgBox(CustomMessage('Broken'), mbError, MB_OK, IDOK);
    end;
  end;
  if (CurStep = ssDone) and Finished and IsUpdate then
    Exec(Current + '\Education.exe', '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code);
end;

function Installed: Boolean; begin Result := Finished; end;
function GetCustomSetupExitCode: Integer; begin if Finished then Result := 0 else Result := 1; end;

procedure DeinitializeSetup;
var
  Code: Integer;
begin
  if Finished or Passed then Exit;
  GiveUp;
  { An update that could not be installed gives the learner the previous program back. }
  if IsUpdate and Ours(Current) and not DirExists(Previous) then
    Exec(Current + '\Education.exe', '', ExpandConstant('{app}'), SW_SHOWNORMAL, ewNoWait, Code);
end;

function InitializeUninstall: Boolean;
begin
  Result := Settle;
  if not Result then begin SuppressibleMsgBox(CustomMessage('Running'), mbError, MB_OK, IDOK); Exit; end;
  if not DirExists(Current) then Exit;
  Result := Ours(Current) and not DirExists(Previous);
  if not Result then begin SuppressibleMsgBox(CustomMessage('Foreign'), mbError, MB_OK, IDOK); Exit; end;
  { Windows does not rename the folder while the program runs. }
  Result := SetState('update');
  if not Result then begin SuppressibleMsgBox(SysErrorMessage(DLLGetLastError), mbError, MB_OK, IDOK); Exit; end;
  Result := RenameFile(Current, Previous);
  if Result then Result := Recover else DeleteFile(StateFile);
  if not Result then SuppressibleMsgBox(CustomMessage('Running'), mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Start: String;
begin
  { After the question "are you sure": from here on the program is partial. }
  if (CurUninstallStep = usUninstall) and DirExists(Current) and not Ours(Current) then
  begin
    SuppressibleMsgBox(CustomMessage('Foreign'), mbError, MB_OK, IDOK);
    Abort;
  end;
  if (CurUninstallStep = usUninstall) and DirExists(Current) and not SetState('first') then
  begin
    SuppressibleMsgBox(SysErrorMessage(DLLGetLastError), mbError, MB_OK, IDOK);
    Abort;
  end;
  { The program makes the startup entry itself. Another copy of it may own the entry. }
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EducationVocabulary', Start)
    and (Pos(Lowercase(Current + '\Education.exe'), Lowercase(Start)) > 0) then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', 'EducationVocabulary');
  { A file that was in use is left: the note stays, so that the next installation can clean up. }
  if (CurUninstallStep = usPostUninstall) and not DirExists(Current) then
  begin
    DeleteFile(StateFile);
    RemoveDir(ExpandConstant('{app}'));
  end;
  if (CurUninstallStep = usPostUninstall) and DirExists(ExpandConstant('{app}\data')) then
    SuppressibleMsgBox(CustomMessage('Kept') + #13#10 + ExpandConstant('{app}\data'), mbInformation, MB_OK, IDOK);
end;
