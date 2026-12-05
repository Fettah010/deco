#ifndef AppVersion
  #define AppVersion "0.0.0"
#endif
#ifndef VersionInfoVersion
  #define VersionInfoVersion "0.0.0.0"
#endif
#ifndef PayloadDir
  #define PayloadDir ".."
#endif
#ifndef OutputDir
  #define OutputDir "..\..\artifacts"
#endif
#ifndef RepoRoot
  #define RepoRoot "..\.."
#endif

#define AppName "deco (DevEcosystem Commander)"

[Setup]
AppId={{C7FBE6B5-A8D0-4C6C-A5C2-75D3B4BB9F01}
AppName={#AppName}
AppVersion={#AppVersion}
AppVerName={#AppName} {#AppVersion}
AppPublisher=DevEcosystem
AppPublisherURL=https://github.com/Fettah010/deco
AppSupportURL=https://github.com/Fettah010/deco/issues
AppUpdatesURL=https://github.com/Fettah010/deco/releases
DefaultDirName={localappdata}\Programs\deco
DefaultGroupName=deco
DisableProgramGroupPage=yes
LicenseFile={#RepoRoot}\LICENSE
UninstallDisplayName={#AppName}
UninstallDisplayIcon={app}\deco.exe
OutputDir={#OutputDir}
OutputBaseFilename=deco-{#AppVersion}-win-x64-setup
VersionInfoVersion={#VersionInfoVersion}
VersionInfoCompany=DevEcosystem
VersionInfoDescription=deco command-line installer
VersionInfoProductName={#AppName}
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
ArchitecturesInstallIn64BitMode=x64os
MinVersion=10.0.17763
WizardStyle=modern
Compression=lzma2/ultra64
SolidCompression=yes
SetupLogging=yes
ChangesEnvironment=yes
Uninstallable=yes

[Tasks]
Name: "addtopath"; Description: "Add deco to the current user's PATH"; GroupDescription: "Command-line integration:"; Flags: checkedonce
Name: "powershellcompletion"; Description: "Enable PowerShell tab completion for this user"; GroupDescription: "Shell integration:"; Flags: unchecked checkedonce

[Files]
Source: "{#PayloadDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Code]
function RunUserIntegration(IsUninstall: Boolean): Boolean;
var
  Args: String;
  ResultCode: Integer;
begin
  Args := '-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "' +
    ExpandConstant('{app}\_installer\install.ps1') + '" -ConfigureOnly -InstallDir "' +
    ExpandConstant('{app}') + '"';

  if IsUninstall then
    Args := Args + ' -Uninstall'
  else begin
    if WizardIsTaskSelected('addtopath') then
      Args := Args + ' -AddToPath';
    if WizardIsTaskSelected('powershellcompletion') then
      Args := Args + ' -PowerShellCompletions';
  end;

  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    Args, '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  if Result then
    Result := ResultCode = 0;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
    if not RunUserIntegration(False) then
      SuppressibleMsgBox('deco was installed, but Windows could not configure the selected user integrations.' + #13#10#13#10 +
        'The executable is available in the selected install folder. You can rerun the installer to retry.', mbError, MB_OK, IDOK);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
begin
  if CurUninstallStep = usUninstall then
    if not RunUserIntegration(True) then
      SuppressibleMsgBox('The deco files will be removed, but Windows could not remove every PATH or PowerShell profile integration.',
        mbError, MB_OK, IDOK);
end;
