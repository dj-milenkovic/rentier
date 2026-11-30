#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef SourcePath
  #define SourcePath "..\..\publish\win-x64-velopack"
#endif
#ifndef OutputPath
  #define OutputPath "..\..\artifacts"
#endif
#ifndef IconPath
  #define IconPath "..\..\Assets\Icons\rentier.ico"
#endif

#if !FileExists(AddBackslash(SourcePath) + "Update.exe")
  #error SourcePath must be Velopack's portable layout (Update.exe is missing)
#endif

#define MainExe "Rentier.exe"

[Setup]
AppId={{F7A3B2C1-D4E5-4F6A-8B9C-0D1E2F3A4B5C}
AppName=Rentier
AppVersion={#AppVersion}
AppVerName=Rentier {#AppVersion}
UninstallDisplayName=Rentier
AppPublisher=Rentier
AppPublisherURL=https://github.com/dj-milenkovic/rentier
DefaultDirName={autopf}\Rentier
DefaultGroupName=Rentier
DisableProgramGroupPage=yes
OutputDir={#OutputPath}
OutputBaseFilename=Rentier-{#AppVersion}-win-x64-setup
SetupIconFile={#IconPath}
UninstallDisplayIcon={app}\{#MainExe}
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
PrivilegesRequired=lowest
LicenseFile=..\..\LICENSE
MinVersion=10.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[InstallDelete]
Type: files; Name: "{app}\Rentier.Desktop.exe"
Type: filesandordirs; Name: "{app}\current"
Type: filesandordirs; Name: "{app}\packages"

[Files]
Source: "{#SourcePath}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Rentier"; Filename: "{app}\{#MainExe}"; IconFilename: "{app}\{#MainExe}"
Name: "{group}\{cm:UninstallProgram,Rentier}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\Rentier"; Filename: "{app}\{#MainExe}"; IconFilename: "{app}\{#MainExe}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MainExe}"; Description: "{cm:LaunchProgram,Rentier}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
Type: filesandordirs; Name: "{app}\current"
Type: filesandordirs; Name: "{app}\packages"

[Code]
const
  ClassicUninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\{F7A3B2C1-D4E5-4F6A-8B9C-0D1E2F3A4B5C}_is1';

function FindAllUsersInstall(var Location: String): Boolean;
begin
  Location := '';
  Result := IsWin64 and RegKeyExists(HKLM64, ClassicUninstallKey);
  if Result then
    RegQueryStringValue(HKLM64, ClassicUninstallKey, 'InstallLocation', Location)
  else
  begin
    Result := RegKeyExists(HKLM32, ClassicUninstallKey);
    if Result then
      RegQueryStringValue(HKLM32, ClassicUninstallKey, 'InstallLocation', Location);
  end;
end;

function InitializeSetup(): Boolean;
var
  Location: String;
begin
  Result := True;
  if FindAllUsersInstall(Location) then
  begin
    if Location = '' then
      Location := '(Program Files)';
    SuppressibleMsgBox(
      'Rentier is already installed for all users of this computer, in:' + #13#10 +
      Location + #13#10#13#10 +
      'This version installs for your account only, so that it can update itself, and cannot replace that copy.' + #13#10 +
      'Uninstall Rentier in Settings > Apps first, then run this installer again.' + #13#10#13#10 +
      'Your data is not affected: it is stored in your user profile, not in the install folder.',
      mbCriticalError, MB_OK, IDOK);
    Result := False;
  end;
end;
