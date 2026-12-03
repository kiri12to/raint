#ifndef RaintVersion
#define RaintVersion "1.0.0"
#endif
#ifndef AppFiles
#error AppFiles must specify the Windows publish folder.
#endif
#ifndef InstallerOutput
#error InstallerOutput must specify the output folder.
#endif
#ifndef PayloadList
#error PayloadList must specify the installer file manifest.
#endif
[Setup]
AppId={{784F2260-69B7-4AFA-ABF7-7E27F53D9280}
AppName=Raint
AppVersion={#RaintVersion}
AppPublisher=Raint
VersionInfoVersion={#RaintVersion}
DefaultDirName={localappdata}\Programs\Raint
UsePreviousAppDir=yes
DefaultGroupName=Raint
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
SetupIconFile=..\Desktop\Assets\Raint.ico
UninstallDisplayIcon={app}\Raint.exe
OutputDir={#InstallerOutput}
OutputBaseFilename=Raint-Setup
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
AllowCancelDuringInstall=yes

[Tasks]
Name: desktopicon; Description: "Create a desktop shortcut"

[Files]
Source: "{#PayloadList}"; DestName: "Raint-Install-Files.txt"; Flags: dontcopy noencryption
Source: "{#AppFiles}\*"; DestDir: "{app}"; Excludes: "*.pdb"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\Raint"; Filename: "{app}\Raint.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\Raint"; Filename: "{app}\Raint.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\Raint.exe"; Description: "Open Raint"; Flags: nowait postinstall skipifsilent

[Code]
var
  BackedUp: TStringList;
  BackupDirectory: String;
  InstallSucceeded: Boolean;
  InstallationStarted: Boolean;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Payload: TStringList;
  I: Integer;
  RelativePath, OriginalPath, SavedPath: String;
begin
  Result := '';
  if not FileExists(ExpandConstant('{app}\Raint.exe')) then Exit;
  if Assigned(BackedUp) then Exit;
  ExtractTemporaryFile('Raint-Install-Files.txt');
  BackupDirectory := ExpandConstant('{tmp}\Raint Previous Install\');
  Payload := TStringList.Create;
  BackedUp := TStringList.Create;
  try
    Payload.LoadFromFile(ExpandConstant('{tmp}\Raint-Install-Files.txt'));
    for I := 0 to Payload.Count - 1 do begin
      RelativePath := Payload[I];
      OriginalPath := ExpandConstant('{app}\') + RelativePath;
      if FileExists(OriginalPath) then begin
        SavedPath := BackupDirectory + RelativePath;
        if (not ForceDirectories(ExtractFileDir(SavedPath))) or
           (not FileCopy(OriginalPath, SavedPath, False)) then begin
          Result := 'Setup could not back up this Raint installation. Close Raint and retry from an account that can access the selected folder.';
          BackedUp.Free;
          BackedUp := nil;
          Exit;
        end;
        BackedUp.Add(RelativePath);
      end;
    end;
    Log('Saved previous Raint application files before the upgrade.');
  finally
    Payload.Free;
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then InstallationStarted := True;
  if CurStep = ssPostInstall then InstallSucceeded := True;
end;

procedure DeinitializeSetup;
var
  I: Integer;
  Destination: String;
begin
  if not Assigned(BackedUp) then Exit;
  try
    if InstallationStarted and (not InstallSucceeded) then begin
      for I := 0 to BackedUp.Count - 1 do begin
        Destination := ExpandConstant('{app}\') + BackedUp[I];
        if (not ForceDirectories(ExtractFileDir(Destination))) or
           (not FileCopy(BackupDirectory + BackedUp[I], Destination, False)) then
          Log('Could not restore the previous application file: ' + Destination);
      end;
      Log('Finished restoring the previous Raint application files after the failed installation.');
    end;
  finally
    BackedUp.Free;
  end;
end;

procedure CurPageChanged(CurPageID: Integer);
begin
  if CurPageID = wpSelectDir then
    WizardForm.SelectDirLabel.Caption := 'Choose where to install Raint. To upgrade a portable copy, pick the folder that directly contains Raint.exe. Your artwork and settings stay in their existing locations.';
end;
