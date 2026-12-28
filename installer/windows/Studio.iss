; Product metadata comes from the actual staged launcher.
#define Launcher Image + "\FTC Digital Twin Studio.exe"
#define Product GetStringFileInfo(Launcher, "ProductName")
#define Publisher GetStringFileInfo(Launcher, "CompanyName")
#define Version GetStringFileInfo(Launcher, "ProductVersion")
#define Identity "FTCDigitalTwinStudio.Desktop"

[Setup]
AppId={#Identity}
AppName={#Product}
AppVersion={#Version}
AppPublisher={#Publisher}
VersionInfoVersion={#Version}.0
VersionInfoProductVersion={#Version}.0
VersionInfoProductName={#Product}
VersionInfoCompany={#Publisher}
VersionInfoDescription={#Product} Setup
AppMutex=Local\{#Identity}.Installed
SetupMutex=Local\{#Identity}.Setup
DefaultDirName={localappdata}\Programs\{#Product}
DisableDirPage=no
UsePreviousAppDir=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
SetupIconFile=..\..\desktop\assets\Studio.ico
UninstallDisplayIcon={app}\{#Product}.exe
OutputBaseFilename=FTC-Digital-Twin-Studio-Setup
Compression=lzma2/normal
SolidCompression=yes
WizardStyle=modern
DisableProgramGroupPage=yes
CloseApplications=no
RestartApplications=no
ChangesAssociations=no
AllowNoIcons=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "chinesesimp"; MessagesFile: "compiler:Languages\ChineseSimplified.isl"

[Files]
Source: "{#Image}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
Root: HKCU; Subkey: "Software\{#Identity}\Installer"; ValueType: string; ValueName: "Desktop"; ValueData: "{code:DesktopName}"; Flags: uninsdeletevalue uninsdeletekeyifempty
Root: HKCU; Subkey: "Software\{#Identity}\Installer"; ValueType: string; ValueName: "Menu"; ValueData: "{code:MenuName}"; Flags: uninsdeletevalue uninsdeletekeyifempty

[Icons]
Name: "{userdesktop}\{code:DesktopName}"; Filename: "{app}\{#Product}.exe"; WorkingDir: "{app}"; IconFilename: "{app}\{#Product}.exe"; AppUserModelID: "{#Identity}"
Name: "{userprograms}\{code:MenuName}"; Filename: "{app}\{#Product}.exe"; WorkingDir: "{app}"; IconFilename: "{app}\{#Product}.exe"; AppUserModelID: "{#Identity}"

[Run]
Filename: "{app}\{#Product}.exe"; WorkingDir: "{app}"; Description: "{cm:LaunchProgram,{#Product}}"; Flags: nowait postinstall skipifsilent

[Code]
var
  DesktopLink, MenuLink: String;

{ Explorer can still have a new icon open when a user immediately uninstalls.
  Remember just the two installer-selected names before Inno removes its values. }
function InitializeUninstall(): Boolean;
begin
  RegQueryStringValue(HKCU, 'Software\{#Identity}\Installer', 'Desktop', DesktopLink);
  RegQueryStringValue(HKCU, 'Software\{#Identity}\Installer', 'Menu', MenuLink);
  Result := True;
end;

procedure RetryShortcut(Folder, LinkName: String);
var
  Path, Target: String;
  Shell, Shortcut: Variant;
  I: Integer;
begin
  if (Pos('{#Product}', LinkName) <> 1) or (ExtractFileName(LinkName) <> LinkName) then exit;
  Path := ExpandConstant(Folder) + '\' + LinkName + '.lnk';
  for I := 1 to 12 do begin
    if not FileExists(Path) then exit;
    Sleep(250);
    try
      Shell := CreateOleObject('WScript.Shell');
      Shortcut := Shell.CreateShortcut(Path);
      Target := Shortcut.TargetPath;
      Shortcut := Unassigned;
      Shell := Unassigned;
      if CompareText(Target, ExpandConstant('{app}\{#Product}.exe')) <> 0 then exit;
      if DeleteFile(Path) then begin
        Log('Removed previously busy shortcut: ' + Path);
        exit;
      end;
    except
      Log('Waiting for shortcut: ' + Path);
    end;
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usPostUninstall then begin
    RetryShortcut('{userdesktop}', DesktopLink);
    RetryShortcut('{userprograms}', MenuLink);
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := IsDotNetInstalled(net48, 0);
  if not Result then
    SuppressibleMsgBox('FTC Digital Twin Studio requires Microsoft .NET Framework 4.8 or later.', mbError, MB_OK, IDOK);
end;

function ChooseLink(Folder, Key: String): String;
var
  Base: String;
  I: Integer;
begin
  Base := ExpandConstant(Folder) + '\';
  Result := GetPreviousData(Key, '');
  if (Result <> '') and (ExtractFileName(Result) = Result) then exit;
  Result := '{#Product}';
  I := 1;
  while FileExists(Base + Result + '.lnk') do begin
    if I = 1 then Result := '{#Product} (Installed)'
    else Result := '{#Product} (Installed ' + IntToStr(I) + ')';
    I := I + 1;
  end;
end;

function DesktopName(Param: String): String;
begin
  Result := DesktopLink;
end;

function MenuName(Param: String): String;
begin
  Result := MenuLink;
end;

procedure RegisterPreviousData(PreviousDataKey: Integer);
begin
  SetPreviousData(PreviousDataKey, 'DesktopLink', DesktopLink);
  SetPreviousData(PreviousDataKey, 'MenuLink', MenuLink);
end;

function HasFiles(Folder: String): Boolean;
var
  Entry: TFindRec;
begin
  Result := False;
  if FindFirst(AddBackslash(Folder) + '*', Entry) then
  try
    repeat
      if (Entry.Name <> '.') and (Entry.Name <> '..') then begin
        Result := True;
        exit;
      end;
    until not FindNext(Entry);
  finally
    FindClose(Entry);
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  Target, Previous: String;
  Existing, Incoming: Int64;
begin
  Result := '';
  Target := RemoveBackslashUnlessRoot(ExpandConstant('{app}'));
  if (Pos(';', Target) > 0) or (Length(Target) > 150) then begin
    Result := 'Choose a shorter installation path (up to 150 characters) without semicolons.';
    exit;
  end;
  if RegQueryStringValue(HKCU, 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{#Identity}_is1',
     'InstallLocation', Previous) and (Previous <> '') then begin
    if CompareText(RemoveBackslashUnlessRoot(Previous), Target) <> 0 then begin
      Result := 'Upgrade in the existing folder or uninstall first to change folders.';
      exit;
    end;
    if GetPackedVersion(Target + '\{#Product}.exe', Existing) and
       StrToVersion('{#Version}.0', Incoming) and (ComparePackedVersion(Existing, Incoming) > 0) then begin
      Result := 'A newer version is installed. Uninstall it before downgrading.';
      exit;
    end;
  end else if DirExists(Target) and HasFiles(Target) then begin
    Result := 'Choose an empty folder. Your existing files will be preserved.';
    exit;
  end;
  DesktopLink := ChooseLink('{userdesktop}', 'DesktopLink');
  MenuLink := ChooseLink('{userprograms}', 'MenuLink');
end;
