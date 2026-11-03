; BeBoosted per-user installer (Inno Setup 6). Built by packaging/package.ps1, which
; passes AppVersion, SourceDir (the self-contained publish folder) and OutputDir.
;
; What it guarantees about user data:
;   * The program installs to %LOCALAPPDATA%\Programs\BeBoosted; the data root
;     (%LOCALAPPDATA%\BeBoosted, or BEBOOSTED_DATA_DIR when set) is never written to
;     except for the backups folder below, and never removed — not by an update and
;     not by uninstall.
;   * Before any install or update, the database files are copied to
;     <data root>\backups\<timestamp>\, because a newer build may migrate the schema
;     on its first start.

#ifndef AppVersion
  #error AppVersion must be defined (run packaging/package.ps1)
#endif
#ifndef SourceDir
  #error SourceDir must be defined (run packaging/package.ps1)
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif

[Setup]
AppId={{6C1E0B7A-3F2D-4B8E-9A51-2D7F4C8B0E93}
AppName=BeBoosted
AppVersion={#AppVersion}
AppVerName=BeBoosted {#AppVersion}
AppPublisher=BeBoosted
DefaultDirName={autopf}\BeBoosted
; Fixed location: an update clears the install folder before copying, so it must never
; be pointed at a folder holding anything else (least of all the data root).
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir={#OutputDir}
OutputBaseFilename=BeBoosted-Setup-{#AppVersion}
SetupIconFile=..\src\BeBoosted.Desktop\Assets\BeBoosted.ico
UninstallDisplayIcon={app}\BeBoosted.exe
UninstallDisplayName=BeBoosted
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
; Close a running copy (via Restart Manager) before files are replaced, so the backup
; below sees a database with no open writer.
CloseApplications=yes
RestartApplications=no

[Tasks]
Name: "desktopicon"; Description: "Create a &desktop shortcut"; GroupDescription: "Shortcuts:"

[InstallDelete]
; Stale assemblies from an older build must not linger next to the new ones.
Type: filesandordirs; Name: "{app}\*"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\BeBoosted"; Filename: "{app}\BeBoosted.exe"; WorkingDir: "{app}"
Name: "{autodesktop}\BeBoosted"; Filename: "{app}\BeBoosted.exe"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
Filename: "{app}\BeBoosted.exe"; Description: "Open BeBoosted now"; Flags: nowait postinstall skipifsilent

[Code]
function DataRoot(): String;
begin
  Result := GetEnv('BEBOOSTED_DATA_DIR');
  if Result = '' then
    Result := ExpandConstant('{localappdata}\BeBoosted');
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  // Belt and braces for the fixed-folder rule above ([InstallDelete] wipes {app}).
  if FileExists(ExpandConstant('{app}\beboosted.db'))
     or (CompareText(RemoveBackslashUnlessRoot(ExpandConstant('{app}')),
                     RemoveBackslashUnlessRoot(DataRoot())) = 0) then
    Result := 'The install folder holds BeBoosted data, so Setup will not write to it: ' +
      ExpandConstant('{app}');
end;

procedure BackUpDatabase();
var
  Source, Target: String;
begin
  Source := AddBackslash(DataRoot()) + 'beboosted.db';
  if not FileExists(Source) then
    Exit;

  Target := AddBackslash(DataRoot()) + 'backups\' +
    GetDateTimeString('yyyymmdd-hhnnss', '-', '-');
  if not ForceDirectories(Target) then
    RaiseException('Could not create the backup folder ' + Target);

  // The -wal file can hold committed writes not yet folded into the main file, so it
  // travels with it; -shm is rebuilt by SQLite and copied only for a faithful snapshot.
  if not FileCopy(Source, AddBackslash(Target) + 'beboosted.db', True) then
    RaiseException('Could not back up ' + Source);
  if FileExists(Source + '-wal') then
    FileCopy(Source + '-wal', AddBackslash(Target) + 'beboosted.db-wal', True);
  if FileExists(Source + '-shm') then
    FileCopy(Source + '-shm', AddBackslash(Target) + 'beboosted.db-shm', True);

  Log('Backed up the BeBoosted database to ' + Target);
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssInstall then
    BackUpDatabase();
end;
