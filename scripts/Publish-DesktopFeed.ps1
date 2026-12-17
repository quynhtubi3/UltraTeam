# Run locally on the release workstation. No network or server writes.
[CmdletBinding()]
param([Parameter(Mandatory=$true)][string]$StageDirectory,[Parameter(Mandatory=$true)][string]$Installer,[Parameter(Mandatory=$true)][string]$OutputDirectory)
$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Security,System.IO.Compression,System.IO.Compression.FileSystem
$file=Get-Item -LiteralPath $Installer
if($file.VersionInfo.FileVersion.Trim() -notmatch '^1\.0\.0\.([1-9]\d{0,4})$'){throw 'Invalid version'}
$revision=[int]$Matches[1]
$name="3TViewer-Setup-preview$revision.exe"
if($file.Name -cne $name -or $revision -gt 65535 -or $file.VersionInfo.ProductName.Trim() -ne '3TViewer' -or $file.Length -gt 268435456){throw 'Unexpected installer'}
$key=Join-Path $env:LOCALAPPDATA '3TViewerPublisher\release-rsa.dpapi'
$rsa=New-Object System.Security.Cryptography.RSACryptoServiceProvider(3072)
$rsa.PersistKeyInCsp=$false
try {
    $rsa.ImportCspBlob([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($key),$null,'CurrentUser'))
    $source=Join-Path $PSScriptRoot '..\desktop\ThreeTView.Desktop\Services\DesktopUpdates.cs'
    $expected=[Convert]::ToBase64String($rsa.ExportParameters($false).Modulus)
    if(![IO.File]::ReadAllText($source).Contains('Modulus="'+$expected+'"')){throw 'Wrong publisher key'}
    $dir=[IO.Directory]::CreateDirectory($OutputDirectory).FullName
    $stage=(Get-Item -LiteralPath $StageDirectory).FullName
    foreach($part in @('3TViewer.exe','3TViewer.dll','engine\3TViewer.Network.exe')){
        if((Get-Item -LiteralPath (Join-Path $stage $part)).VersionInfo.FileVersion.Trim() -ne "1.0.0.$revision"){throw 'Stage mismatch'}
    }
    $metadata=Join-Path $stage 'version.json'
    if(Test-Path -LiteralPath $metadata -PathType Leaf){
        $info=Get-Content -LiteralPath $metadata -Raw | ConvertFrom-Json
        if($info.product -cne '3TViewer' -or $info.fileVersion -cne "1.0.0.$revision" -or $info.applicationVersion -cne "1.0.0-preview.$revision"){throw 'Stage metadata mismatch'}
    }
    foreach($item in Get-ChildItem -LiteralPath $stage -Recurse -Force){
        if($item.Attributes -band [IO.FileAttributes]::ReparsePoint){throw 'Linked payload'}
        if(!$item.PSIsContainer -and $item.FullName.Substring($stage.Length+1) -notmatch '^(?:[^\\]+\.(?:dll|md)|3TViewer\.(?:runtimeconfig|deps)\.json|(?:service-profile|version)\.json|(?:createdump|3TViewer)\.exe|engine\\3TViewer\.Network\.exe|licenses\\[^\\]+\.txt|Assets\\3TView-1\.0\.0\.\d+\.ico)$'){throw "Unexpected stage file: $($item.Name)"}
    }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip=Join-Path $dir "3TViewer-Update-preview$revision.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($stage,$zip)
    # Pre-140 updaters require all three old filenames, including the restart apphost.
    # Keep these aliases in the signed ZIP only. Never alter the installer stage.
    $archive=[IO.Compression.ZipFile]::Open($zip,[IO.Compression.ZipArchiveMode]::Update)
    try {
        foreach($entry in @('3TViewer.exe','3TViewer.dll','engine/3TViewer.Network.exe')){
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive,(Join-Path $stage $entry),$entry.Replace('3TViewer','3TView'))
        }
    } finally { $archive.Dispose() }
    $zipBody="3TViewer-win-x64-zip-v1|$revision|$((Get-Item $zip).Length)|$((Get-FileHash -LiteralPath $zip).Hash)"
    $sig=$rsa.SignData([Text.Encoding]::ASCII.GetBytes($zipBody),'SHA256')
    [IO.File]::WriteAllText((Join-Path $dir 'zip.txt'),"$zipBody|$([Convert]::ToBase64String($sig))",[Text.Encoding]::ASCII)
    $target=Join-Path $dir $name
    [IO.File]::Copy($file.FullName,$target,$false)
    $hash=(Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash
    $body="3TViewer-win-x64-preview-v1|$revision|$($file.Length)|$hash"
    $bytes=[Text.Encoding]::ASCII.GetBytes($body)
    $signature=$rsa.SignData($bytes,'SHA256')
    if(!$rsa.VerifyData($bytes,'SHA256',$signature)){throw 'Signing failed'}
    $manifest="$body|$([Convert]::ToBase64String($signature))"
    # An interactive release does not grant unattended installation to older clients.
    [IO.File]::WriteAllText((Join-Path $dir 'latest.txt'),$manifest,[Text.Encoding]::ASCII)
    [IO.File]::Copy((Join-Path $PSScriptRoot '../deploy/windows/Publish-ViewerUpdates.ps1'),(Join-Path $dir 'Publish-ViewerUpdates.ps1'),$false)
    Write-Host "Signed preview.$revision SHA256=$hash"
}finally{$rsa.Dispose()}
