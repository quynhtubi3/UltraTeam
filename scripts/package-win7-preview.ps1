# Called from build-win7-check.ps1 with an isolated, tested net48 stage.
[CmdletBinding()]
param(
    [switch]$Win7Only,
    [Parameter(Mandatory)][string]$ModernRelease,
    [Parameter(Mandatory)][string]$Stage,
    [Parameter(Mandatory)][string]$Dest,
    [Parameter(Mandatory)][string]$Compiler,
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Engine
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$modern=Get-Content -LiteralPath "$ModernRelease\release-manifest.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if (!$modern.payload -or !$modern.payloadX86 -or $modern.product -ne '3TViewer' -or $modern.fileVersion -ne $Version -or !$modern.publicServiceConfigured) {
    throw 'Expected matching x86 and x64 public builds.'
}

function Confirm-ViewerStage([string]$Folder,$Payload) {
    $files=@(Get-ChildItem -LiteralPath $Folder -File -Recurse -Force)
    if($files.Count -ne $Payload.Count){ throw "Unexpected file count in $Folder" }
    foreach($file in $Payload){
        $path=[IO.Path]::GetFullPath((Join-Path $Folder $file.path))
        if(!$path.StartsWith($Folder+'\',[StringComparison]::OrdinalIgnoreCase) -or
            (Get-FileHash -LiteralPath $path).Hash -ne $file.sha256){ throw "Payload mismatch for $($file.path)" }
    }
}
$modern64="$ModernRelease\portable"
$modern32="$ModernRelease\win-x86"
Confirm-ViewerStage $modern64 $modern.payload
Confirm-ViewerStage $modern32 $modern.payloadX86
foreach($subdir in 'Assets','licenses'){ $null=New-Item -ItemType Directory -Path "$Stage\$subdir" }
foreach($item in $modern.payloadX86){
    if($item.path -match '^(licenses/[^/]+\.txt|Assets/3TView-[0-9.]+\.ico|service-profile\.json|THIRD_PARTY_NOTICES\.md|ChatDevices\.dll)$'){
        Copy-Item -LiteralPath "$modern32\$($item.path)" -Destination "$Stage\$($item.path)"
    }
}
if((Get-FileHash -LiteralPath $Engine).Hash -ne (Get-FileHash -LiteralPath "$Stage\engine\3TViewer.Network.exe").Hash){
    throw 'Worker changed after startup check.'
}
foreach($file in 'ChatDevices.dll','service-profile.json',"Assets\3TView-$Version.ico",'engine\3TViewer.Network.exe','3TViewer.exe.config'){
    if(!(Test-Path -LiteralPath "$Stage\$file" -PathType Leaf)){throw "Missing $file"}
}
$profile7=Get-Content -LiteralPath "$Stage\service-profile.json" -Raw -Encoding UTF8 | ConvertFrom-Json
$tested=Get-Content -LiteralPath "$root\desktop\ThreeTView.Desktop\server166.production.json" -Raw -Encoding UTF8 | ConvertFrom-Json
if(($profile7.PSObject.Properties.Name -join ',') -ne ($tested.PSObject.Properties.Name -join ',') -or
    ($profile7 | ConvertTo-Json -Compress) -cne ($tested | ConvertTo-Json -Compress) -or
    $profile7.development -ne $false -or $profile7.environment -ne 'production'){
    throw 'Service profile differs from the tested public configuration.'
}
$info=Get-Content -LiteralPath "$modern32\version.json" -Raw | ConvertFrom-Json
$info.runtimeIdentifier='win7-x86'
$info.builtUtc=[DateTime]::UtcNow.ToString('o')
$info.signed=$false
$info | Add-Member -NotePropertyName compatibilityPreview -NotePropertyValue $true
$info | ConvertTo-Json | Set-Content -LiteralPath "$Stage\version.json" -Encoding UTF8
$payload=@(foreach($file in Get-ChildItem -LiteralPath $Stage -Recurse -File){
    [ordered]@{path=$file.FullName.Substring($Stage.Length+1).Replace('\','/');bytes=$file.Length;sha256=(Get-FileHash -LiteralPath $file.FullName).Hash}
})
[string[]]$defines = if ($Win7Only) { '/DWin7Only' } else { "/DStageDir=$modern64", "/DStageDirX86=$modern32" }
& $Compiler /Q @defines "/DStageDirWin7=$Stage" "/DOutputDir=$Dest" "/DAppVersion=$($info.applicationVersion)" "/DFileVersion=$Version" "$root\installer\3TView.iss"
if($LASTEXITCODE){throw 'Failed to compile Windows setup.'}
$exe=Get-Item -LiteralPath "$Dest\3TViewer-Setup.exe"
$hash=(Get-FileHash -LiteralPath $exe.FullName).Hash
$manifest = [ordered]@{
    product='3TViewer';applicationVersion=$info.applicationVersion;fileVersion=$Version
    compatibilityPreview=$true;signed=$false;sha256=$hash;bytes=$exe.Length
    payloadWin7=$payload
}
if (!$Win7Only) {
    $manifest.payloadX86=$modern.payloadX86
    $manifest.payload=$modern.payload
}
$manifest | ConvertTo-Json -Depth 6 | Set-Content -LiteralPath "$Dest\preview-manifest.json" -Encoding UTF8
Write-Host "SETUP=$($exe.FullName)"
Write-Host "SHA256=$hash"
