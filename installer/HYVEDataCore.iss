#ifndef MyAppVersion
#define MyAppVersion "1.0.0"
#endif

#ifndef MyRuntime
#define MyRuntime "win-x64"
#endif

#define MyAppName "HYVE Data Core"
#define MyPublisher "VibeSoftware Solutions"
#define MyCreator "Anthony S. Owens"
#define MyLocation "Wilson, NC"
#define MyContactEmail "mAJIXX@VIBESOFTWARESOLUTIONS.COM"
#define MyFeatureSummary "Includes progress reporting and cancellation, parallel chunk encryption, Reed-Solomon recovery generation, installer and MSIX packaging, keyfile and Argon2id support, signed manifests, and consumer release assets."
#define ReleaseName "HYVE-Data-Core-v" + MyAppVersion + "-" + MyRuntime
#define ReleaseDir "..\releases\" + ReleaseName
#define OutputDir "..\releases\installer"

[Setup]
AppId={{1FC6C457-1FBB-4B4F-98EE-5923D58A845B}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyPublisher}
AppContact={#MyCreator}, {#MyPublisher}, {#MyLocation}, {#MyContactEmail}
AppComments=Pattern-based encrypted storage by {#MyCreator} with {#MyPublisher}. {#MyFeatureSummary}
AppCopyright=Copyright (C) 2026 {#MyCreator} / {#MyPublisher}
AppSupportURL=mailto:{#MyContactEmail}
DefaultDirName={autopf}\HYVE Data Core
DefaultGroupName=HYVE Data Core
DisableProgramGroupPage=yes
InfoBeforeFile={#ReleaseDir}\README.md
LicenseFile={#ReleaseDir}\LICENSE
OutputDir={#OutputDir}
OutputBaseFilename=HYVE-Data-Core-Setup-v{#MyAppVersion}-{#MyRuntime}
SetupIconFile=..\assets\branding\hyve-data-core.ico
UninstallDisplayIcon={app}\Desktop\HYVE Data Core.exe
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
MinVersion=10.0
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
ChangesEnvironment=yes
SetupLogging=yes
VersionInfoCompany={#MyPublisher}
VersionInfoDescription=HYVE Data Core v{#MyAppVersion} - {#MyFeatureSummary}
VersionInfoProductName={#MyAppName}
VersionInfoProductVersion={#MyAppVersion}
VersionInfoCopyright=Copyright (C) 2026 {#MyCreator} / {#MyPublisher}

[Messages]
WelcomeLabel1=Welcome to the {#MyAppName} {#MyAppVersion} Setup Wizard
WelcomeLabel2={#MyAppName} is pattern-based encrypted storage created by {#MyCreator} with {#MyPublisher} from {#MyLocation}. Contact: {#MyContactEmail}.%n%nThis v{#MyAppVersion} installer includes the completed roadmap feature set: progress reporting, operation cancellation, parallel chunk encryption, recovery generation, installer and MSIX packaging, keyfile and Argon2id support, signed manifests, and consumer release assets.

[Tasks]
Name: "desktopicon"; Description: "Create a HYVE Data Core desktop shortcut"; GroupDescription: "Shortcuts:"; Flags: unchecked
Name: "addtopath"; Description: "Add the hyvedatacore v1.0 CLI to my user PATH"; GroupDescription: "Command line:"; Flags: unchecked

[Files]
Source: "{#ReleaseDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\HYVE Data Core"; Filename: "{app}\Desktop\HYVE Data Core.exe"; WorkingDir: "{app}\Desktop"
Name: "{group}\HYVE Data Core CLI"; Filename: "{cmd}"; Parameters: "/K ""hyvedatacore.exe --help"""; WorkingDir: "{app}\CLI"; IconFilename: "{app}\CLI\hyvedatacore.exe"
Name: "{group}\HYVE Data Core Docs"; Filename: "{app}\docs\HYVEDATA_FORMAT.md"
Name: "{group}\Uninstall HYVE Data Core"; Filename: "{uninstallexe}"
Name: "{autodesktop}\HYVE Data Core"; Filename: "{app}\Desktop\HYVE Data Core.exe"; WorkingDir: "{app}\Desktop"; Tasks: desktopicon

[Run]
Filename: "{app}\Desktop\HYVE Data Core.exe"; Description: "Launch HYVE Data Core"; Flags: nowait postinstall skipifsilent unchecked

[Registry]
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{app}\CLI"; Check: NeedsNewUserPath
Root: HKCU; Subkey: "Environment"; ValueType: expandsz; ValueName: "Path"; ValueData: "{olddata};{app}\CLI"; Check: NeedsAppendedUserPath; Flags: preservestringtype

[Code]
function UserPathContainsCli(CurrentPath: string): Boolean;
var
  NormalCurrent: string;
  NormalCli: string;
begin
  NormalCurrent := LowerCase(';' + CurrentPath + ';');
  NormalCli := LowerCase(';' + ExpandConstant('{app}\CLI') + ';');
  StringChangeEx(NormalCurrent, '/', '\', True);
  StringChangeEx(NormalCli, '/', '\', True);
  Result := Pos(NormalCli, NormalCurrent) > 0;
end;

function NeedsNewUserPath: Boolean;
var
  CurrentPath: string;
begin
  if not WizardIsTaskSelected('addtopath') then
  begin
    Result := False;
    exit;
  end;

  if not RegQueryStringValue(HKCU, 'Environment', 'Path', CurrentPath) then
    CurrentPath := '';

  Result := (CurrentPath = '');
end;

function NeedsAppendedUserPath: Boolean;
var
  CurrentPath: string;
begin
  if not WizardIsTaskSelected('addtopath') then
  begin
    Result := False;
    exit;
  end;

  if not RegQueryStringValue(HKCU, 'Environment', 'Path', CurrentPath) then
    CurrentPath := '';

  Result := (CurrentPath <> '') and (not UserPathContainsCli(CurrentPath));
end;
