#define MyAppName "walk"

#ifndef MyAppVersion
  #define MyAppVersion "0.1.0"
#endif

#ifndef MyAppVersionInfo
  #define MyAppVersionInfo "0.1.0.0"
#endif

#ifndef MyPublishDir
  #define MyPublishDir "..\artifacts\publish\win-x64"
#endif

#ifndef MyOutputDir
  #define MyOutputDir "..\artifacts\installer"
#endif

[Setup]
AppId={{349F5A73-8B61-4867-91FB-3F4C73F45237}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher=walk contributors
VersionInfoVersion={#MyAppVersionInfo}
DefaultDirName={autopf}\{#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
ChangesEnvironment=yes
CloseApplications=yes
CloseApplicationsFilter=walk.exe,walk-cli.exe
Compression=lzma2
SolidCompression=yes
OutputDir={#MyOutputDir}
OutputBaseFilename={#MyAppName}-{#MyAppVersion}-win-x64-setup
SetupIconFile=..\assets\walk.ico
UninstallDisplayIcon={app}\walk.ico
WizardStyle=modern dynamic

[Files]
Source: "{#MyPublishDir}\walk.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#MyPublishDir}\walk-cli.exe"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\assets\walk.ico"; DestDir: "{app}"; Flags: ignoreversion

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\walk.exe"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\walk.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\walk.exe"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent runasoriginaluser

[Registry]
Root: HKLM64; Subkey: "Software\walk"; ValueType: string; ValueName: "InstallPath"; ValueData: "{app}\walk-cli.exe"; Flags: uninsdeletekey

[Code]
const
  SystemEnvironmentKey =
    'SYSTEM\CurrentControlSet\Control\Session Manager\Environment';
  PathValueName = 'Path';

function NormalizePathEntry(Value: String): String;
begin
  Result := Trim(Value);
  if (Length(Result) >= 2) and (Result[1] = '"') and
     (Result[Length(Result)] = '"') then
  begin
    Result := Copy(Result, 2, Length(Result) - 2);
  end;

  while (Length(Result) > 3) and (Result[Length(Result)] = '\') do
  begin
    Delete(Result, Length(Result), 1);
  end;

  Result := Lowercase(Result);
end;

function PathContainsEntry(PathValue: String; Entry: String): Boolean;
var
  Candidate: String;
  Remaining: String;
  Separator: Integer;
begin
  Result := False;
  Remaining := PathValue;

  repeat
    Separator := Pos(';', Remaining);
    if Separator = 0 then
    begin
      Candidate := Remaining;
      Remaining := '';
    end
    else
    begin
      Candidate := Copy(Remaining, 1, Separator - 1);
      Delete(Remaining, 1, Separator);
    end;

    if NormalizePathEntry(Candidate) = NormalizePathEntry(Entry) then
    begin
      Result := True;
      Exit;
    end;
  until Remaining = '';
end;

function PathWithoutEntry(PathValue: String; Entry: String): String;
var
  Candidate: String;
  Remaining: String;
  Separator: Integer;
begin
  Result := '';
  Remaining := PathValue;

  repeat
    Separator := Pos(';', Remaining);
    if Separator = 0 then
    begin
      Candidate := Remaining;
      Remaining := '';
    end
    else
    begin
      Candidate := Copy(Remaining, 1, Separator - 1);
      Delete(Remaining, 1, Separator);
    end;

    if (Candidate <> '') and
       (NormalizePathEntry(Candidate) <> NormalizePathEntry(Entry)) then
    begin
      if Result <> '' then
      begin
        Result := Result + ';';
      end;
      Result := Result + Candidate;
    end;
  until Remaining = '';
end;

procedure AddInstallDirectoryToPath;
var
  InstallDirectory: String;
  PathValue: String;
begin
  InstallDirectory := ExpandConstant('{app}');
  if not RegQueryStringValue(HKLM64, SystemEnvironmentKey, PathValueName, PathValue) then
  begin
    PathValue := '';
  end;

  if PathContainsEntry(PathValue, InstallDirectory) then
  begin
    Exit;
  end;

  if (PathValue <> '') and (PathValue[Length(PathValue)] <> ';') then
  begin
    PathValue := PathValue + ';';
  end;

  if not RegWriteExpandStringValue(
    HKLM64,
    SystemEnvironmentKey,
    PathValueName,
    PathValue + InstallDirectory) then
  begin
    RaiseException('Unable to add walk to the system PATH.');
  end;
end;

procedure RemoveInstallDirectoryFromPath;
var
  InstallDirectory: String;
  PathValue: String;
  UpdatedPath: String;
begin
  InstallDirectory := ExpandConstant('{app}');
  if not RegQueryStringValue(HKLM64, SystemEnvironmentKey, PathValueName, PathValue) then
  begin
    Exit;
  end;

  if not PathContainsEntry(PathValue, InstallDirectory) then
  begin
    Exit;
  end;

  UpdatedPath := PathWithoutEntry(PathValue, InstallDirectory);
  if UpdatedPath = '' then
  begin
    RegDeleteValue(HKLM64, SystemEnvironmentKey, PathValueName);
  end
  else
  begin
    RegWriteExpandStringValue(HKLM64, SystemEnvironmentKey, PathValueName, UpdatedPath);
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    AddInstallDirectoryToPath;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then
  begin
    RemoveInstallDirectoryFromPath;
  end;
end;
