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
AppVerName={#ProductName}
AppPublisher={#Publisher}
AppComments=Bản xem thử theo từng người dùng. Không dịch vụ nền, không tự khởi động.
VersionInfoVersion={#FileVersion}
VersionInfoProductVersion={#FileVersion}
VersionInfoProductName={#ProductName}
VersionInfoCompany={#Publisher}
VersionInfoDescription={#ProductName}
VersionInfoCopyright={#Copyright}
VersionInfoOriginalFileName=3TViewer-Setup.exe
DefaultDirName={localappdata}\Programs\3TViewer
DefaultGroupName={#ProductName}
DisableDirPage=yes
DisableProgramGroupPage=yes
UsePreviousGroup=no
PrivilegesRequired=lowest
ArchitecturesAllowed=x64os
MinVersion=10.0.17763
OutputDir={#OutputDir}
OutputBaseFilename=3TViewer-Setup
SetupIconFile=..\assets\3TView.ico
UninstallDisplayIcon={app}\Assets\3TView-{#FileVersion}.ico
UninstallDisplayName={#ProductName}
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
Name: "{group}\{#ProductName}"; Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\3TView-{#FileVersion}.ico"; AppUserModelID: "ThreeTView.Desktop"
Name: "{group}\{cm:UninstallProgram,{#ProductName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#ProductName}"; Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\3TView-{#FileVersion}.ico"; AppUserModelID: "ThreeTView.Desktop"; Tasks: desktopicon

[Run]
Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; Description: "Mở 3TViewer"; Flags: nowait postinstall skipifsilent unchecked

[Code]
// Only migrate shortcuts targeting this installation.
procedure MigrateShortcut(const OldPath, NewPath: String);
var
  Shell, Link: Variant;
begin
  if not FileExists(OldPath) then exit;
  try
    Shell := CreateOleObject('WScript.Shell');
    Link := Shell.CreateShortcut(OldPath);
    if (CompareText(Link.TargetPath, ExpandConstant('{app}\3TViewer.exe')) <> 0) and
       (CompareText(Link.TargetPath, ExpandConstant('{app}\3TView.exe')) <> 0) then exit;
    if not FileExists(NewPath) then
    begin
      Link.TargetPath := ExpandConstant('{app}\3TViewer.exe');
      Link.IconLocation := ExpandConstant('{app}\Assets\3TView-{#FileVersion}.ico,0');
      Link.Save;
      if not RenameFile(OldPath, NewPath) then Log('Cannot rename ' + OldPath);
    end
    else begin
      Link := Shell.CreateShortcut(NewPath);
      if CompareText(Link.TargetPath, ExpandConstant('{app}\3TViewer.exe')) = 0 then
        DeleteFile(OldPath);
    end;
  except
    Log('Cannot migrate ' + OldPath);
  end;
end;

procedure NormalizeLinks(const Folder, Destination: String);
begin
  MigrateShortcut(Folder + '\3TView.lnk', Destination);
  MigrateShortcut(Folder + '\3TViewer – Nhận hỗ trợ bằng ID và PIN.lnk', Destination);
  MigrateShortcut(Folder + '\3TView – Nhận hỗ trợ bằng ID và PIN.lnk', Destination);
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  Menu, Legacy: String;
begin
  if CurStep = ssPostInstall then
  begin
    Menu := ExpandConstant('{group}\3TViewer.lnk');
    Legacy := ExpandConstant('{userprograms}\3TView');
    NormalizeLinks(ExpandConstant('{group}'), Menu);
    NormalizeLinks(Legacy, Menu);
    MigrateShortcut(Legacy + '\3TViewer.lnk', Menu);
    RemoveDir(Legacy);
    NormalizeLinks(ExpandConstant('{userdesktop}'), ExpandConstant('{userdesktop}\3TViewer.lnk'));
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
