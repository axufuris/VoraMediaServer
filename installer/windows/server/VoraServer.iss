#ifndef AppVersion
  #error Pass /DAppVersion=X.Y.Z
#endif
#ifndef AppDir
  #error Pass /DAppDir=<published server with wwwroot>
#endif
#ifndef SetupDir
  #error Pass /DSetupDir=<published Vora.ServerSetup>
#endif
#ifndef UpdaterDir
  #error Pass /DUpdaterDir=<published updater>
#endif
#ifndef ToolsDir
  #error Pass /DToolsDir=<bundle tools>
#endif
#ifndef PostgresDir
  #error Pass /DPostgresDir=<bundle postgres>
#endif
#ifndef RedistFile
  #error Pass /DRedistFile=<VC_redist.x64.exe>
#endif
#ifndef LicensesDir
  #error Pass /DLicensesDir=<licence texts>
#endif

#define AppName "Vora Media Server"
#define DataDir "{commonappdata}\Vora"
#define MinClientBuild 22631

[Setup]
AppId={{3B1F7C2A-8D4E-4A6B-9C55-1E2D7F4A9B30}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Vora
AppPublisherURL=https://getvora.net
AppSupportURL=https://github.com/axufuris/VoraMediaServer/issues
DefaultDirName={autopf}\Vora
DefaultGroupName=Vora
DisableProgramGroupPage=yes
DisableDirPage=auto
UsePreviousAppDir=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
MinVersion=10.0.17763
OutputBaseFilename=Vora-Server-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
LZMANumBlockThreads=4
WizardStyle=modern
UninstallDisplayIcon={app}\Vora.Api.exe
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
SetupLogging=yes
CloseApplications=no
RestartApplications=no

[Messages]
FinishedLabel=Setup has installed [name] as the Vora service. Open it in a browser on this PC, or from another device at this PC's address and the port you chose, to create your account and add your libraries.%n%nYour data and settings are in C:\ProgramData\Vora, kept when Vora is updated or uninstalled.

[InstallDelete]
Type: filesandordirs; Name: "{app}\wwwroot"

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#SetupDir}\*"; DestDir: "{app}\setup"; Flags: ignoreversion recursesubdirs
Source: "{#SetupDir}\Vora.ServerSetup.exe"; Flags: dontcopy
Source: "{#UpdaterDir}\*"; DestDir: "{app}\updater"; Flags: ignoreversion recursesubdirs
Source: "{#ToolsDir}\ffmpeg.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\ffprobe.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\fpcalc.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\comskip.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\dovi_tool.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\whisper\*"; DestDir: "{app}\tools\whisper"; Flags: ignoreversion
Source: "{#ToolsDir}\espeak-ng\*"; DestDir: "{app}\tools\espeak-ng"; Flags: ignoreversion recursesubdirs
Source: "{#PostgresDir}\*"; DestDir: "{app}\postgres"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#RedistFile}"; Flags: dontcopy
Source: "{#LicensesDir}\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs

[INI]
Filename: "{app}\Open Vora.url"; Section: "InternetShortcut"; Key: "URL"; String: "http://localhost:{code:HttpPort}/"
Filename: "{app}\Open Vora.url"; Section: "InternetShortcut"; Key: "IconFile"; String: "{app}\Vora.Api.exe"
Filename: "{app}\Open Vora.url"; Section: "InternetShortcut"; Key: "IconIndex"; String: "0"

[Icons]
Name: "{group}\Open Vora"; Filename: "{app}\Open Vora.url"
Name: "{group}\Vora data folder"; Filename: "{#DataDir}\data"
Name: "{group}\Vora logs"; Filename: "{#DataDir}\data\logs"

[Run]
Filename: "http://localhost:{code:HttpPort}/"; Description: "Open Vora in your browser"; Flags: postinstall shellexec nowait skipifsilent

[UninstallDelete]
Type: files; Name: "{app}\Open Vora.url"

[Code]
const
  PortTaken = 3;

var
  NetworkPage: TInputQueryWizardPage;
  PublicNetworks: TNewCheckBox;
  DatabasePage: TWizardPage;
  DatabaseBundled: TNewRadioButton;
  DatabaseOwn: TNewRadioButton;
  DatabaseConnection: TNewEdit;
  AccountPage: TWizardPage;
  AccountBuiltIn: TNewRadioButton;
  AccountUser: TNewRadioButton;
  AccountName: TNewEdit;
  AccountPassword: TPasswordEdit;
  HelperExtracted: Boolean;

function SetEnvironmentVariable(Name: String; Value: String): BOOL;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall';

function ConfigFile: String;
begin
  Result := ExpandConstant('{#DataDir}configappsettings.json');
end;

function Param(const Name: String): String;
begin
  Result := Trim(ExpandConstant('{param:' + Name + '}'));
end;

function InitializeSetup: Boolean;
var
  Version: TWindowsVersion;
begin
  Result := True;
  GetWindowsVersionEx(Version);
  if (Version.ProductType = VER_NT_WORKSTATION) and (Version.Build < {#MinClientBuild}) then
  begin
    SuppressibleMsgBox('Vora needs Windows 11 version 23H2 or later (build {#MinClientBuild}), or Windows Server 2019 or later. This PC runs build ' +
      IntToStr(Version.Build) + '.' + #13#10#13#10 + 'Run Vora in Docker on this PC instead; see getvora.net.', mbCriticalError, MB_OK, IDOK);
    Result := False;
  end;
end;

function JoinLines(const Lines: TArrayOfString): String;
var
  I: Integer;
begin
  Result := '';
  for I := 0 to GetArrayLength(Lines) - 1 do
  begin
    if Result <> '' then Result := Result + #13#10;
    Result := Result + Lines[I];
  end;
end;

function RunHelper(const Exe, Params: String; var Output: String): Integer;
var
  Captured: TExecOutput;
  Code: Integer;
begin
  Output := '';
  if not ExecAndCaptureOutput(Exe, Params, ExtractFileDir(Exe), SW_HIDE, ewWaitUntilTerminated, Code, Captured) then
  begin
    Output := SysErrorMessage(Code);
    Result := -1;
    exit;
  end;
  Output := JoinLines(Captured.StdOut);
  if GetArrayLength(Captured.StdErr) > 0 then Output := Trim(Output + #13#10 + JoinLines(Captured.StdErr));
  Result := Code;
end;

function TemporaryHelper: String;
begin
  if not HelperExtracted then
  begin
    ExtractTemporaryFile('Vora.ServerSetup.exe');
    HelperExtracted := True;
  end;
  Result := ExpandConstant('{tmp}\Vora.ServerSetup.exe');
end;

function HttpPort(Value: String): String;
begin
  Result := Trim(NetworkPage.Values[0]);
end;

procedure DatabaseChanged(Sender: TObject);
begin
  DatabaseConnection.Enabled := DatabaseOwn.Checked;
end;

procedure AccountChanged(Sender: TObject);
begin
  AccountName.Enabled := AccountUser.Checked;
  AccountPassword.Enabled := AccountUser.Checked;
end;

function AddRadio(Page: TWizardPage; Top: Integer; const Caption: String; Handler: TNotifyEvent): TNewRadioButton;
begin
  Result := TNewRadioButton.Create(WizardForm);
  Result.Parent := Page.Surface;
  Result.Caption := Caption;
  Result.Top := Top;
  Result.Width := Page.SurfaceWidth;
  Result.OnClick := Handler;
end;

function AddLabel(Page: TWizardPage; Top: Integer; const Caption: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(WizardForm);
  Result.Parent := Page.Surface;
  Result.Caption := Caption;
  Result.Top := Top;
  Result.Width := Page.SurfaceWidth;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.Height := ScaleY(30);
end;

procedure InitializeWizard;
var
  Hint: TNewStaticText;
  Top: Integer;
begin
  NetworkPage := CreateInputQueryPage(wpSelectDir, 'Network', 'How do the Vora apps reach this server?',
    'Vora serves its web app and the apps on this port. Setup opens it, and UDP port 7360 for the TV apps to find the server, in Windows Firewall.');
  NetworkPage.Add('Web port:', False);
  NetworkPage.Values[0] := GetPreviousData('HttpPort', '8080');
  if Param('Port') <> '' then NetworkPage.Values[0] := Param('Port');
  Top := NetworkPage.Edits[0].Top + NetworkPage.Edits[0].Height + ScaleY(16);
  PublicNetworks := TNewCheckBox.Create(WizardForm);
  PublicNetworks.Parent := NetworkPage.Surface;
  PublicNetworks.Top := Top;
  PublicNetworks.Width := NetworkPage.SurfaceWidth;
  PublicNetworks.Caption := 'Also allow connections when this PC is on a Public network';
  PublicNetworks.Checked := (GetPreviousData('PublicNetworks', '0') = '1') or (Param('Public') = '1');
  Hint := AddLabel(NetworkPage, Top + ScaleY(24), 'Leave this off at home. If your apps cannot find the server, check in Windows Settings > Network that this PC''s network is Private: a network marked Public is the usual reason.');
  Hint.Height := ScaleY(44);

  DatabasePage := CreateCustomPage(NetworkPage.ID, 'Database', 'Where does Vora keep its database?');
  DatabaseBundled := AddRadio(DatabasePage, 0, 'Install PostgreSQL for Vora on this PC (recommended)', @DatabaseChanged);
  Hint := AddLabel(DatabasePage, ScaleY(22), 'It runs as the VoraPostgres service, only Vora can reach it, and updates keep it.');
  DatabaseOwn := AddRadio(DatabasePage, ScaleY(56), 'Use my own PostgreSQL server, which has the pgvector extension:', @DatabaseChanged);
  AddLabel(DatabasePage, ScaleY(80), 'Connection string, for example Host=192.168.1.20;Port=5432;Database=vora;Username=vora;Password=...');
  DatabaseConnection := TNewEdit.Create(WizardForm);
  DatabaseConnection.Parent := DatabasePage.Surface;
  DatabaseConnection.Top := ScaleY(114);
  DatabaseConnection.Width := DatabasePage.SurfaceWidth;
  DatabaseBundled.Checked := True;
  DatabaseChanged(nil);

  AccountPage := CreateCustomPage(DatabasePage.ID, 'Run as', 'Which Windows account runs Vora?');
  AccountBuiltIn := AddRadio(AccountPage, 0, 'The built-in service account NT SERVICE\Vora (recommended)', @AccountChanged);
  Hint := AddLabel(AccountPage, ScaleY(22), 'It reads media on this PC''s drives. For media on another computer, use its network address (\\nas\media), not a drive letter, and choose a user that may open that share.');
  Hint.Height := ScaleY(44);
  AccountUser := AddRadio(AccountPage, ScaleY(72), 'This user, which can open the media share:', @AccountChanged);
  AddLabel(AccountPage, ScaleY(98), 'User name (for example NAS-USER or DOMAIN\user):');
  AccountName := TNewEdit.Create(WizardForm);
  AccountName.Parent := AccountPage.Surface;
  AccountName.Top := ScaleY(118);
  AccountName.Width := AccountPage.SurfaceWidth;
  AccountName.Text := GetPreviousData('Account', '');
  AddLabel(AccountPage, ScaleY(148), 'Password:');
  AccountPassword := TPasswordEdit.Create(WizardForm);
  AccountPassword.Parent := AccountPage.Surface;
  AccountPassword.Top := ScaleY(168);
  AccountPassword.Width := AccountPage.SurfaceWidth;
  AccountUser.Checked := AccountName.Text <> '';
  AccountBuiltIn.Checked := not AccountUser.Checked;
  AccountChanged(nil);
end;

function ShouldSkipPage(PageID: Integer): Boolean;
begin
  Result := (PageID = DatabasePage.ID) and FileExists(ConfigFile);
end;

function OwnDatabase: String;
begin
  if DatabaseOwn.Checked and not FileExists(ConfigFile) then Result := Trim(DatabaseConnection.Text) else Result := '';
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  Output: String;
  Code: Integer;
begin
  Result := True;
  if WizardSilent then exit;
  if CurPageID = NetworkPage.ID then
  begin
    Code := RunHelper(TemporaryHelper, 'check-port --port ' + HttpPort(''), Output);
    if Code <> 0 then
    begin
      if Output = '' then Output := 'The port could not be checked (exit code ' + IntToStr(Code) + ').';
      MsgBox(Output, mbError, MB_OK);
      Result := False;
    end;
  end
  else if (CurPageID = DatabasePage.ID) and DatabaseOwn.Checked then
  begin
    SetEnvironmentVariable('VORA_SETUP_CONNECTION_STRING', OwnDatabase);
    Code := RunHelper(TemporaryHelper, 'check-database', Output);
    SetEnvironmentVariable('VORA_SETUP_CONNECTION_STRING', '');
    if Code <> 0 then
    begin
      MsgBox(Output, mbError, MB_OK);
      Result := False;
    end;
  end
  else if (CurPageID = AccountPage.ID) and AccountUser.Checked then
  begin
    if (Trim(AccountName.Text) = '') or (AccountPassword.Text = '') then
    begin
      MsgBox('Enter the user name and its password, or choose the built-in service account.', mbError, MB_OK);
      Result := False;
    end;
  end;
end;

function ChosenAccount: String;
begin
  if AccountUser.Checked then Result := Trim(AccountName.Text) else Result := '';
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'HttpPort', HttpPort(''));
  if PublicNetworks.Checked then SetPreviousData(PreviousDataKey, 'PublicNetworks', '1') else SetPreviousData(PreviousDataKey, 'PublicNetworks', '0');
  SetPreviousData(PreviousDataKey, 'Account', ChosenAccount);
end;

function ServiceIsRunning(const Name: String): Boolean;
var
  Code: Integer;
  Captured: TExecOutput;
begin
  Result := False;
  if not ExecAndCaptureOutput(ExpandConstant('{sys}\sc.exe'), 'query ' + Name, '', SW_HIDE, ewWaitUntilTerminated, Code, Captured) then exit;
  Result := (Code = 0) and (Pos('STOPPED', JoinLines(Captured.StdOut)) = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Code, Waited: Integer;
begin
  Exec(ExpandConstant('{sys}\net.exe'), 'stop Vora', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Exec(ExpandConstant('{sys}\net.exe'), 'stop VoraPostgres', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Waited := 0;
  while ServiceIsRunning('VoraUpdate') and (Waited < 60) do
  begin
    Sleep(500);
    Waited := Waited + 1;
  end;
  Result := '';
end;

function RuntimeIsCurrent: Boolean;
var
  Installed, Major, Minor, Build: Cardinal;
  Key: String;
begin
  Key := 'SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64';
  Result := RegQueryDWordValue(HKLM64, Key, 'Installed', Installed) and (Installed = 1)
    and RegQueryDWordValue(HKLM64, Key, 'Major', Major) and RegQueryDWordValue(HKLM64, Key, 'Minor', Minor)
    and RegQueryDWordValue(HKLM64, Key, 'Bld', Build)
    and ((Major > 14) or ((Major = 14) and ((Minor > 44) or ((Minor = 44) and (Build >= 35211)))));
end;

procedure InstallRuntime;
var
  Code: Integer;
begin
  if RuntimeIsCurrent then exit;
  WizardForm.StatusLabel.Caption := 'Installing the Microsoft Visual C++ runtime...';
  ExtractTemporaryFile('VC_redist.x64.exe');
  if not Exec(ExpandConstant('{tmp}\VC_redist.x64.exe'), '/install /quiet /norestart', '', SW_HIDE, ewWaitUntilTerminated, Code) then
    Log('The Visual C++ runtime did not start: ' + SysErrorMessage(Code))
  else
    Log('The Visual C++ runtime installer exited with ' + IntToStr(Code));
end;

procedure SetUpServer;
var
  Params, Output, Account, Own: String;
  KeepAccount: Boolean;
begin
  Own := OwnDatabase;
  WizardForm.StatusLabel.Caption := 'Setting up the Vora services and the database...';
  Params := 'install --app "' + ExpandConstant('{app}') + '" --http-port ' + HttpPort('');
  if PublicNetworks.Checked then Params := Params + ' --public';
  if WizardSilent then
  begin
    Account := Param('Account');
    KeepAccount := Account = '';
  end
  else
  begin
    Account := ChosenAccount;
    KeepAccount := False;
  end;
  if Account <> '' then Params := Params + ' --account "' + Account + '"';
  if KeepAccount then Params := Params + ' --keep-account';
  if (Account <> '') and not WizardSilent then SetEnvironmentVariable('VORA_SETUP_SERVICE_PASSWORD', AccountPassword.Text);
  if Own <> '' then SetEnvironmentVariable('VORA_SETUP_CONNECTION_STRING', Own);
  if RunHelper(ExpandConstant('{app}\setup\Vora.ServerSetup.exe'), Params, Output) <> 0 then
  begin
    Log('install failed: ' + Output);
    SuppressibleMsgBox('Vora could not be set up:' + #13#10#13#10 + Output, mbError, MB_OK, IDOK);
  end
  else
    Log('install: ' + Output);
  if not WizardSilent then SetEnvironmentVariable('VORA_SETUP_SERVICE_PASSWORD', '');
  if Own <> '' then SetEnvironmentVariable('VORA_SETUP_CONNECTION_STRING', '');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then exit;
  InstallRuntime;
  SetUpServer;
end;

procedure RemoveUpdateWorkFolders(const Name: String);
begin
  DelTree(ExpandConstant('{win}\SystemTemp\') + Name, True, True, True);
  DelTree(ExpandConstant('{win}\Temp\') + Name, True, True, True);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Output: String;
  DeleteData: Boolean;
begin
  if CurUninstallStep = usUninstall then
  begin
    RunHelper(ExpandConstant('{app}\setup\Vora.ServerSetup.exe'), 'uninstall', Output);
    Log('uninstall: ' + Output);
  end
  else if CurUninstallStep = usPostUninstall then
  begin
    RemoveUpdateWorkFolders('VoraUpdate');
    if UninstallSilent then
      DeleteData := ExpandConstant('{param:DeleteData|0}') = '1'
    else
      DeleteData := MsgBox('Delete your Vora data too: the database, settings, artwork, recordings and backups in ' + ExpandConstant('{#DataDir}') + '?' + #13#10#13#10 +
        'Choose No to keep them for a later reinstall.', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
    if DeleteData then DelTree(ExpandConstant('{#DataDir}'), True, True, True);
  end;
end;
