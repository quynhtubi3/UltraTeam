# Exercise the production language definitions with a private profile per case.
# The fixture never installs the app, creates shortcuts, or opens a session.
[CmdletBinding()]
param([string]$Compiler="$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe")
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$work=Join-Path $root ('build\installer-languages\'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $work
$setup=Get-Content -LiteralPath "$root\installer\3TView.iss" -Raw -Encoding UTF8
if($setup -notmatch '(?m)^ShowLanguageDialog=no\s*$' -or
   !$setup.Contains('#include "LanguagePicker.iss"') -or
   !$setup.Contains('#include "InstallerLanguages.iss"') -or
   !$setup.Contains("InitializeViewerLanguage(ExpandConstant('{localappdata}'))")){
    throw 'Review language selection in the installer.'
}
$languages=Get-Content -LiteralPath "$root\installer\InstallerLanguages.iss" -Raw -Encoding UTF8
$source=Get-Content -LiteralPath "$root\desktop\ThreeTView.Desktop\UiLanguage.cs" -Raw -Encoding UTF8
$codes=[regex]::Match($source,'Codes\s*=\s*\[([^\]]+)\]').Groups[1].Value.Replace('"','').Split(',')
$names=[regex]::Matches($languages,'(?m)^Name: "(\w+)";')
if($codes.Count -ne 6 -or $names.Count -ne $codes.Count){throw 'Different app and setup languages.'}
@"
[Setup]
AppName=3TViewer language test
AppVersion=1
SourceDir=$root\installer
DefaultDirName=$work\unused
OutputDir=$work
OutputBaseFilename=fixture
PrivilegesRequired=lowest
UsePreviousAppDir=no
UsePreviousLanguage=no
ShowLanguageDialog=no
Uninstallable=no
CloseApplications=no
RestartApplications=no
#include "$root\installer\InstallerLanguages.iss"
#include "$root\installer\LanguagePicker.iss"
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
[Code]
procedure CurStepChanged(CurStep: TSetupStep);
var
  Lines: TArrayOfString;
begin
  if CurStep <> ssPostInstall then Exit;
  InitializeViewerLanguage(ExpandConstant('{app}'));
  SetArrayLength(Lines, 10);
  Lines[0] := ActiveLanguage;
  Lines[1] := SetupMessage(msgSetupAppTitle);
  Lines[2] := CustomMessage('LaunchProgram');
  Lines[3] := CustomMessage('ViewerCompatibility');
  Lines[4] := CustomMessage('ViewerDotNetRequired');
  Lines[5] := CustomMessage('ViewerWindowsRequired');
  Lines[6] := CustomMessage('ViewerDataFolder');
  Lines[7] := CustomMessage('ViewerRemoveData');
  Lines[8] := CustomMessage('ViewerKeepData');
  Lines[9] := CustomMessage('ViewerInstallInfo');
  if not SaveStringsToUTF8File(ExpandConstant('{app}\messages.txt'), Lines, False) then
    RaiseException('Cannot record setup messages');
end;
"@ | Set-Content -LiteralPath "$work\fixture.iss" -Encoding UTF8
& $Compiler /Q "$work\fixture.iss"
if($LASTEXITCODE){throw 'Language fixture compilation failed.'}
function Invoke-LanguageCase([string]$Name,[string]$Folder){
    $proc=Start-Process -FilePath "$work\fixture.exe" -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
        '/VERYSILENT','/NORESTART','/SUPPRESSMSGBOXES',"/LANG=$Name",('/DIR="'+$Folder+'"'))
    if($proc.ExitCode){throw "Fixture failed for $Name"}
}
$results=@()
for($i=0;$i -lt $names.Count;$i++){
    $name=$names[$i].Groups[1].Value
    $dest=Join-Path $work $name
    Invoke-LanguageCase $name $dest
    $lines=@(Get-Content -LiteralPath "$dest\messages.txt" -Encoding UTF8)
    $code=Get-Content -LiteralPath "$dest\3TView\language.txt" -Raw -Encoding UTF8
    if($code -cne $codes[$i].Trim() -or $lines[0] -cne $name -or $lines.Count -ne 10 -or
       @($lines | Where-Object { !$_ -or $_.Contains([char]0xfffd) }).Count){throw "Language mismatch for $name"}
    $results+=, $lines
    Write-Host "$name -> $code ($($lines[1]))"
}
foreach($index in 1..9){
    $distinct=@($results | ForEach-Object { $_[$index] } | Sort-Object -Unique)
    if($distinct.Count -ne $names.Count){throw "Check translation #$index for fallback text"}
}
$existing=Join-Path $work 'upgrade'
$null=New-Item -ItemType Directory -Path "$existing\NovaRemote"
Set-Content -LiteralPath "$existing\NovaRemote\service-profile.json" -Value '{}' -Encoding ASCII
Invoke-LanguageCase 'japanese' $existing
Invoke-LanguageCase 'english' $existing
if((Get-Content "$existing\NovaRemote\language.txt" -Raw) -cne 'ja' -or (Test-Path "$existing\3TView")){throw 'Legacy preference lost'}
$null=New-Item -ItemType Directory -Path "$existing\3TView"
Set-Content -LiteralPath "$existing\3TView\service-profile.json" -Value '{}' -Encoding ASCII
Invoke-LanguageCase 'chinesetraditional' $existing
Invoke-LanguageCase 'korean' $existing
if((Get-Content "$existing\3TView\language.txt" -Raw) -cne 'zh-Hant' -or
   (Get-Content "$existing\NovaRemote\language.txt" -Raw) -cne 'ja'){throw 'Preference changed on upgrade'}

# Exercise the interactive handlers in a hidden, payload-free fixture.
# Keep all preferences inside the disposable test tree.
$picker=Get-Content -LiteralPath "$root\installer\LanguagePicker.iss" -Raw -Encoding UTF8
$picker=$picker.Replace('WizardSilent','False').Replace('procedure CurPageChanged(', 'procedure PickerPageChanged(')
$picker=$picker.Replace("ViewerPreference(ExpandConstant('{localappdata}'))","ViewerPreference(ExpandConstant('{param:DIR|}'))")
$definitions=$languages.Replace('WizardSilent','False')
@"
[Setup]
AppName=3TViewer flag test
AppVersion=1
SourceDir=$root\installer
DefaultDirName=$work\unused
OutputDir=$work
OutputBaseFilename=flags
PrivilegesRequired=lowest
UsePreviousAppDir=no
UsePreviousLanguage=no
UsePreviousTasks=no
ShowLanguageDialog=no
Uninstallable=no
CloseApplications=no
RestartApplications=no
DisableDirPage=yes
DisableProgramGroupPage=yes
DisableWelcomePage=yes
WizardStyle=modern
$definitions
$picker
[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; Flags: unchecked
[Code]
procedure CurPageChanged(CurPageID: Integer);
var
  I, N: Integer;
  B: TBitmapButton;
  Cancel, Confirm: Boolean;
begin
  PickerPageChanged(CurPageID);
  N := StrToInt(ExpandConstant('{param:Flag|0}'));
  if CurPageID = wpSelectTasks then begin
    if ViewerSelectedCode <> 'ja' then RaiseException('Saved selection missing');
    if FlagMenu.Visible or ClickAway.Visible or (FlagButton.Caption <> Choices[5].Title) or
       (FlagButton.Left+FlagButton.Width >= WizardForm.TasksList.Left) or
       (FlagMenu.Top <= FlagButton.Top+FlagButton.Height) or
       (FlagMenu.Top+FlagMenu.Height > WizardForm.SelectTasksPage.ClientHeight) or
       (FlagMenu.Left <> FlagButton.Left) or
       (FlagMenu.Left+FlagMenu.Width > WizardForm.SelectTasksPage.ClientWidth) then
      RaiseException('Invalid language dropdown layout');
    ToggleFlags(FlagButton);
    ToggleFlags(FlagButton);
    if FlagMenu.Visible or ClickAway.Visible then RaiseException('Second click did not close list');
    ToggleFlags(FlagButton);
    Cancel := True;
    Confirm := True;
    CancelButtonClick(wpSelectTasks, Cancel, Confirm);
    if Cancel or Confirm or FlagMenu.Visible or ClickAway.Visible then RaiseException('Cancel should close list first');
    ToggleFlags(FlagButton);
    CloseFlags(ClickAway);
    if FlagMenu.Visible or ClickAway.Visible or ViewerLanguageChosen then RaiseException('Unexpected language change');
    for I := 0 to LanguageCount-1 do begin
      ToggleFlags(FlagButton);
      if not FlagMenu.Visible or not ClickAway.Visible then RaiseException('Menu did not open');
      B := Choices[I].Tile;
      if (B.Left < 0) or (B.Left+B.Width > FlagMenu.ClientWidth) or
         (B.Top < 0) or (B.Top+B.Height >= FlagMenu.ClientHeight) or
         (B.Bitmap.Width <> B.Width) or (B.Bitmap.Height <> B.Height) then
        RaiseException('Flag layout error');
      if I > 0 then
        if Choices[I-1].Tile.Top + Choices[I-1].Tile.Height >= B.Top then RaiseException('Rows overlap');
      SetHotChoice(I);
      if HotChoice <> I then RaiseException('Hover failed');
      ChooseFlag(B);
      if FlagMenu.Visible or ClickAway.Visible or (HotChoice <> -1) or (HoverTimer <> 0) or
         (FlagButton.Caption <> Choices[I].Title) or
         (WizardForm.TasksList.ItemCaption[0] <> Choices[I].Shortcut) or
         (WizardForm.NextButton.Caption <> Choices[I].ForwardText) or
         (ViewerSelectedCode <> Choices[I].Code) then RaiseException('Flag click failed');
    end;
    ToggleFlags(FlagButton);
    ChooseFlag(Choices[N].Tile);
    ToggleFlags(FlagButton);
    PickerPageChanged(wpSelectTasks);
    if FlagMenu.Visible or ClickAway.Visible then RaiseException('Menu should start closed');
    if WizardIsTaskSelected('desktopicon') <> (N mod 2 = 0) then
      RaiseException('Shortcut selection changed');
  end;
  if CurPageID = wpReady then begin
    if (WizardForm.NextButton.Caption <> Choices[N].InstallText) or
       (Pos(Choices[N].Title, WizardForm.ReadyMemo.Lines.Text) = 0) then
      RaiseException('Wrong confirmation');
  end;
  if CurPageID = wpFinished then begin
    if WizardForm.NextButton.Caption <> Choices[N].FinishText then RaiseException('Wrong finish button');
    SaveStringToFile(ExpandConstant('{app}\finished.txt'), AnsiString(ViewerSelectedCode), False);
  end;
end;
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if CurStep = ssPostInstall then InitializeViewerLanguage(ExpandConstant('{app}'));
end;
"@ | Set-Content -LiteralPath "$work\flags.iss" -Encoding UTF8
& $Compiler /Q "$work\flags.iss"
if($LASTEXITCODE){throw 'Flag fixture compilation failed.'}
for($i=0;$i -lt $codes.Count;$i++){
    $dest=Join-Path $work "flag-$i"
    $null=New-Item -ItemType Directory -Path "$dest\3TView"
    Set-Content -LiteralPath "$dest\3TView\language.txt" -Encoding ASCII -Value 'ja'
    $arguments=@('/VERYSILENT','/NORESTART','/SUPPRESSMSGBOXES',"/Flag=$i",('/DIR="'+$dest+'"'),('/LOG="'+$dest+'\picker.log"'))
    if($i % 2 -eq 0){$arguments+='/TASKS=desktopicon'}
    $proc=Start-Process -FilePath "$work\flags.exe" -WindowStyle Hidden -Wait -PassThru -ArgumentList $arguments
    if($proc.ExitCode -or (Get-Content "$dest\finished.txt" -Raw) -cne $codes[$i].Trim() -or
       (Get-Content "$dest\3TView\language.txt" -Raw) -cne $codes[$i].Trim()){throw "Flag selection failed in $dest"}
}
Write-Host 'FLAGS_OK dropdown, 6 languages, both shortcut states'
Write-Host "SETUP_LANGUAGES_OK $work"
