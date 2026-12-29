; Temporary Windows 7 compatibility check. Never register an app or touch
; any installed Viewer, service, persisted identity, shortcut, or update feed.
[Setup]
AppName=3TViewer • Kiểm tra Windows 7
AppId=ThreeTViewer.Win7Check
AppVersion={#FileVersion}
VersionInfoVersion={#FileVersion}
VersionInfoDescription=3TViewer • Kiểm tra Windows 7
VersionInfoProductName=3TViewer
SetupIconFile=..\assets\3TView.ico
OutputDir={#OutputDir}
OutputBaseFilename=3TViewer-KiemTra-Win7-SP1-x86
MinVersion=6.1sp1
ArchitecturesAllowed=x86os or x64os
PrivilegesRequired=lowest
Uninstallable=no
CreateAppDir=no
UsePreviousAppDir=no
UsePreviousLanguage=no
CloseApplications=no
RestartApplications=no
DisableReadyPage=yes
DisableWelcomePage=yes
DisableFinishedPage=yes
Compression=lzma2/normal
SolidCompression=yes

[Languages]
Name: "vietnamese"; MessagesFile: "Vietnamese.isl"

[Files]
Source: "{#StageDir}\*"; DestDir: "{tmp}\check"; Flags: ignoreversion deleteafterinstall

[Code]
var
  CheckResult: Integer;

function InitializeSetup(): Boolean;
var
  Release: Cardinal;
begin
  Result := RegQueryDWordValue(HKLM32, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) and (Release >= 528040);
  if not Result then
    SuppressibleMsgBox('Cần cài Microsoft .NET Framework 4.8 trước khi chạy kiểm tra Windows 7.', mbInformation, MB_OK, IDOK);
end;

procedure CurStepChanged(Step: TSetupStep);
var
  Args, Folder: String;
begin
  if Step <> ssPostInstall then Exit;
  WizardForm.Hide;
  Folder := ExpandConstant('{tmp}\check');
  Args := '';
  if WizardSilent or (ExpandConstant('{param:SELFTEST|0}') = '1') then Args := '--self-test';
  if not Exec(Folder + '\3TViewer.exe', Args, Folder, SW_SHOWNORMAL, ewWaitUntilTerminated, CheckResult) then
  begin
    CheckResult := 3;
    SuppressibleMsgBox('Không mở được công cụ kiểm tra. Hãy kiểm tra .NET Framework 4.8.', mbError, MB_OK, IDOK);
  end;
end;

function GetCustomSetupExitCode(): Integer;
begin
  Result := CheckResult;
end;
