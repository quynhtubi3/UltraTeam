; 3TViewer per-user installer. Build with scripts/build-release.ps1; do not compile by hand.
#ifndef StageDir
  #error Pass /DStageDir=<packaged publish directory> to ISCC
#endif
#ifndef AppVersion
  #define AppVersion "0.0.0-local"
#endif
#ifndef FileVersion
  #define FileVersion "0.0.0.0"
#endif
#ifndef ProductName
  #define ProductName "3TViewer"
#endif
#ifndef Publisher
  #define Publisher "3TViewer"
#endif
#ifndef Copyright
  #define Copyright "Copyright (C) 2026 3TViewer"
#endif
#ifndef OutputDir
  #define OutputDir "."
#endif
#ifndef InstallerAppId
  #define InstallerAppId "{{BFF493CF-1254-4E79-82AA-DAA150B4D3F1}"
#endif

[Setup]
; The override is for isolated qualification builds, never an upgrade identity change.
AppId={#InstallerAppId}
AppName={#ProductName}
AppVersion={#AppVersion}
AppVerName={#ProductName} {#AppVersion}
AppPublisher={#Publisher}
AppComments=Bản xem thử theo từng người dùng. Không dịch vụ nền, không tự khởi động.
VersionInfoVersion={#FileVersion}
VersionInfoProductVersion={#FileVersion}
VersionInfoProductName={#ProductName}
VersionInfoCompany={#Publisher}
VersionInfoDescription={#ProductName} Setup
VersionInfoCopyright={#Copyright}
VersionInfoOriginalFileName=3TViewer-Setup.exe
DefaultDirName={localappdata}\Programs\3TViewer
DefaultGroupName={#ProductName}
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=3TViewer-Setup
SetupIconFile=..\assets\3TView.ico
UninstallDisplayIcon={app}\Assets\3TView-{#FileVersion}.ico
UninstallDisplayName={#ProductName} {#AppVersion}
Compression=lzma2/ultra64
SolidCompression=yes
WizardStyle=modern
ChangesAssociations=no
ChangesEnvironment=no
CloseApplications=yes
RestartApplications=no
InfoBeforeFile=PREINSTALL-VI.txt
ShowLanguageDialog=auto
SetupLogging=yes
Uninstallable=yes
UsePreviousAppDir=yes

[Languages]
Name: "vietnamese"; MessagesFile: "Vietnamese.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
; Replace only files owned by this payload. Never recursively clear {app}:
; /DIR or an existing upgrade location may also contain unrelated user files.
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#ProductName} – Nhận hỗ trợ bằng ID và PIN"; Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\3TView-{#FileVersion}.ico"; AppUserModelID: "ThreeTView.Desktop"
Name: "{group}\{cm:UninstallProgram,{#ProductName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#ProductName} – Nhận hỗ trợ bằng ID và PIN"; Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\3TView-{#FileVersion}.ico"; AppUserModelID: "ThreeTView.Desktop"; Tasks: desktopicon

[Run]
Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; Description: "Mở 3TViewer để nhận hỗ trợ bằng ID và PIN"; Flags: nowait postinstall skipifsilent unchecked

[Code]
// Older shortcuts share the taskbar identity with the current support shortcut.
// Preserve how they launch the app and replace only the bundled versioned icon.
procedure RefreshLegacyIcon(const Shortcut: String);
var
  Shell, Link: Variant;
  OldIcon, Prefix: String;
begin
  if not FileExists(Shortcut) then exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(Shortcut);
    if (CompareText(Link.TargetPath, ExpandConstant('{app}\3TViewer.exe')) <> 0) and
       (CompareText(Link.TargetPath, ExpandConstant('{app}\3TView.exe')) <> 0) then exit;
    OldIcon := Link.IconLocation;
    Prefix := ExpandConstant('{app}\Assets\3TView-1.0.0.');
    if CompareText(Copy(OldIcon, 1, Length(Prefix)), Prefix) <> 0 then exit;
    if CompareText(ExtractFileDir(OldIcon), ExpandConstant('{app}\Assets')) <> 0 then exit;
    Link.TargetPath := ExpandConstant('{app}\3TViewer.exe');
    Link.IconLocation := ExpandConstant('{app}\Assets\3TView-{#FileVersion}.ico,0');
    Link.Save;
  except
    Log('Unable to refresh an older 3TViewer shortcut icon.');
  end;
end;

procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then
  begin
    RefreshLegacyIcon(ExpandConstant('{userprograms}\3TView\3TView.lnk'));
    RefreshLegacyIcon(ExpandConstant('{userprograms}\3TView\3TViewer.lnk'));
    RefreshLegacyIcon(ExpandConstant('{userprograms}\3TViewer\3TViewer.lnk'));
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  DataDir: String;
begin
  if CurUninstallStep = usPostUninstall then
  begin
    DataDir := ExpandConstant('{localappdata}\3TView');
    if DirExists(DataDir) and not UninstallSilent then
    begin
      if MsgBox('Dữ liệu 3TViewer vẫn còn trong:' + #13#10 + DataDir + #13#10#13#10 +
        'Bạn có muốn xóa toàn bộ danh tính thiết bị, mật khẩu tạm thời và lịch sử không?' + #13#10 +
        'Thao tác này không thể hoàn tác. Chọn Không để giữ lại dữ liệu.',
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
