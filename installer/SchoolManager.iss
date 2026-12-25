; The setup program for schools: install, update and uninstall (ARCHITECTURE.md section 11, DEC-76).
; build/build-installer.ps1 compiles it. Source is the published app, and Version its version.
#ifndef Source
  #error Source is missing. Run build\build-installer.ps1 instead.
#endif
#ifndef Version
  #error Version is missing. Run build\build-installer.ps1 instead.
#endif
#ifndef Packing
  #define Packing "lzma2/max"
#endif

#define App "School Manager"
#define Exe "SchoolManager.Desktop.exe"
; Windows and later setup files know the app by this number, so it never changes.
#define Id "7C0B7B0E-5D0B-4C39-9C57-3F2C7B1B6A52"

#if !FileExists(AddBackslash(Source) + Exe)
  #error The published app is not in the Source folder.
#endif
#if FindFirst(AddBackslash(Source) + "*LicenceMaker*", 0)
  #error LicenceMaker must never be given to a school (DEC-35).
#endif

[Setup]
AppId={{{#Id}}
AppName={#App}
AppVersion={#Version}
AppVerName={#App} {#Version}
VersionInfoVersion={#Version}
DefaultDirName={autopf}\SchoolManager
; An update always goes where the first setup went, so nothing is asked.
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 version 22H2. Every Windows 11 is newer.
MinVersion=10.0.19045
CloseApplications=yes
RestartApplications=no
SetupMutex=Global\SchoolManager.Setup
Compression={#Packing}
SolidCompression=yes
WizardStyle=modern
OutputBaseFilename=SchoolManagerSetup
UninstallDisplayName={#App}
UninstallDisplayIcon={app}\{#Exe}

[Messages]
WinVersionTooLowError=School Manager needs Windows 10 version 22H2 or Windows 11. This PC has an older Windows. Update Windows first, then run this setup again.
WindowsVersionNotSupported=School Manager needs Windows 10 version 22H2 or Windows 11.
OnlyOnTheseArchitectures=School Manager needs a 64-bit Windows. This PC has a 32-bit Windows, so School Manager cannot be installed here.
AdminPrivilegesRequired=Only a Windows administrator can install School Manager. Ask the person who looks after this PC.
ConfirmUninstall=Remove School Manager from this PC now?
OnlyAdminCanUninstall=Only a Windows administrator can remove School Manager. Ask the person who looks after this PC.

[Dirs]
; Every Windows user of this PC works with the same data (DEC-17, DEC-51). New files inherit this, and
; an update sets it again. Uninstalling never removes these folders by itself. The first name also makes
; sure that the app is closed: an answer of Cancel there ends the setup, which BeforeInstall cannot do.
Name: "{code:DataFolderOnceClosed}"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\SchoolManager\data"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\SchoolManager\keys"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\SchoolManager\backups"; Permissions: users-modify; Flags: uninsneveruninstall
Name: "{commonappdata}\SchoolManager\logs"; Permissions: users-modify; Flags: uninsneveruninstall

[Files]
Source: "{#AddBackslash(Source)}*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: recursesubdirs createallsubdirs ignoreversion

[Icons]
Name: "{autoprograms}\{#App}"; Filename: "{app}\{#Exe}"
Name: "{autodesktop}\{#App}"; Filename: "{app}\{#Exe}"

[Run]
Filename: "{app}\{#Exe}"; Description: "Open {#App} now"; Flags: nowait postinstall skipifsilent

[Code]
const
  { The app holds this while it runs, for any Windows user (SingleInstance.cs). }
  Running = 'Global\SchoolManager.Running';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{{#Id}}_is1';
  Link = $400;

var
  DeleteData: Boolean;
  DeleteBox: TNewCheckBox;
  DeleteWord: TNewEdit;
  RemoveButton: TNewButton;

function DataFolder: String;
begin
  Result := ExpandConstant('{commonappdata}\SchoolManager');
end;

function IsLink(const Folder: String): Boolean;
var
  Found: TFindRec;
begin
  Result := False;
  if FindFirst(Folder, Found) then
  try
    Result := Found.Attributes and Link <> 0;
  finally
    FindClose(Found);
  end;
end;

{ An older program must not replace a newer one, because the data may already be upgraded. }
function InitializeSetup: Boolean;
var
  Installed: String;
  Theirs, Ours: Int64;
begin
  Result := True;
  if RegQueryStringValue(HKLM64, UninstallKey, 'DisplayVersion', Installed)
    and StrToVersion(Installed, Theirs) and StrToVersion('{#Version}', Ours)
    and (ComparePackedVersion(Theirs, Ours) > 0) then
  begin
    SuppressibleMsgBox('This PC already has a newer School Manager, version ' + Installed + '. '
      + 'This setup file has version {#Version}, so nothing was changed.', mbError, MB_OK, IDOK);
    Result := False;
  end;
end;

{ Any Windows user can make folders here before the first setup. A link would then give every user the
  right to change the folder behind it. }
function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if IsLink(DataFolder) or IsLink(DataFolder + '\data') or IsLink(DataFolder + '\keys')
    or IsLink(DataFolder + '\backups') or IsLink(DataFolder + '\logs') then
    Result := 'The folder ' + DataFolder + ' or a folder in it is only a link to another place, so '
      + 'School Manager was not installed. Ask the person who looks after this PC to remove the link.';
end;

{ Setup has closed the app by now if it could. It cannot close it for another Windows user, or when the
  person chose not to. Nothing has been changed yet, and a half replaced program would not work. }
function DataFolderOnceClosed(Param: String): String;
begin
  while CheckForMutexes(Running) do
    if SuppressibleMsgBox('School Manager is still open, maybe for another Windows user of this PC.' + #13#10#13#10
      + 'Close it there, then press Retry. Cancel leaves everything as it was.',
      mbError, MB_RETRYCANCEL, IDCANCEL) <> IDRETRY then
      Abort;

  Result := DataFolder;
end;

procedure DeleteChoiceChanged(Sender: TObject);
begin
  DeleteWord.Enabled := DeleteBox.Checked;
  RemoveButton.Enabled := not DeleteBox.Checked or (DeleteWord.Text = 'DELETE');
end;

function NewText(Form: TSetupForm; const Top, Height: Integer; const Text: String): TNewStaticText;
begin
  Result := TNewStaticText.Create(Form);
  Result.Parent := Form;
  Result.AutoSize := False;
  Result.WordWrap := True;
  Result.SetBounds(ScaleX(16), ScaleY(Top), Form.ClientWidth - ScaleX(32), ScaleY(Height));
  Result.Caption := Text;
end;

function NewButton(Form: TSetupForm; const Left: Integer; const Text: String; const Answer: Integer): TNewButton;
begin
  Result := TNewButton.Create(Form);
  Result.Parent := Form;
  Result.SetBounds(Left, Form.ClientHeight - ScaleY(39), ScaleX(90), ScaleY(25));
  Result.Caption := Text;
  Result.ModalResult := Answer;
end;

function AskWhatToRemove: Boolean;
var
  Form: TSetupForm;
  CancelButton: TNewButton;
begin
  Form := CreateCustomForm(ScaleX(440), ScaleY(290), False, False);
  try
    Form.Caption := 'Remove School Manager';
    NewText(Form, 16, 50, 'This removes the program from this PC. The data of your school stays, so you can '
      + 'install School Manager again later and go on.');

    DeleteBox := TNewCheckBox.Create(Form);
    DeleteBox.Parent := Form;
    DeleteBox.SetBounds(ScaleX(16), ScaleY(72), Form.ClientWidth - ScaleX(32), ScaleY(20));
    DeleteBox.Caption := 'Also &delete all data of the school from this PC';
    DeleteBox.OnClick := @DeleteChoiceChanged;

    NewText(Form, 100, 84, 'This deletes all students, fees and receipts, and the backups in '
      + DataFolder + '\backups. It cannot be undone. Backups on a USB drive or in another folder stay.');
    NewText(Form, 188, 18, 'To delete the data, type DELETE in capital letters:');

    DeleteWord := TNewEdit.Create(Form);
    DeleteWord.Parent := Form;
    DeleteWord.SetBounds(ScaleX(16), ScaleY(208), ScaleX(140), ScaleY(23));
    DeleteWord.OnChange := @DeleteChoiceChanged;

    RemoveButton := NewButton(Form, Form.ClientWidth - ScaleX(204), '&Remove', mrOk);
    CancelButton := NewButton(Form, Form.ClientWidth - ScaleX(106), 'Cancel', mrCancel);
    CancelButton.Cancel := True;
    CancelButton.Default := True;
    Form.ActiveControl := CancelButton;
    DeleteChoiceChanged(nil);

    Result := Form.ShowModal = mrOk;
    DeleteData := Result and DeleteBox.Checked and (DeleteWord.Text = 'DELETE');
  finally
    Form.Free;
  end;
end;

{ A silent uninstall asks nothing, so it always keeps the data. }
function InitializeUninstall: Boolean;
begin
  Result := True;
  while Result and CheckForMutexes(Running) do
    Result := SuppressibleMsgBox('School Manager is still open, maybe for another Windows user of this PC.' + #13#10#13#10
      + 'Close it there, then press Retry.', mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;

  if Result and not UninstallSilent then
    Result := AskWhatToRemove;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if (CurUninstallStep = usPostUninstall) and DeleteData and not DelTree(DataFolder, True, True, True) then
    MsgBox('Some data of the school could not be deleted. It is in ' + DataFolder + '.', mbError, MB_OK);
end;
