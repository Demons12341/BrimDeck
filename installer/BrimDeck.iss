; BrimDeck installer. Build it with scripts/Publish-Release.ps1, which passes AppVersion and SourceDir.
; The other defines exist so scripts/Test-AppUpdate.ps1 can install an isolated copy under its own identity.
;
; Install:   install mode (current user / all users) -> folder -> Install -> finished page with
;            "create desktop shortcut" and "run BrimDeck". The Start menu shortcut is always created.
; Update:    the installed version is saved and uninstalled (keeping data), then the new one is installed. When the
;            new one cannot be installed, the saved version is put back and, after an in-app update, started again.
; Uninstall: one dialog with an unchecked "delete user data" box -> uninstall -> "uninstalled" message.
; PATH:      installing adds the application folder to PATH (the user's, or the machine's when installing for all users),
;            uninstalling takes it out; an update leaves PATH alone unless the folder changed. BrimDeck's settings say
;            when the folder is not in PATH and offer to add it.

#ifndef AppVersion
  #error Define AppVersion, for example /DAppVersion=0.2.0
#endif
#ifndef SourceDir
  #error Define SourceDir as the folder produced by dotnet publish
#endif
; The Windows file version takes numbers only, so a prerelease label ("0.3.0-beta.1") is left out of it.
#if Pos("-", AppVersion) > 0
  #define FileVersion Copy(AppVersion, 1, Pos("-", AppVersion) - 1)
#else
  #define FileVersion AppVersion
#endif
; Must match GitHubUpdates.InstallerAppId. Never change it, or updates install a second copy.
#ifndef AppId
  #define AppId "9D9AD6ED-CF62-4527-A587-6DBE94A74B9E"
#endif
#ifndef AppName
  #define AppName "BrimDeck"
#endif
#ifndef MainExe
  #define MainExe "BrimDeck.exe"
#endif
; Settings, secrets and caches. Installing and updating never touch this folder; uninstalling deletes it on request.
#ifndef DataDir
  #define DataDir "{localappdata}\BrimDeck"
#endif
; The app holds Local\BrimDeck.Instance.<user name> while it runs (App.OnStartup).
#ifndef MutexPrefix
  #define MutexPrefix "BrimDeck.Instance."
#endif
#ifndef MoveMutexPrefix
  #define MoveMutexPrefix "BrimDeck.Moving."
#endif
; Value the app writes under HKCU\...\Run for launch at startup (StartupRegistration).
#ifndef RunValue
  #define RunValue "BrimDeck"
#endif
#ifndef AppUserModelId
  #define AppUserModelId "BrimDeck.Desktop"
#endif
; The value of the Environment key that holds PATH: the application folder is added to it, so that a terminal finds
; brim.exe (SetCommandPath). The installer test names another value and so never touches the real PATH.
#ifndef PathValue
  #define PathValue "Path"
#endif
#ifndef Compression
  #define Compression "lzma2/max"
#endif
#define UninstallKey "Software\Microsoft\Windows\CurrentVersion\Uninstall\{" + AppId + "}_is1"
; Written beside the installer an in-app update downloaded when the update fails; the restarted app then says so.
; Must match PortableUpdate.FailureFile.
#define FailureFile "restart-failure.txt"

[Setup]
AppId={{{#AppId}}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=MoFeng2223
AppPublisherURL=https://github.com/MoFeng2223/BrimDeck
AppSupportURL=https://github.com/MoFeng2223/BrimDeck/issues
AppUpdatesURL=https://github.com/MoFeng2223/BrimDeck/releases
AppCopyright=Copyright (C) MoFeng2223
VersionInfoVersion={#FileVersion}
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\{#MainExe}
; Installs for the current user by default, so in-app updates run without an administrator prompt.
; The first dialog lets the user install for all users instead; later updates keep the chosen mode and folder.
PrivilegesRequired=lowest
PrivilegesRequiredOverridesAllowed=dialog commandline
DefaultDirName={autopf}\{#AppName}
; Missing folders are created without asking. A reinstall starts at the previous folder and may choose another one,
; because the installed version is removed first (PrepareToInstall).
DisableDirPage=no
DisableReadyPage=yes
DisableProgramGroupPage=yes
; Match the Windows API target in BrimDeck.csproj (Windows 10 version 2004).
MinVersion=10.0.19041
SetupArchitecture=x64
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
WizardStyle=modern dynamic
SetupIconFile=..\src\BrimDeck\Assets\BrimDeck.ico
RestartApplications=no
; Writes "Setup Log <date> #nnn.txt" to %TEMP% for diagnosing failed installs and updates.
SetupLogging=yes
Compression={#Compression}
SolidCompression=yes
OutputBaseFilename={#AppName}-{#AppVersion}-Setup
; The language follows the Windows display language without asking: Chinese, Simplified or Traditional, shows
; Simplified Chinese and anything else English. A reinstall does not reuse the language of the earlier installer.
ShowLanguageDialog=no
UsePreviousLanguage=no

; English comes first, so a display language without a match falls back to it. Setup never matches a Traditional
; Chinese display language to a Simplified Chinese entry (it compares the code pages, 950 and 936), so "cht" carries
; Traditional Chinese's language ID and shows the Simplified Chinese texts.
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "chs"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"
Name: "cht"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[LangOptions]
cht.LanguageID=$0404

; Entries without a prefix are the Chinese texts for chs and cht; the en. entries after them replace them in English.
[CustomMessages]
ExitFirstTitle=请先退出 {#AppName}
ExitFirstText={#AppName} 正在运行。请右键点击任务栏通知区域中的 {#AppName} 图标，选择“退出”，然后点击“重试”。
DesktopShortcut=创建桌面快捷方式
OldVersionNotRemoved=无法卸载已安装的旧版本 {#AppName}（代码 %1）。请在 Windows 设置的“应用”中卸载后，重新运行安装程序。
OldVersionNotSaved=无法备份已安装的 {#AppName}，安装没有开始。请关闭正在使用 {#AppName} 文件夹中文件的程序，然后重试。
UninstallTitle=卸载 {#AppName}
UninstallQuestion=确定要卸载 {#AppName} 吗？
UninstallButton=卸载
DeleteUserData=删除用户数据
Uninstalled={#AppName} 已卸载。
MoveRunning=正在迁移数据。请等待迁移完成并退出 {#AppName}，然后重试。
DataRetry=部分数据未能删除。请检查磁盘连接、文件占用和访问权限，然后重试。选择“取消”将继续卸载，并保留数据位置记录以便后续清理。
DataRemaining={#AppName} 已卸载，但仍有数据未能清理。请检查以下目录及其中的 data-location.json 所记录的位置：
en.ExitFirstTitle=Quit {#AppName} first
en.ExitFirstText={#AppName} is running. Right-click the {#AppName} icon in the notification area of the taskbar, choose "Exit", then click "Retry".
en.DesktopShortcut=Create a desktop shortcut
en.OldVersionNotRemoved=The installed version of {#AppName} could not be uninstalled (code %1). Uninstall it from Apps in Windows Settings, then run Setup again.
en.OldVersionNotSaved=The installed version of {#AppName} could not be backed up, so nothing was installed. Close any program that is using files in the {#AppName} folder, then try again.
en.UninstallTitle=Uninstall {#AppName}
en.UninstallQuestion=Do you want to uninstall {#AppName}?
en.UninstallButton=Uninstall
en.DeleteUserData=Delete user data
en.Uninstalled={#AppName} was uninstalled.
en.MoveRunning=A data move is in progress. Wait for it to finish, then exit {#AppName} and retry.
en.DataRetry=Some data could not be deleted. Check the drive, close open files and check permissions, then retry. Cancel continues the uninstall and keeps the location file for later cleanup.
en.DataRemaining={#AppName} was uninstalled, but some data remains. Check the folder below and any locations listed in its data-location.json file.

; The folder's rights are settled before any file is copied into it (SecureAppDir).
[Dirs]
Name: "{app}"; AfterInstall: SecureAppDir

; Earlier versions had the WSL agent as one linux-x64 file in {app}\wsl; it now lies in {app}\wsl\<rid> for each processor and C
; library (linux-x64, linux-arm64, linux-musl-x64, linux-musl-arm64), so that ARM64 Windows, whose distributions are
; aarch64, and musl distributions such as Alpine get one too. The old file goes even if the earlier version's uninstall
; left it behind; BrimDeck itself only falls back to it while {app}\wsl\linux-x64 is missing.
[InstallDelete]
Type: files; Name: "{app}\wsl\brimdeck-agent"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

; Both shortcuts are created during installation so the uninstaller tracks and deletes them. The Start menu shortcut
; (All apps, not pinned) is always kept, so an update also restores it; the finished page removes the desktop
; shortcut when the user unchecks it (FinishShortcuts).
[Icons]
Name: "{autodesktop}\{#AppName}"; Filename: "{app}\{#MainExe}"; AppUserModelID: "{#AppUserModelId}"
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#MainExe}"; AppUserModelID: "{#AppUserModelId}"

[Run]
; An in-app update runs Setup silently with /RELAUNCH after BrimDeck has exited.
Filename: "{app}\{#MainExe}"; Flags: nowait runasoriginaluser; Check: RelaunchRequested

[Code]
var
  DesktopShortcut: Boolean;
  DesktopCheck, LaunchCheck: TNewCheckBox;
  DeleteUserData: Boolean;
  MovedDataPending, DataPending: Boolean;
  // The banners BrimDeck turned off could not all be given back (RestoreNoticeBanners): its ledger is kept for another try.
  BannersPending: Boolean;
  // The installed version as PrepareToInstall found and saved it: its folder, the copy of it, and the values of its
  // uninstall entry. DeinitializeSetup puts it back unless Installed.
  PreviousDir, BackupDir: String;
  // PATH was written (SetCommandPath): running programs are told once Setup or the uninstaller has done everything else.
  PathChanged: Boolean;
  TextNames, TextValues, NumberNames: TArrayOfString;
  NumberValues: array of Cardinal;
  Installed: Boolean;

function HasParam(const Name: String): Boolean;
var
  I: Integer;
begin
  Result := False;
  for I := 1 to ParamCount do
    if CompareText(ParamStr(I), Name) = 0 then
    begin
      Result := True;
      Exit;
    end;
end;

function RelaunchRequested: Boolean;
begin
  Result := HasParam('/RELAUNCH');
end;

function MovingData: Boolean;
begin
  Result := CheckForMutexes('Local\{#MoveMutexPrefix}' + GetUserNameString);
end;

function AppRunning: Boolean;
begin
  Result := MovingData or CheckForMutexes('Local\{#MutexPrefix}' + GetUserNameString);
end;

// Silent runs come from an in-app update, which starts Setup and then exits, so they wait for that exit.
// Interactive runs ask the user to quit BrimDeck from the tray menu.
// An in-app update (/RELAUNCH) waits however long BrimDeck takes: it has already been asked to exit, and giving up would leave
// no version running, since only Setup starts it again. Other silent runs give up after 30 seconds.
function EnsureAppClosed(Silent: Boolean): Boolean;
var
  Waited: Integer;
begin
  Result := True;
  Waited := 0;
  while AppRunning do
  begin
    if Silent then
    begin
      if (Waited >= 30000) and not RelaunchRequested then
      begin
        Result := False;
        Exit;
      end;
      Sleep(250);
      if Waited < 30000 then
        Waited := Waited + 250;
    end
    else if MovingData then
    begin
      if TaskDialogMsgBox(CustomMessage('ExitFirstTitle'), CustomMessage('MoveRunning'),
        mbError, MB_RETRYCANCEL, [], 0) = IDCANCEL then
      begin
        Result := False;
        Exit;
      end;
    end
    else if TaskDialogMsgBox(CustomMessage('ExitFirstTitle'), CustomMessage('ExitFirstText'),
      mbError, MB_RETRYCANCEL, [], 0) = IDCANCEL then
    begin
      Result := False;
      Exit;
    end;
  end;
end;

// ----- Setup -----

// A first install defaults to a desktop shortcut. When a version is already installed, PrepareToInstall replaces this
// with whether the desktop shortcut exists at that moment.
function InitializeSetup: Boolean;
begin
  Result := EnsureAppClosed(WizardSilent);
  DesktopShortcut := True;
end;

function AddCheck(const Caption: String; Checked: Boolean): TNewCheckBox;
begin
  Result := TNewCheckBox.Create(WizardForm);
  Result.Parent := WizardForm.FinishedPage;
  Result.Caption := Caption;
  Result.Checked := Checked;
end;

procedure InitializeWizard;
begin
  DesktopCheck := AddCheck(CustomMessage('DesktopShortcut'), DesktopShortcut);
  LaunchCheck := AddCheck(ExpandConstant('{cm:LaunchProgram,{#AppName}}'), True);
end;

procedure CurPageChanged(CurPageID: Integer);
var
  Top: Integer;
begin
  // The ready page is skipped, so the folder page starts the installation.
  if CurPageID = wpSelectDir then
    WizardForm.NextButton.Caption := SetupMessage(msgButtonInstall)
  else if CurPageID = wpFinished then
  begin
    Top := WizardForm.FinishedLabel.Top + WizardForm.FinishedLabel.Height + ScaleY(16);
    DesktopCheck.SetBounds(WizardForm.FinishedLabel.Left, Top, WizardForm.FinishedLabel.Width, ScaleY(22));
    LaunchCheck.SetBounds(WizardForm.FinishedLabel.Left, Top + ScaleY(28), WizardForm.FinishedLabel.Width, ScaleY(22));
  end;
end;

// A typed or browsed folder always ends in \BrimDeck, whether or not it was written with a trailing / or \.
function NormalizeAppDir(Dir: String): String;
begin
  Result := Trim(Dir);
  StringChangeEx(Result, '/', '\', True);
  while (Length(Result) > 3) and (Result[Length(Result)] = '\') do
    SetLength(Result, Length(Result) - 1);
  if CompareText(ExtractFileName(Result), '{#AppName}') <> 0 then
    Result := AddBackslash(Result) + '{#AppName}';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
begin
  Result := True;
  if CurPageID = wpSelectDir then
    WizardForm.DirEdit.Text := NormalizeAppDir(WizardForm.DirEdit.Text);
end;

// ----- Folder rights -----

// Whether Dir is Root or a folder inside it.
function IsUnder(const Dir, Root: String): Boolean;
begin
  Result := (Root <> '') and (Pos(Lowercase(AddBackslash(Root)), Lowercase(AddBackslash(Dir))) = 1);
end;

// Program Files and the user's profile (the default %LOCALAPPDATA%\Programs) already keep other users from changing the
// program. A folder chosen elsewhere, such as D:\BrimDeck, inherits the rights of the drive's root, which on a second
// drive let every signed-in user change files: anyone could replace the program that runs as this user at sign-in.
function NeedsOwnRights(const Dir: String): Boolean;
begin
  Result := not (IsUnder(Dir, ExpandConstant('{commonpf32}')) or IsUnder(Dir, ExpandConstant('{commonpf64}'))
    or IsUnder(Dir, GetEnv('USERPROFILE')) or IsUnder(Dir, ExpandConstant('{localappdata}')));
end;

// The SID of the user running Setup, such as S-1-5-21-..., or '' when it cannot be read.
function CurrentUserSid: String;
var
  Output: TExecOutput;
  Line: String;
  ResultCode, I: Integer;
begin
  Result := '';
  if not ExecAndCaptureOutput(ExpandConstant('{sys}\whoami.exe'), '/user /fo csv /nh', '', SW_HIDE, ewWaitUntilTerminated, ResultCode, Output)
    or (ResultCode <> 0) or (GetArrayLength(Output.StdOut) = 0) then
    Exit;
  // "domain\user","S-1-5-21-...": the SID is read from the end, so the characters of the user name do not matter.
  Line := Trim(Output.StdOut[0]);
  if (Length(Line) < 2) or (Line[Length(Line)] <> '"') then
    Exit;
  I := Length(Line) - 1;
  while (I > 0) and (Pos(Line[I], '0123456789-S') > 0) do
    I := I - 1;
  if (I = 0) or (Line[I] <> '"') then
    Exit;
  Line := Copy(Line, I + 1, Length(Line) - I - 1);
  if Copy(Line, 1, 4) = 'S-1-' then
    Result := Line;
end;

// Whether Setup can create and delete a file in Dir.
function CanWrite(const Dir: String): Boolean;
var
  Probe: String;
begin
  Probe := AddBackslash(Dir) + '.brimdeck-write-test';
  Result := SaveStringToFile(Probe, 'BrimDeck', False) and DeleteFile(Probe);
end;

// Gives such a folder the rights of Program Files: it stops inheriting from its parent; SYSTEM and Administrators have full
// control and Users may read and run. Installed for the current user, that user also has full control, so in-app updates
// keep working without an administrator prompt. Subfolders with rights of their own keep them. If the rights cannot be set,
// or Setup cannot write to the folder with them, the folder inherits its parent's rights as before, so updates keep working.
procedure SecureAppDir;
var
  Dir, Grants, Sid: String;
  ResultCode: Integer;
begin
  Dir := ExpandConstant('{app}');
  if not NeedsOwnRights(Dir) then
  begin
    Log('The install folder keeps its inherited rights: ' + Dir);
    Exit;
  end;
  // Every account by SID, so the names need no translation and cannot be mistaken for another account.
  Grants := '"*S-1-5-18:(OI)(CI)F" "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-32-545:(OI)(CI)RX"';
  if not IsAdminInstallMode then
  begin
    Sid := CurrentUserSid;
    if Sid = '' then
    begin
      Log('The install folder keeps its inherited rights, because the current user''s SID could not be read: ' + Dir);
      Exit;
    end;
    Grants := Grants + ' "*' + Sid + ':(OI)(CI)F"';
  end;
  if Exec(ExpandConstant('{sys}\icacls.exe'), '"' + Dir + '" /inheritance:r /grant:r ' + Grants + ' /Q', '', SW_HIDE, ewWaitUntilTerminated, ResultCode)
    and (ResultCode = 0) then
    Log('The install folder no longer inherits rights from its parent: ' + Dir)
  else
    Log('The install folder rights could not be set (code ' + IntToStr(ResultCode) + '): ' + Dir);
  if not CanWrite(Dir) then
  begin
    Exec(ExpandConstant('{sys}\icacls.exe'), '"' + Dir + '" /reset /Q', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
    Log('Setup could not write to the install folder, so it inherits its parent''s rights again (code ' + IntToStr(ResultCode) + '): ' + Dir);
  end;
end;

// Returns <path> from a command line such as "<path>\unins000.exe" /SILENT /UI.
// Pos disagrees with Copy on paths with Chinese characters, so the closing quote is found character by character.
function QuotedPath(const Command: String): String;
var
  I: Integer;
begin
  Result := Command;
  if (Length(Command) = 0) or (Command[1] <> '"') then
    Exit;
  Result := '';
  for I := 2 to Length(Command) do
  begin
    if Command[I] = '"' then
      Exit;
    Result := Result + Command[I];
  end;
end;

// ----- Installed version -----

// An update removes the installed version before the new files are copied. If the installation then fails or is
// cancelled, Setup rolls back its own files and nothing of BrimDeck would be left. So the installed version is saved
// first: its folder is copied into BackupDir, a folder inside it that its uninstaller leaves alone, together with both
// shortcuts; the values of its uninstall entry are kept in memory.

// Copies the files and folders of Source into Target, replacing files that exist; the folder Skip is left out.
// Strict stops at the first file that cannot be copied. Otherwise a file that cannot be replaced stays as it is and the
// copy goes on; False then means that Target lacks a file.
function CopyTree(const Source, Target, Skip: String; Strict: Boolean): Boolean;
var
  Found: TFindRec;
  From, Into: String;
begin
  Result := ForceDirectories(Target);
  if not Result then
  begin
    Log('Could not create the folder: ' + Target);
    Exit;
  end;
  if not FindFirst(AddBackslash(Source) + '*', Found) then
    Exit;
  try
    repeat
      // Links to other folders are not part of the program.
      if (Found.Name <> '.') and (Found.Name <> '..') and (Found.Attributes and FILE_ATTRIBUTE_REPARSE_POINT = 0) then
      begin
        From := AddBackslash(Source) + Found.Name;
        Into := AddBackslash(Target) + Found.Name;
        if Found.Attributes and FILE_ATTRIBUTE_DIRECTORY <> 0 then
        begin
          if (CompareText(From, Skip) <> 0) and not CopyTree(From, Into, Skip, Strict) then
            Result := False;
        end
        else if not CopyFile(From, Into, False) then
        begin
          Log('Could not copy ' + From + ' to ' + Into);
          if Strict or not FileExists(Into) then
            Result := False;
        end;
      end;
    until (Strict and not Result) or not FindNext(Found);
  finally
    FindClose(Found);
  end;
end;

procedure Append(var List: TArrayOfString; const Value: String);
begin
  SetArrayLength(List, GetArrayLength(List) + 1);
  List[GetArrayLength(List) - 1] := Value;
end;

// ----- PATH -----
// brim.exe, BrimDeck's command line, lies in the application folder; with that folder in PATH a terminal finds "brim".
// An install for all users changes the machine's PATH, any other the current user's. Only the folder's own entry is added
// or taken out: every other entry stays as it is written, in its place. A change that fails is logged and not shown:
// BrimDeck's settings say when its folder is not in PATH and offer to add it (BrimCommand, CommandPath).
// An update's uninstall (/UPGRADE) leaves PATH alone, so an update into the same folder writes nothing; one into another
// folder takes the earlier folder out as it adds the new one.
function SendEnvironmentChange(Window: HWND; Msg: UINT; WParam: UINT_PTR; LParam: String; Flags, Timeout: UINT; var MsgResult: DWORD_PTR): INT_PTR;
  external 'SendMessageTimeoutW@user32.dll stdcall';

// Tells running programs (Explorer, and so every terminal opened from now on) to read their environment again. A window
// that does not answer is passed over (SMTO_ABORTIFHUNG), each within a second.
procedure TellEnvironmentChanged;
var
  MsgResult: DWORD_PTR;
begin
  if not PathChanged then
    Exit;
  PathChanged := False;
  // HWND_BROADCAST, WM_SETTINGCHANGE.
  SendEnvironmentChange($FFFF, $001A, 0, 'Environment', $0002, 1000, MsgResult);
end;

function PathRoot: Integer;
begin
  if IsAdminInstallMode then
    Result := HKLM
  else
    Result := HKCU;
end;

function PathKey: String;
begin
  if IsAdminInstallMode then
    Result := 'SYSTEM\CurrentControlSet\Control\Session Manager\Environment'
  else
    Result := 'Environment';
end;

// PATH is taken apart with Length, Copy and indexing only. Pos, Trim, Uppercase and Lowercase of this Inno Setup (7.1) go
// through the system's code page: Pos counts a Chinese character twice, so that it names a place four characters late in
// a PATH with a folder such as "D:\工具 目录", and Trim turns characters outside the code page into "?". Either would
// write a damaged PATH back. CompareText, RemoveQuotes and RemoveBackslashUnlessRoot keep every character (all measured
// with Thai and Chinese folders; the installer test has such entries in its PATH).

// Text without the spaces at its ends.
function Unspaced(const Text: String): String;
var
  First, Last: Integer;
  Again: Boolean;
begin
  First := 1;
  Last := Length(Text);
  repeat
    Again := False;
    if First <= Last then
      if Text[First] = ' ' then
      begin
        First := First + 1;
        Again := True;
      end;
  until not Again;
  repeat
    Again := False;
    if Last >= First then
      if Text[Last] = ' ' then
      begin
        Last := Last - 1;
        Again := True;
      end;
  until not Again;
  Result := Copy(Text, First, Last - First + 1);
end;

function SameFolder(const Entry, Folder: String): Boolean;
begin
  Result := CompareText(RemoveBackslashUnlessRoot(RemoveQuotes(Unspaced(Entry))), RemoveBackslashUnlessRoot(Folder)) = 0;
end;

// Value without the entries that name Folder (and without empty entries); Found says whether there was one. A ";" inside
// quotes belongs to its entry.
function PathWithout(const Value, Folder: String; var Found: Boolean): String;
var
  Entry: String;
  I, Start: Integer;
  Quoted, Ends: Boolean;
begin
  Result := '';
  Found := False;
  Quoted := False;
  Start := 1;
  for I := 1 to Length(Value) + 1 do
  begin
    Ends := I > Length(Value);
    if not Ends then
    begin
      if Value[I] = '"' then
        Quoted := not Quoted;
      if not Quoted then
        Ends := Value[I] = ';';
    end;
    if Ends then
    begin
      Entry := Copy(Value, Start, I - Start);
      Start := I + 1;
      if Unspaced(Entry) <> '' then
      begin
        if SameFolder(Entry, Folder) then
          Found := True
        else if Result = '' then
          Result := Entry
        else
          Result := Result + ';' + Entry;
      end;
    end;
  end;
end;

// Adds Folder to PATH as its last entry, or takes it out. A PATH that is already as wanted is not written at all.
procedure SetCommandPath(const Folder: String; Add: Boolean);
var
  Value, Others: String;
  Found: Boolean;
begin
  if not RegQueryStringValue(PathRoot, PathKey, '{#PathValue}', Value) then
    Value := '';
  Others := PathWithout(Value, Folder, Found);
  if Add = Found then
    Exit;
  if Add then
  begin
    if Others = '' then
      Others := Folder
    else
      Others := Others + ';' + Folder;
  end;
  if RegWriteExpandStringValue(PathRoot, PathKey, '{#PathValue}', Others) then
  begin
    PathChanged := True;
    Log('PATH: ' + Folder + ' added: ' + IntToStr(Ord(Add)));
  end
  else
    Log('PATH could not be changed for ' + Folder + '; BrimDeck''s settings will say that brim is not in PATH.');
end;

// Saves the version installed in Dir. False when a file could not be copied; nothing is kept then.
function SaveInstalledVersion(const Dir: String): Boolean;
var
  Names: TArrayOfString;
  Text: String;
  Number: Cardinal;
  I: Integer;
begin
  BackupDir := AddBackslash(Dir) + '.brimdeck-previous';
  // A copy left by a Setup that was ended before it finished.
  DelTree(BackupDir, True, True, True);
  Log('Saving the installed version to ' + BackupDir);
  Result := CopyTree(Dir, AddBackslash(BackupDir) + 'files', BackupDir, True);
  if not Result then
  begin
    DelTree(BackupDir, True, True, True);
    BackupDir := '';
    Exit;
  end;
  CopyFile(ExpandConstant('{autodesktop}\{#AppName}.lnk'), AddBackslash(BackupDir) + 'desktop.lnk', False);
  CopyFile(ExpandConstant('{autoprograms}\{#AppName}.lnk'), AddBackslash(BackupDir) + 'programs.lnk', False);
  // Inno Setup writes only strings and numbers to the uninstall entry.
  if RegGetValueNames(HKA, '{#UninstallKey}', Names) then
    for I := 0 to GetArrayLength(Names) - 1 do
      if RegQueryStringValue(HKA, '{#UninstallKey}', Names[I], Text) then
      begin
        Append(TextNames, Names[I]);
        Append(TextValues, Text);
      end
      else if RegQueryDWordValue(HKA, '{#UninstallKey}', Names[I], Number) then
      begin
        Append(NumberNames, Names[I]);
        SetArrayLength(NumberValues, GetArrayLength(NumberNames));
        NumberValues[GetArrayLength(NumberNames) - 1] := Number;
      end;
end;

// Puts the saved version back. Setup has rolled back its own files by now; a file of the old version that is still
// there, because its uninstaller could not delete it, is replaced when possible and kept otherwise.
procedure RestoreInstalledVersion;
var
  I: Integer;
begin
  Log('Restoring the installed version in ' + PreviousDir);
  CopyFile(AddBackslash(BackupDir) + 'desktop.lnk', ExpandConstant('{autodesktop}\{#AppName}.lnk'), False);
  CopyFile(AddBackslash(BackupDir) + 'programs.lnk', ExpandConstant('{autoprograms}\{#AppName}.lnk'), False);
  for I := 0 to GetArrayLength(TextNames) - 1 do
    RegWriteStringValue(HKA, '{#UninstallKey}', TextNames[I], TextValues[I]);
  for I := 0 to GetArrayLength(NumberNames) - 1 do
    RegWriteDWordValue(HKA, '{#UninstallKey}', NumberNames[I], NumberValues[I]);
  if CopyTree(AddBackslash(BackupDir) + 'files', PreviousDir, '', False) then
    DelTree(BackupDir, True, True, True)
  else
    Log('Some files could not be restored. Their copies stay in ' + BackupDir);
end;

// Called on every exit. After an update that did not install the new version, the saved version is put back. An in-app
// update ended BrimDeck to run Setup, so it is started again, and the note left beside the downloaded installer has it
// say that the update failed (AppUpdates).
procedure DeinitializeSetup;
var
  ResultCode: Integer;
begin
  if Installed or (PreviousDir = '') then
    Exit;
  if BackupDir <> '' then
    RestoreInstalledVersion;
  if not RelaunchRequested or not FileExists(AddBackslash(PreviousDir) + '{#MainExe}') then
    Exit;
  SaveStringToFile(ExpandConstant('{src}\{#FailureFile}'), 'failed', False);
  try
    ExecAsOriginalUser(AddBackslash(PreviousDir) + '{#MainExe}', '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
  except
    Log('The installed version could not be started: ' + GetExceptionMessage);
  end;
end;

// Saves the installed version, then runs its uninstaller before any file is copied, so no file of the old version
// remains. /UPGRADE keeps settings, data and the startup entry; the installer waits until that uninstall has finished.
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Uninstaller: String;
  ResultCode, Waited: Integer;
begin
  Result := '';
  if not RegQueryStringValue(HKA, '{#UninstallKey}', 'UninstallString', Uninstaller) then
  begin
    Log('No installed version found.');
    Exit;
  end;
  // The uninstaller below deletes both shortcuts. The new installation creates them again; record whether the desktop
  // shortcut exists now so FinishShortcuts keeps it only then. A deleted desktop shortcut stays deleted, while the Start
  // menu shortcut is always restored.
  DesktopShortcut := FileExists(ExpandConstant('{autodesktop}\{#AppName}.lnk'));
  if not WizardSilent then
    DesktopCheck.Checked := DesktopShortcut;
  Uninstaller := QuotedPath(Uninstaller);
  PreviousDir := ExtractFileDir(Uninstaller);
  if not FileExists(Uninstaller) then
  begin
    Log('Uninstaller of the installed version is missing: ' + Uninstaller);
    Exit;
  end;
  // Saved once: when the wizard comes back here after an error, the folder may no longer be complete.
  if (BackupDir = '') and not SaveInstalledVersion(PreviousDir) then
  begin
    Result := CustomMessage('OldVersionNotSaved');
    Exit;
  end;
  Log('Removing the installed version: ' + Uninstaller);
  if not Exec(Uninstaller, '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /UPGRADE', '', SW_HIDE, ewWaitUntilTerminated, ResultCode) or (ResultCode <> 0) then
  begin
    Log('Uninstall failed with code ' + IntToStr(ResultCode));
    Result := FmtMessage(CustomMessage('OldVersionNotRemoved'), [IntToStr(ResultCode)]);
    Exit;
  end;
  // The old uninstaller deletes itself shortly after it exits. Waiting lets the new one reuse the name unins000.exe.
  Waited := 0;
  while FileExists(Uninstaller) and (Waited < 10000) do
  begin
    Sleep(200);
    Waited := Waited + 200;
  end;
end;

// Keeps the desktop shortcut when checked and starts BrimDeck when requested. The Start menu shortcut always stays.
// Silent installs (in-app updates) keep the desktop shortcut only if it existed before the update.
procedure FinishShortcuts;
var
  ResultCode: Integer;
begin
  if not WizardSilent then
    DesktopShortcut := DesktopCheck.Checked;
  if not DesktopShortcut then
    DeleteFile(ExpandConstant('{autodesktop}\{#AppName}.lnk'));
  if not WizardSilent and LaunchCheck.Checked then
    ExecAsOriginalUser(ExpandConstant('{app}\{#MainExe}'), '', '', SW_SHOWNORMAL, ewNoWait, ResultCode);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  // Settings > Apps and Control Panel run UninstallString. /SILENT replaces the built-in confirmation and completion
  // messages with the dialog below; /UI marks that run as interactive.
  if CurStep = ssPostInstall then
  begin
    // The new version is in place, so the saved one is no longer needed.
    Installed := True;
    if BackupDir <> '' then
      DelTree(BackupDir, True, True, True);
    RegWriteStringValue(HKA, '{#UninstallKey}', 'UninstallString', '"' + ExpandConstant('{uninstallexe}') + '" /SILENT /UI');
    // A terminal finds brim.exe from now on (one opened earlier keeps the PATH it started with). The folder of the version
    // this one replaced goes when it is another one.
    if (PreviousDir <> '') and not SameFolder(PreviousDir, ExpandConstant('{app}')) then
      SetCommandPath(PreviousDir, False);
    SetCommandPath(ExpandConstant('{app}'), True);
  end
  else if CurStep = ssDone then
  begin
    FinishShortcuts;
    TellEnvironmentChanged;
  end;
end;

// ----- Uninstall -----

// Laid out like the Windows confirmation box: a question icon and the question in the white area, and a grey
// footer holding the "delete user data" box on the left (as a task dialog's verification check box) and the
// buttons on the right.
// Sizes are in units of 100% display scaling. CreateCustomForm converts its client size to the current scaling
// itself (measured on 7.1.0: 250 became 695 px at a ScaleX factor of 1.667 when passed through ScaleX first), so
// the form size is passed unscaled while child controls use ScaleX/ScaleY. The form keeps this size instead of
// growing with WizardSizePercent.
function ConfirmUninstall: Boolean;
var
  Form: TSetupForm;
  Icon: TBitmapImage;
  Prompt: TNewStaticText;
  Footer: TPanel;
  DeleteCheck: TNewCheckBox;
  UninstallButton, CancelButton: TNewButton;
  ButtonWidth, ContentHeight: Integer;
begin
  Form := CreateCustomForm(310, 128, True, True);
  try
    Form.Caption := CustomMessage('UninstallTitle');
    // Task dialog colors. The style engine would otherwise paint both areas the same.
    Form.StyleElements := [seFont, seBorder];
    Footer := TPanel.Create(Form);
    Footer.Parent := Form;
    Footer.BevelOuter := bvNone;
    Footer.ParentBackground := False;
    Footer.StyleElements := [seFont, seBorder];
    if IsDarkInstallMode then
    begin
      Form.Color := $2B2B2B;
      Footer.Color := $202020;
    end
    else
    begin
      Form.Color := $FFFFFF;
      Footer.Color := $F0F0F0;
    end;
    Footer.SetBounds(0, Form.ClientHeight - ScaleY(50), Form.ClientWidth, ScaleY(50));
    ContentHeight := Footer.Top;

    Icon := TBitmapImage.Create(Form);
    Icon.Parent := Form;
    Icon.SetBounds(ScaleX(20), (ContentHeight - ScaleY(24)) div 2, ScaleX(24), ScaleY(24));
    InitializeBitmapImageFromStockIcon(Icon, 23 { SIID_HELP }, Form.Color, [16, 20, 24, 32, 40, 48, 64]);
    Prompt := TNewStaticText.Create(Form);
    Prompt.Parent := Form;
    Prompt.Caption := CustomMessage('UninstallQuestion');
    Prompt.Left := Icon.Left + Icon.Width + ScaleX(12);
    Prompt.Top := (ContentHeight - Prompt.Height) div 2;

    CancelButton := TNewButton.Create(Form);
    CancelButton.Parent := Footer;
    CancelButton.Caption := SetupMessage(msgButtonCancel);
    CancelButton.ModalResult := mrCancel;
    CancelButton.Cancel := True;
    UninstallButton := TNewButton.Create(Form);
    UninstallButton.Parent := Footer;
    UninstallButton.Caption := CustomMessage('UninstallButton');
    UninstallButton.ModalResult := mrOk;
    UninstallButton.Default := True;
    ButtonWidth := Form.CalculateButtonWidth([UninstallButton.Caption, CancelButton.Caption]);
    CancelButton.SetBounds(Footer.Width - ScaleX(12) - ButtonWidth, (Footer.Height - ScaleY(23)) div 2, ButtonWidth, ScaleY(23));
    UninstallButton.SetBounds(CancelButton.Left - ScaleX(8) - ButtonWidth, CancelButton.Top, ButtonWidth, ScaleY(23));
    DeleteCheck := TNewCheckBox.Create(Form);
    DeleteCheck.Parent := Footer;
    DeleteCheck.Caption := CustomMessage('DeleteUserData');
    DeleteCheck.Checked := False;
    DeleteCheck.SetBounds(ScaleX(20), (Footer.Height - ScaleY(19)) div 2, UninstallButton.Left - ScaleX(28), ScaleY(19));
    Form.ActiveControl := UninstallButton;
    Result := Form.ShowModal = mrOk;
    DeleteUserData := DeleteCheck.Checked;
  finally
    Form.Free;
  end;
end;

function InitializeUninstall: Boolean;
begin
  Result := EnsureAppClosed(UninstallSilent and not HasParam('/UI'));
  DeleteUserData := HasParam('/DELETEUSERDATA');
  if Result and HasParam('/UI') then
    Result := ConfirmUninstall;
end;

procedure RemoveStartupEntry;
var
  Command: String;
begin
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#RunValue}', Command) and
    (Pos(Lowercase(AddBackslash(ExpandConstant('{app}'))), Lowercase(Command)) > 0) then
    RegDeleteValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Run', '{#RunValue}');
end;

// Dynamic notices can turn off other applications' Windows banners (NoticeBanners). BrimDeck gives them back when it exits;
// this gives back any it could not (a crash, a killed process), from its ledger in the data folder, before the program files
// go. The uninstaller runs as the user (or, for an all-users install, elevated as the same user), whose HKCU holds them. After
// an over-the-shoulder elevation by another account it finds that account's (empty) data folder and does nothing. When not
// everything could be given back, the ledger (notice-banners.json and its .bak) stays even if user data is deleted, so that a
// later install restores the rest or the user can read what was changed.
procedure RestoreNoticeBanners;
var
  ResultCode: Integer;
begin
  BannersPending := FileExists(ExpandConstant('{#DataDir}\notice-banners.json')) or FileExists(ExpandConstant('{#DataDir}\notice-banners.json.bak'));
  if not BannersPending then
    Exit;
  if FileExists(ExpandConstant('{app}\{#MainExe}')) and Exec(ExpandConstant('{app}\{#MainExe}'), '--restore-banners "' + ExpandConstant('{#DataDir}') + '"',
    '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0) then
    BannersPending := False
  else
    Log('Some Windows banners could not be given back; notice-banners.json is kept (code ' + IntToStr(ResultCode) + ').');
end;

// The data can be moved out of the default folder (About › 数据存储, data-location.json there says where). With user data
// deleted, BrimDeck removes what it moved elsewhere, while its program files are still here; DeleteDataFolder then removes the
// default folder as before.
procedure DeleteMovedData;
var
  ResultCode: Integer;
begin
  // Only the helper can distinguish an absent location file from one it cannot read.
  repeat
    ResultCode := -1;
    MovedDataPending := not (FileExists(ExpandConstant('{app}\{#MainExe}')) and Exec(ExpandConstant('{app}\{#MainExe}'), '--delete-data "' + ExpandConstant('{#DataDir}') + '"',
      '', SW_HIDE, ewWaitUntilTerminated, ResultCode) and (ResultCode = 0));
    if not MovedDataPending then Exit;
    Log('Some data moved out of the default folder could not be deleted (code ' + IntToStr(ResultCode) + ').');
    if not HasParam('/UI') then Exit;
  until MsgBox(CustomMessage('DataRetry'), mbError, MB_RETRYCANCEL) = IDCANCEL;
end;

// Deletes the data folder but, while banners are pending, its ledger. The ledger is never moved: everything else in the folder
// is deleted around it, so no failed move can lose it.
procedure DeleteDataFolder;
var
  Dir: String;
  Found: TFindRec;
  Names: TStringList;
  I: Integer;
begin
  Dir := ExpandConstant('{#DataDir}');
  if not BannersPending and not MovedDataPending then
  begin
    DelTree(Dir, True, True, True);
    DataPending := DirExists(Dir);
    Exit;
  end;
  Names := TStringList.Create;
  try
    if FindFirst(Dir + '\*', Found) then
    try
      repeat
        if (Found.Name <> '.') and (Found.Name <> '..')
          and not (MovedDataPending and (CompareText(Found.Name, 'data-location.json') = 0))
          and not (BannersPending and ((CompareText(Found.Name, 'notice-banners.json') = 0)
          or (CompareText(Found.Name, 'notice-banners.json.bak') = 0))) then
          Names.Add(Found.Name);
      until not FindNext(Found);
    finally
      FindClose(Found);
    end;
    for I := 0 to Names.Count - 1 do
      if DirExists(Dir + '\' + Names[I]) then
        DelTree(Dir + '\' + Names[I], True, True, True)
      else
        DeleteFile(Dir + '\' + Names[I]);
  finally
    Names.Free;
  end;
  DataPending := True;
  Log('Data removal incomplete. Retaining the location file or banner ledger needed for recovery.');
end;

// Enhanced sensors set up a service in Program Files (BrimDeck's SensorSetup); it goes with BrimDeck, removed by BrimDeck itself
// with one administrator prompt. PawnIO is the user's own install and stays.
procedure RemoveSensorService;
var
  Code: Integer;
begin
  if RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\BrimDeckSensors') and FileExists(ExpandConstant('{app}\{#MainExe}')) then
    ShellExec('runas', ExpandConstant('{app}\{#MainExe}'), '--sensor-service remove', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

// 开机自启动 › 高优先级 set up a startup service in Program Files (BrimDeck's StartupService). BrimDeck, run as this user, takes this
// account off it with one administrator prompt, and removes the service with the last account.
procedure RemoveStartupService;
var
  Code: Integer;
begin
  if RegKeyExists(HKLM64, 'SOFTWARE\BrimDeck\Startup\Users') and FileExists(ExpandConstant('{app}\{#MainExe}')) then
    Exec(ExpandConstant('{app}\{#MainExe}'), '--remove-startup-service', '', SW_HIDE, ewWaitUntilTerminated, Code);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usUninstall) and not HasParam('/UPGRADE') then
  begin
    // An update's uninstall leaves PATH alone: the new version looks after it (CurStepChanged).
    SetCommandPath(ExpandConstant('{app}'), False);
    RemoveStartupEntry;
    RestoreNoticeBanners;
#ifndef IsolatedUpdateTest
    RemoveSensorService;
    RemoveStartupService;
#endif
    if DeleteUserData then
      DeleteMovedData;
  end
  else if (CurUninstallStep = usPostUninstall) and DeleteUserData and not HasParam('/UPGRADE') then
  begin
    DeleteDataFolder;
    // Earlier versions kept the recent notices in the install folder; a copy never started since may still have them there.
    DelTree(ExpandConstant('{app}\notices'), True, True, True);
    DataPending := DataPending or DirExists(ExpandConstant('{app}\notices'));
  end
  else if CurUninstallStep = usDone then
  begin
    TellEnvironmentChanged;
    if HasParam('/UI') then
    begin
      if DataPending then
        MsgBox(CustomMessage('DataRemaining') + #13#10 + ExpandConstant('{#DataDir}'), mbError, MB_OK)
      else
        MsgBox(CustomMessage('Uninstalled'), mbInformation, MB_OK);
    end;
  end;
end;
