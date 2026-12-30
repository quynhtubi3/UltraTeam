; 3TViewer per-user installer. Build with scripts/build-release.ps1; do not compile by hand.
#ifdef Win7Only
  #ifndef StageDirWin7
    #error Win7Only requires StageDirWin7
  #endif
  #ifdef StageDirX86
    #error Win7Only cannot include modern binaries
  #endif
#elif !defined(StageDir)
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
AppComments={cm:ViewerInstallInfo}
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
#if defined(StageDirX86) || defined(Win7Only)
ArchitecturesAllowed=x86os or x64os
#else
ArchitecturesAllowed=x64os
#endif
#ifdef StageDirWin7
  #ifdef Win7Only
OnlyBelowVersion=6.2
  #elif !defined(StageDirX86)
    #error A Windows 7 preview requires both modern architectures.
  #endif
MinVersion=6.1sp1
#else
MinVersion=10.0.17763
#endif
OutputDir={#OutputDir}
OutputBaseFilename=3TViewer-Setup
SetupIconFile=..\assets\3TView.ico
UninstallDisplayIcon={app}\Assets\3TView-{#FileVersion}.ico
UninstallDisplayName={#ProductName}
#if defined(StageDirX86) || defined(Win7Only)
Compression=lzma2/normal
#else
Compression=lzma2/ultra64
#endif
SolidCompression=yes
WizardStyle=modern
ChangesAssociations=no
ChangesEnvironment=no
CloseApplications=yes
RestartApplications=no
DisableWelcomePage=yes
ShowLanguageDialog=no
UsePreviousLanguage=yes
LanguageDetectionMethod=uilanguage
SetupLogging=yes
Uninstallable=yes
UsePreviousAppDir=yes

#include "InstallerLanguages.iss"
#include "LanguagePicker.iss"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked

[Files]
; Replace only files owned by this payload. Never recursively clear {app}:
; /DIR or an existing upgrade location may also contain unrelated user files.
#ifdef Win7Only
Source: "{#StageDirWin7}\*"; DestDir: "{app}"; Check: Windows7; Flags: ignoreversion recursesubdirs createallsubdirs
#elif defined(StageDirX86)
; IsWin64 reports the OS architecture even while Setup itself runs under WOW64.
#ifdef StageDirWin7
Source: "{#StageDir}\*"; DestDir: "{app}"; Check: ModernX64; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StageDirX86}\*"; DestDir: "{app}"; Check: ModernX86; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak
Source: "{#StageDirWin7}\*"; DestDir: "{app}"; Check: Windows7; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak
#else
Source: "{#StageDir}\*"; DestDir: "{app}"; Check: IsWin64; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "{#StageDirX86}\*"; DestDir: "{app}"; Check: not IsWin64; Flags: ignoreversion recursesubdirs createallsubdirs solidbreak
#endif
#else
Source: "{#StageDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
#endif

[Icons]
#ifdef StageDirWin7
Name: "{group}\{#ProductName} – {cm:ViewerCompatibility}"; Filename: "{app}\3TViewer.exe"; Parameters: "--check-windows"; WorkingDir: "{app}"; Check: Windows7
#endif
Name: "{group}\{#ProductName}"; Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\3TView-{#FileVersion}.ico"; AppUserModelID: "ThreeTView.Desktop"
Name: "{group}\{cm:UninstallProgram,{#ProductName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#ProductName}"; Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; WorkingDir: "{app}"; IconFilename: "{app}\Assets\3TView-{#FileVersion}.ico"; AppUserModelID: "ThreeTView.Desktop"; Tasks: desktopicon

[Run]
Filename: "{app}\3TViewer.exe"; Parameters: "--receive-support"; Description: "{cm:LaunchProgram,{#ProductName}}"; Flags: nowait postinstall skipifsilent unchecked

[Code]
#ifdef StageDirWin7
#include "WindowsRoute.iss"

function InitializeSetup(): Boolean;
var
  Release: Cardinal;
begin
#ifdef Win7Only
  Result := Windows7;
#else
  Result := Windows7 or ModernX86 or ModernX64;
#endif
  if not Result then
  begin
    SuppressibleMsgBox(CustomMessage('ViewerWindowsRequired'), mbInformation, MB_OK, IDOK);
    Exit;
  end;
  if Windows7 then
  begin
    Release := 0;
    Result := RegQueryDWordValue(HKLM32, 'SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full', 'Release', Release) and (Release >= 528040);
    if not Result then
      SuppressibleMsgBox(CustomMessage('ViewerDotNetRequired'), mbInformation, MB_OK, IDOK);
  end;
end;
#endif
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
    InitializeViewerLanguage(ExpandConstant('{localappdata}'));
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
      if MsgBox(CustomMessage('ViewerDataFolder') + #13#10 + DataDir + #13#10#13#10 +
        CustomMessage('ViewerRemoveData') + #13#10 + CustomMessage('ViewerKeepData'),
        mbConfirmation, MB_YESNO or MB_DEFBUTTON2) = IDYES then
        DelTree(DataDir, True, True, True);
    end;
  end;
end;
