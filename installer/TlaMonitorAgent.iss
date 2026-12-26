; Inno Setup 6 Script for TLA Parent Guard Windows Agent (TlaAgentSetup.exe)
#define MyAppName "TLA Parent Guard Agent"
#define MyAppVersion "1.1.0"
#define MyAppPublisher "TLA Family Guard"
#define MyServiceName "TlaMonitorService"
#define PublishDir "..\publish\win-x64"

[Setup]
AppId={{8E94A6D2-5B17-4E3D-9C41-7F20A1B8E206}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppPublisher={#MyAppPublisher}
DefaultDirName={autopf}\TlaMonitorAgent
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\dist
OutputBaseFilename=TlaAgentSetup_v1.1.0
Compression=lzma2/fast
SolidCompression=yes
WizardStyle=modern
CloseApplications=no

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Files]
Source: "{#PublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Registry]
; Auto-start Stealth UI for every user logging into Windows
Root: HKLM; Subkey: "SOFTWARE\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "TlaMonitorAgentUI"; ValueData: """{app}\MonitorAgent.UI.exe"" --stealth"; Flags: uninsdeletevalue

[Run]
; Create & configure Windows Service (LocalSystem, Auto-start, Auto-restart after 5s on crash)
Filename: "sc.exe"; Parameters: "stop {#MyServiceName}"; Flags: runhidden; StatusMsg: "Preparing service..."
Filename: "sc.exe"; Parameters: "create {#MyServiceName} binPath= ""\""{app}\MonitorAgent.Service.exe\"""" start= auto DisplayName= ""TLA Parent Guard Service"""; Flags: runhidden; StatusMsg: "Registering Windows Service..."
Filename: "sc.exe"; Parameters: "config {#MyServiceName} start= auto binPath= ""\""{app}\MonitorAgent.Service.exe\"""""; Flags: runhidden
Filename: "sc.exe"; Parameters: "description {#MyServiceName} ""Background parental monitoring and time control service"""; Flags: runhidden
Filename: "sc.exe"; Parameters: "failure {#MyServiceName} reset= 60 actions= restart/5000/restart/5000/restart/5000"; Flags: runhidden
Filename: "sc.exe"; Parameters: "start {#MyServiceName}"; Flags: runhidden; StatusMsg: "Starting TLA Monitor Service..."

; Launch Pairing Wizard on fresh install, or Stealth UI automatically on upgrade
Filename: "{app}\MonitorAgent.UI.exe"; Parameters: "--pair"; Description: "Mo cua so Ghep noi May tinh (Pairing Code)"; Flags: nowait postinstall skipifsilent runasoriginaluser; Check: not IsAlreadyPaired
Filename: "{app}\MonitorAgent.UI.exe"; Parameters: "--stealth"; Flags: nowait skipifsilent runasoriginaluser; Check: IsAlreadyPaired

[UninstallRun]
Filename: "sc.exe"; Parameters: "stop {#MyServiceName}"; Flags: runhidden; RunOnceId: "StopTlaSvc"
Filename: "sc.exe"; Parameters: "delete {#MyServiceName}"; Flags: runhidden; RunOnceId: "DelTlaSvc"
Filename: "taskkill.exe"; Parameters: "/F /IM MonitorAgent.UI.exe"; Flags: runhidden; RunOnceId: "KillTlaUi"

[Code]
function IsAlreadyPaired(): Boolean;
begin
  Result := FileExists(ExpandConstant('{commonappdata}\TlaMonitorAgent\vault\agent_config.dat'));
end;

// Stop existing service & UI cleanly before upgrading files
function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode: Integer;
begin
  Exec('sc.exe', 'stop {#MyServiceName}', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec('taskkill.exe', '/F /IM MonitorAgent.UI.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Sleep(1200);
  Result := '';
end;

// Protect Uninstallation with Parent Master PIN!
function InitializeUninstall(): Boolean;
var
  UiExe: String;
  ResultCode: Integer;
begin
  UiExe := ExpandConstant('{app}\MonitorAgent.UI.exe');
  if FileExists(UiExe) then
  begin
    if Exec(UiExe, '--verify-uninstall', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ResultCode) then
    begin
      if ResultCode <> 0 then
      begin
        MsgBox('Khong the go cai dat vi chua xac thuc dung Ma PIN Phu huynh!', mbError, MB_OK);
        Result := False;
        Exit;
      end;
    end;
  end;
  Result := True;
end;
