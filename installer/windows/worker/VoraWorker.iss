#ifndef AppVersion
  #error Pass /DAppVersion=X.Y.Z
#endif
#ifndef AppDir
  #error Pass /DAppDir=<published worker>
#endif
#ifndef UpdaterDir
  #error Pass /DUpdaterDir=<published updater>
#endif
#ifndef ToolsDir
  #error Pass /DToolsDir=<bundle tools>
#endif
#ifndef LicensesDir
  #error Pass /DLicensesDir=<licence texts>
#endif

#define AppName "Vora Transcode Worker"
#define DataDir "{commonappdata}\Vora Worker"

[Setup]
AppId={{6F0E8E5B-2E1B-4C51-9E3A-7C5A0B6F2D41}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=Vora
AppPublisherURL=https://getvora.net
AppSupportURL=https://github.com/axufuris/VoraMediaServer/issues
DefaultDirName={autopf}\Vora Worker
DefaultGroupName=Vora Worker
DisableProgramGroupPage=yes
DisableDirPage=auto
UsePreviousAppDir=yes
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=admin
MinVersion=10.0.17763
OutputBaseFilename=Vora-Worker-Setup-{#AppVersion}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
UninstallDisplayIcon={app}\Vora.Worker.exe
UninstallDisplayName={#AppName}
VersionInfoVersion={#AppVersion}
VersionInfoProductName={#AppName}
SetupLogging=yes
CloseApplications=no
RestartApplications=no

[Messages]
FinishedLabel=Setup has installed the [name] as the VoraWorker service. It connects out to your Vora server, so no firewall port needs to be opened.%n%nIts log is in C:\ProgramData\Vora Worker\logs. To change its settings later, run Vora Worker settings from the Start menu.

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs
Source: "{#UpdaterDir}\*"; DestDir: "{app}\updater"; Flags: ignoreversion recursesubdirs
Source: "{#ToolsDir}\ffmpeg.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\ffprobe.exe"; DestDir: "{app}\tools"; Flags: ignoreversion
Source: "{#ToolsDir}\whisper\*"; DestDir: "{app}\tools\whisper"; Flags: ignoreversion
Source: "{#LicensesDir}\*"; DestDir: "{app}\licenses"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{srcexe}"; DestDir: "{app}\setup"; DestName: "Vora-Worker-Setup.exe"; Flags: external ignoreversion

[Icons]
Name: "{group}\Vora Worker settings"; Filename: "{app}\setup\Vora-Worker-Setup.exe"
Name: "{group}\Vora Worker logs"; Filename: "{#DataDir}\logs"
Name: "{group}\Vora Worker self-test"; Filename: "{cmd}"; Parameters: "/k ""{app}\Vora.Worker.exe"" self-test"; WorkingDir: "{app}"

[UninstallRun]
Filename: "{sys}\net.exe"; Parameters: "stop VoraWorker"; Flags: runhidden; RunOnceId: "StopWorker"
Filename: "{sys}\sc.exe"; Parameters: "delete VoraWorker"; Flags: runhidden; RunOnceId: "DeleteWorker"
Filename: "{sys}\sc.exe"; Parameters: "delete VoraWorkerUpdate"; Flags: runhidden; RunOnceId: "DeleteWorkerUpdate"

[Code]
const
  CheckJoined = 0;
  CheckOtherVersion = 4;

var
  HasSettings: Boolean;
  ToolsExtracted: Boolean;
  ServerPage: TInputQueryWizardPage;
  ServerResult: TNewStaticText;
  PcPage: TInputQueryWizardPage;
  PcOutput: TNewMemo;
  MediaPage: TWizardPage;
  MediaNetwork: TNewRadioButton;
  MediaShare: TNewRadioButton;
  MediaMappings: TNewMemo;
  AccountPage: TWizardPage;
  AccountBuiltIn: TNewRadioButton;
  AccountUser: TNewRadioButton;
  AccountName: TNewEdit;
  AccountPassword: TPasswordEdit;

function SetEnvironmentVariable(Name: String; Value: String): BOOL;
  external 'SetEnvironmentVariableW@kernel32.dll stdcall';

function SettingsFile: String;
begin
  Result := ExpandConstant('{#DataDir}\worker.json');
end;

function Param(const Name: String): String;
begin
  Result := Trim(ExpandConstant('{param:' + Name + '}'));
end;

function SettingsFromCommandLine: Boolean;
begin
  Result := WizardSilent and (Param('Server') <> '');
end;

procedure TakeParam(const Name: String; Page: TInputQueryWizardPage; Index: Integer);
begin
  if Param(Name) <> '' then Page.Values[Index] := Param(Name);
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

function RunWorker(const Folder, Params: String; var Output: String): Integer;
var
  Captured: TExecOutput;
  Code: Integer;
begin
  Output := '';
  if not ExecAndCaptureOutput(AddBackslash(Folder) + 'Vora.Worker.exe', Params, Folder, SW_HIDE, ewWaitUntilTerminated, Code, Captured) then
  begin
    Output := SysErrorMessage(Code);
    Result := -1;
    exit;
  end;
  Output := JoinLines(Captured.StdOut);
  if GetArrayLength(Captured.StdErr) > 0 then Output := Trim(Output + #13#10 + JoinLines(Captured.StdErr));
  Result := Code;
end;

procedure ExtractWorker;
var
  Tools: String;
begin
  if ToolsExtracted then exit;
  ExtractTemporaryFile('Vora.Worker.exe');
  ExtractTemporaryFile('ffmpeg.exe');
  ExtractTemporaryFile('ffprobe.exe');
  Tools := ExpandConstant('{tmp}\tools');
  ForceDirectories(Tools);
  RenameFile(ExpandConstant('{tmp}\ffmpeg.exe'), Tools + '\ffmpeg.exe');
  RenameFile(ExpandConstant('{tmp}\ffprobe.exe'), Tools + '\ffprobe.exe');
  ToolsExtracted := True;
end;

function ServerUrl: String;
begin
  Result := Trim(ServerPage.Values[0]);
end;

function JoinToken: String;
begin
  Result := Trim(ServerPage.Values[1]);
end;

procedure CheckServerClick(Sender: TObject);
var
  Output: String;
  Code: Integer;
begin
  if ServerUrl = '' then
  begin
    ServerResult.Caption := 'Enter the server''s address first.';
    exit;
  end;
  ServerResult.Caption := 'Checking ' + ServerUrl + '...';
  WizardForm.Refresh;
  ExtractWorker;
  SetEnvironmentVariable('Vora__ServerUrl', ServerUrl);
  SetEnvironmentVariable('Vora__JoinToken', JoinToken);
  Code := RunWorker(ExpandConstant('{tmp}'), 'check-server', Output);
  SetEnvironmentVariable('Vora__JoinToken', '');
  if (Code = CheckJoined) or (Code = CheckOtherVersion) then
    ServerResult.Font.Color := clGreen
  else
    ServerResult.Font.Color := clMaroon;
  ServerResult.Caption := Output;
end;

procedure TestPcClick(Sender: TObject);
var
  Output: String;
  Code: Integer;
begin
  PcOutput.Text := 'Testing this PC''s GPUs and a test transcode. This takes a minute or two...';
  WizardForm.Refresh;
  ExtractWorker;
  Code := RunWorker(ExpandConstant('{tmp}'), 'self-test', Output);
  if Code <> 0 then Output := 'The self-test did not pass (exit code ' + IntToStr(Code) + '):' + #13#10 + Output;
  PcOutput.Text := Output;
end;

function AddButton(Page: TWizardPage; Top: Integer; const Caption: String; Handler: TNotifyEvent): TNewButton;
begin
  Result := TNewButton.Create(WizardForm);
  Result.Parent := Page.Surface;
  Result.Caption := Caption;
  Result.Top := Top;
  Result.Width := ScaleX(140);
  Result.Height := WizardForm.NextButton.Height;
  Result.OnClick := Handler;
end;

procedure MediaChanged(Sender: TObject);
begin
  MediaMappings.Enabled := MediaShare.Checked;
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
  Button: TNewButton;
  Hint: TNewStaticText;
  Top: Integer;
begin
  HasSettings := FileExists(SettingsFile);

  ServerPage := CreateInputQueryPage(wpSelectDir, 'Vora server', 'Which Vora server does this worker transcode for?',
    'The server needs Workers__Enabled=true and a Workers__JoinToken. Enter its address and that token.');
  ServerPage.Add('Server address, for example http://192.168.1.10:8080:', False);
  if HasSettings then
    ServerPage.Add('Join token (leave blank to keep the saved one):', True)
  else
    ServerPage.Add('Join token:', True);
  ServerPage.Values[0] := GetPreviousData('ServerUrl', '');
  Top := ServerPage.Edits[1].Top + ServerPage.Edits[1].Height + ScaleY(12);
  Button := AddButton(ServerPage, Top, 'Check', @CheckServerClick);
  ServerResult := AddLabel(ServerPage, Button.Top + Button.Height + ScaleY(8), '');
  ServerResult.Height := ScaleY(60);

  PcPage := CreateInputQueryPage(ServerPage.ID, 'This PC', 'What may this worker do?',
    'The server sees the worker by its name. Each GPU transcode slot is one stream at a time.');
  PcPage.Add('Worker name:', False);
  PcPage.Add('GPU transcodes at once:', False);
  PcPage.Add('CPU transcodes at once (0 = GPU only):', False);
  PcPage.Values[0] := GetPreviousData('WorkerName', GetComputerNameString);
  PcPage.Values[1] := GetPreviousData('MaxGpuTranscodes', '2');
  PcPage.Values[2] := GetPreviousData('MaxCpuTranscodes', '0');
  Top := PcPage.Edits[2].Top + PcPage.Edits[2].Height + ScaleY(10);
  Button := AddButton(PcPage, Top, 'Test this PC', @TestPcClick);
  PcOutput := TNewMemo.Create(WizardForm);
  PcOutput.Parent := PcPage.Surface;
  PcOutput.Top := Button.Top + Button.Height + ScaleY(6);
  PcOutput.Width := PcPage.SurfaceWidth;
  PcOutput.Height := PcPage.SurfaceHeight - PcOutput.Top;
  PcOutput.ScrollBars := ssVertical;
  PcOutput.ReadOnly := True;
  PcOutput.Font.Name := 'Consolas';

  MediaPage := CreateCustomPage(PcPage.ID, 'Media', 'How does this worker read the server''s media files?');
  MediaNetwork := AddRadio(MediaPage, 0, 'From the server over the network (no setup needed)', @MediaChanged);
  MediaShare := AddRadio(MediaPage, ScaleY(24), 'From a share this PC can reach, with these path mappings:', @MediaChanged);
  Hint := AddLabel(MediaPage, ScaleY(48), 'One per line, the server''s folder => this PC''s folder, for example /media => \\nas\media. A file that is missing or a different size is read over the network instead.');
  Hint.Height := ScaleY(42);
  MediaMappings := TNewMemo.Create(WizardForm);
  MediaMappings.Parent := MediaPage.Surface;
  MediaMappings.Top := ScaleY(94);
  MediaMappings.Width := MediaPage.SurfaceWidth;
  MediaMappings.Height := ScaleY(90);
  MediaMappings.ScrollBars := ssVertical;
  MediaMappings.Text := GetPreviousData('PathMappings', '');
  MediaShare.Checked := GetPreviousData('Media', 'network') = 'share';
  MediaNetwork.Checked := not MediaShare.Checked;
  MediaChanged(nil);

  AccountPage := CreateCustomPage(MediaPage.ID, 'Run as', 'Which Windows account runs the worker?');
  AccountBuiltIn := AddRadio(AccountPage, 0, 'The built-in service account NT SERVICE\VoraWorker (recommended)', @AccountChanged);
  AccountUser := AddRadio(AccountPage, ScaleY(24), 'This user, which can open the media share:', @AccountChanged);
  AddLabel(AccountPage, ScaleY(50), 'User name (for example NAS-USER or DOMAIN\user):');
  AccountName := TNewEdit.Create(WizardForm);
  AccountName.Parent := AccountPage.Surface;
  AccountName.Top := ScaleY(70);
  AccountName.Width := AccountPage.SurfaceWidth;
  AccountName.Text := GetPreviousData('Account', '');
  AddLabel(AccountPage, ScaleY(100), 'Password:');
  AccountPassword := TPasswordEdit.Create(WizardForm);
  AccountPassword.Parent := AccountPage.Surface;
  AccountPassword.Top := ScaleY(120);
  AccountPassword.Width := AccountPage.SurfaceWidth;
  AccountUser.Checked := AccountName.Text <> '';
  AccountBuiltIn.Checked := not AccountUser.Checked;
  AccountChanged(nil);

  TakeParam('Server', ServerPage, 0);
  TakeParam('Name', PcPage, 0);
  TakeParam('Gpu', PcPage, 1);
  TakeParam('Cpu', PcPage, 2);
end;

function IsWholeNumber(const Text: String): Boolean;
var
  I: Integer;
begin
  Result := Length(Text) > 0;
  for I := 1 to Length(Text) do
    if (Text[I] < '0') or (Text[I] > '9') then Result := False;
end;

function NextButtonClick(CurPageID: Integer): Boolean;
var
  I: Integer;
begin
  Result := True;
  if WizardSilent then exit;
  if CurPageID = ServerPage.ID then
  begin
    if (Pos('http://', Lowercase(ServerUrl)) <> 1) and (Pos('https://', Lowercase(ServerUrl)) <> 1) then
    begin
      MsgBox('Enter the server''s address starting with http:// or https://.', mbError, MB_OK);
      Result := False;
    end
    else if (JoinToken = '') and not HasSettings then
    begin
      MsgBox('Enter the join token: the value of Workers__JoinToken on the server.', mbError, MB_OK);
      Result := False;
    end;
  end
  else if CurPageID = PcPage.ID then
  begin
    if not IsWholeNumber(Trim(PcPage.Values[1])) or not IsWholeNumber(Trim(PcPage.Values[2])) then
    begin
      MsgBox('Transcode counts are whole numbers of 0 or more.', mbError, MB_OK);
      Result := False;
    end;
  end
  else if (CurPageID = MediaPage.ID) and MediaShare.Checked then
  begin
    for I := 0 to MediaMappings.Lines.Count - 1 do
      if (Trim(MediaMappings.Lines[I]) <> '') and (Pos('=>', MediaMappings.Lines[I]) < 2) then
      begin
        MsgBox('"' + MediaMappings.Lines[I] + '" is not "server folder => this PC''s folder".', mbError, MB_OK);
        Result := False;
        exit;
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
  SetPreviousData(PreviousDataKey, 'ServerUrl', ServerUrl);
  SetPreviousData(PreviousDataKey, 'WorkerName', Trim(PcPage.Values[0]));
  SetPreviousData(PreviousDataKey, 'MaxGpuTranscodes', Trim(PcPage.Values[1]));
  SetPreviousData(PreviousDataKey, 'MaxCpuTranscodes', Trim(PcPage.Values[2]));
  if MediaShare.Checked then SetPreviousData(PreviousDataKey, 'Media', 'share') else SetPreviousData(PreviousDataKey, 'Media', 'network');
  SetPreviousData(PreviousDataKey, 'PathMappings', MediaMappings.Text);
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
  Exec(ExpandConstant('{sys}\net.exe'), 'stop VoraWorker', '', SW_HIDE, ewWaitUntilTerminated, Code);
  Waited := 0;
  while ServiceIsRunning('VoraWorkerUpdate') and (Waited < 60) do
  begin
    Sleep(500);
    Waited := Waited + 1;
  end;
  Result := '';
end;

function WriteSettings: Boolean;
var
  Values: TArrayOfString;
  Count, I: Integer;
  ValuesFile, Output: String;
begin
  SetArrayLength(Values, 6);
  Values[0] := 'ServerUrl=' + ServerUrl;
  Values[1] := 'WorkerName=' + Trim(PcPage.Values[0]);
  Values[2] := 'MaxGpuTranscodes=' + Trim(PcPage.Values[1]);
  Values[3] := 'MaxCpuTranscodes=' + Trim(PcPage.Values[2]);
  Values[4] := 'TempDirectory=' + ExpandConstant('{#DataDir}\temp');
  Values[5] := 'PathMappings=';
  Count := 6;
  if MediaShare.Checked then
  begin
    for I := 0 to MediaMappings.Lines.Count - 1 do
      if Trim(MediaMappings.Lines[I]) <> '' then
      begin
        SetArrayLength(Values, Count + 1);
        Values[Count] := 'PathMappings=' + Trim(MediaMappings.Lines[I]);
        Count := Count + 1;
      end;
  end;
  ValuesFile := ExpandConstant('{tmp}\settings.txt');
  SaveStringsToUTF8File(ValuesFile, Values, False);
  if JoinToken <> '' then SetEnvironmentVariable('VORA_SETUP_JOIN_TOKEN', JoinToken);
  Result := RunWorker(ExpandConstant('{app}'), 'write-settings "--Setup:Values=' + ValuesFile + '"', Output) = 0;
  if JoinToken <> '' then SetEnvironmentVariable('VORA_SETUP_JOIN_TOKEN', '');
  DeleteFile(ValuesFile);
  Log('write-settings: ' + Output);
  if not Result then SuppressibleMsgBox('The worker''s settings could not be saved:' + #13#10#13#10 + Output, mbError, MB_OK, IDOK);
end;

procedure InstallServices(KeepAccount: Boolean; const Account: String; Start: Boolean);
var
  Params, Output: String;
begin
  Params := 'install-service "--Setup:AppFolder=' + ExpandConstant('{app}') + '"';
  if Account <> '' then Params := Params + ' "--Setup:Account=' + Account + '"';
  if KeepAccount then Params := Params + ' --Setup:KeepAccount=true';
  if not Start then Params := Params + ' --Setup:Start=false';
  if (Account <> '') and not KeepAccount then SetEnvironmentVariable('VORA_SETUP_SERVICE_PASSWORD', AccountPassword.Text);
  if RunWorker(ExpandConstant('{app}'), Params, Output) <> 0 then
  begin
    Log('install-service failed: ' + Output);
    if not WizardSilent then MsgBox('The worker''s services could not be set up:' + #13#10#13#10 + Output, mbError, MB_OK);
  end
  else
    Log('install-service: ' + Output);
  SetEnvironmentVariable('VORA_SETUP_SERVICE_PASSWORD', '');
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep <> ssPostInstall then exit;
  if WizardSilent and not SettingsFromCommandLine then
  begin
    if not HasSettings then Log('No worker settings yet and no /SERVER=: the service is set up but not started. Run Vora Worker settings from the Start menu.');
    InstallServices(True, GetPreviousData('Account', ''), HasSettings);
  end
  else if WriteSettings then
    InstallServices(WizardSilent, ChosenAccount, True);
end;

procedure RemoveUpdateWorkFolders(const Name: String);
begin
  DelTree(ExpandConstant('{win}\SystemTemp\') + Name, True, True, True);
  DelTree(ExpandConstant('{win}\Temp\') + Name, True, True, True);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DeleteData: Boolean;
begin
  if CurUninstallStep <> usPostUninstall then exit;
  RemoveUpdateWorkFolders('VoraWorkerUpdate');
  if UninstallSilent then
    DeleteData := ExpandConstant('{param:DeleteData|0}') = '1'
  else
    DeleteData := MsgBox('Delete the worker''s settings and logs in ' + ExpandConstant('{#DataDir}') + ' too?', mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES;
  if DeleteData then DelTree(ExpandConstant('{#DataDir}'), True, True, True);
end;
