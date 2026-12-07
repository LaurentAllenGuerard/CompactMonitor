; The CompactPerf installer (Inno Setup 6.3 or later). scripts\release.ps1 compiles it:
;   ISCC /DAppVersion=1.0.0 /DAppDir=<published app folder> /DOutputDir=<folder> /DOutputBaseFilename=<name>
;        [/DSign "/Ssigntool=<command>"] installer\CompactPerf.iss
; It installs for the current user only (no admin rights): %LocalAppData%\Programs\CompactPerf, a Start menu entry,
; optionally a desktop shortcut and the start-at-sign-in entry the widget's own menu also sets.

#ifndef AppVersion
  #error Pass /DAppVersion=x.y.z (scripts\release.ps1 does)
#endif
#ifndef AppDir
  #error Pass /DAppDir=<published app folder> (scripts\release.ps1 does)
#endif
#ifndef OutputDir
  #define OutputDir "..\publish\release"
#endif
#ifndef OutputBaseFilename
  #define OutputBaseFilename "CompactPerf-" + AppVersion + "-win-x64-setup"
#endif

#define RepoUrl "https://github.com/LaurentAllenGuerard/CompactMonitor"

[Setup]
AppId={{F3800B5C-EA42-422E-BC67-C0D5C4DBFFE2}
AppName=CompactPerf
AppVersion={#AppVersion}
AppVerName=CompactPerf {#AppVersion}
; the signature says Vision EEG; the Apps list shows both names
AppPublisher=Laurent Allen Guerard (Vision EEG)
AppPublisherURL={#RepoUrl}
AppSupportURL={#RepoUrl}/issues
AppUpdatesURL={#RepoUrl}/releases
AppCopyright=Copyright (c) 2026 Laurent Allen Guerard. MIT License.
VersionInfoVersion={#AppVersion}
VersionInfoDescription=CompactPerf Setup
DefaultDirName={autopf}\CompactPerf
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
SetupIconFile=..\src\CompactPerf\Assets\app.ico
UninstallDisplayIcon={app}\CompactPerf.exe
UninstallDisplayName=CompactPerf
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
OutputDir={#OutputDir}
OutputBaseFilename={#OutputBaseFilename}
; the widget is asked to exit by the [Code] below before any file is replaced
CloseApplications=no
#ifdef Sign
SignTool=signtool
SignedUninstaller=yes
#endif

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "autostart"; Description: "Start CompactPerf when I sign in to Windows"; GroupDescription: "Startup:"

[Files]
Source: "{#AppDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autoprograms}\CompactPerf"; Filename: "{app}\CompactPerf.exe"
Name: "{autodesktop}\CompactPerf"; Filename: "{app}\CompactPerf.exe"; Tasks: desktopicon

[Registry]
; the same value the widget's "Start with Windows" menu item writes (Autostart.cs), so the menu shows it checked
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "CompactPerf"; \
    ValueData: """{app}\CompactPerf.exe"""; Tasks: autostart; Flags: uninsdeletevalue

[Run]
Filename: "{app}\CompactPerf.exe"; Description: "{cm:LaunchProgram,CompactPerf}"; Flags: nowait postinstall skipifsilent

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';

{ The widget holds the mutex "CompactPerf-<user name>" while it runs (Program.cs). }
function WidgetRunning(): Boolean;
begin
  Result := CheckForMutexes('CompactPerf-' + GetUserNameString);
end;

{ Its files cannot be replaced or removed while it runs: ask the user to exit it. A silent run just stops. }
function WidgetClosed(Silent: Boolean): Boolean;
begin
  Result := True;
  while WidgetRunning() do
  begin
    if Silent or (MsgBox('CompactPerf is running. Exit it (right-click the widget or its notification-area icon, ' +
                         'then Exit) and click Retry.', mbInformation, MB_RETRYCANCEL) <> IDRETRY) then
    begin
      Result := False;
      Exit;
    end;
  end;
end;

function InitializeSetup(): Boolean;
begin
  Result := WidgetClosed(WizardSilent());
end;

function InitializeUninstall(): Boolean;
begin
  Result := WidgetClosed(UninstallSilent());
end;

{ The widget's own "Start with Windows" entry, set from its menu, goes too when it points into this install. }
procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Value: String;
begin
  if (CurUninstallStep = usUninstall) and RegQueryStringValue(HKCU, RunKey, 'CompactPerf', Value) and
     (Pos(Lowercase(ExpandConstant('{app}')), Lowercase(Value)) > 0) then
    RegDeleteValue(HKCU, RunKey, 'CompactPerf');
end;
