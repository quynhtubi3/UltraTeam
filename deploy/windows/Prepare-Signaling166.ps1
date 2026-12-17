[CmdletBinding()]
param(
    [string]$SourcePfx='C:\3TView-Tools\ACME\certificates\3tview.ezsoft.vn.pfx',
    [ValidatePattern('^[A-Fa-f0-9]{64}$')]
    [string]$ExpectedSha256='EEAEC24D52AC712761CE13DD31A129C7EFF711C6CEEAFB108A1CB1D13D0ECF9A'
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version 2
# Operator-run preparation only. No service, listener, firewall, IIS or trust changes.
$base=[IO.Path]::GetFullPath($PSScriptRoot)
$binary=Join-Path $base 'app\ThreeTView.Signaling.exe'
$private=Join-Path $base 'private'
if(!(Test-Path -LiteralPath $binary -PathType Leaf)){throw 'Missing app payload. Stop; do not configure another directory.'}
if(Test-Path -LiteralPath $private){throw 'private already exists; no overwrite. Preserve it and stop for review.'}
if(!(Test-Path -LiteralPath $SourcePfx -PathType Leaf)){throw 'Source PFX not found.'}
if(!(@(Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop | Where-Object IPAddress -eq '123.30.158.166').Count)){throw 'Expected server IPv4 is not assigned locally.'}
$who=New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if(!$who.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)){throw 'Run preparation in an Administrator PowerShell.'}
if((Read-Host 'Prepare NEW protected signaling config only (no listener/firewall/IIS change)? Type PREPARE') -cne 'PREPARE'){throw 'Cancelled; nothing changed.'}
$oldPassword=Read-Host 'Current PFX password (local only; never send)' -AsSecureString
$newPassword=$null;$newSecure=$null;$rng=$null;$sha=$null
try {
    $pfx=Get-PfxData -FilePath $SourcePfx -Password $oldPassword -ErrorAction Stop
    if(@($pfx.EndEntityCertificates).Count -ne 1){throw 'Expected exactly one leaf certificate.'}
    $leaf=$pfx.EndEntityCertificates[0]
    $sha=[Security.Cryptography.SHA256]::Create()
    $pin=([BitConverter]::ToString($sha.ComputeHash($leaf.RawData))).Replace('-','')
    if($pin -cne $ExpectedSha256.ToUpperInvariant()){throw 'Public certificate SHA256 mismatch. Nothing configured.'}
    if($leaf.NotBefore.ToUniversalTime() -gt [DateTime]::UtcNow -or $leaf.NotAfter.ToUniversalTime() -le [DateTime]::UtcNow){throw 'Certificate is not currently valid.'}
    # Pin identifies the exact SAN-checked public certificate. Live chain/hostname
    # verification is still required from a separate client after startup.
    $acl=New-Object Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true,$false)
    foreach($sid in @([Security.Principal.WindowsIdentity]::GetCurrent().User,[Security.Principal.SecurityIdentifier]'S-1-5-18')) {
        $rule=New-Object Security.AccessControl.FileSystemAccessRule($sid,'FullControl','ContainerInherit,ObjectInherit','None','Allow')
        $acl.AddAccessRule($rule)
    }
    [IO.Directory]::CreateDirectory($private) | Out-Null
    ([IO.DirectoryInfo]$private).SetAccessControl($acl)
    $actual=Get-Acl -LiteralPath $private
    $allowed=@([Security.Principal.WindowsIdentity]::GetCurrent().User.Value,'S-1-5-18')
    if(!$actual.AreAccessRulesProtected){throw 'Protected ACL was not applied. Stop; private is incomplete.'}
    foreach($access in $actual.Access){if($access.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value -notin $allowed){throw 'Unexpected private directory ACL. Stop.'}}
    [IO.Directory]::CreateDirectory((Join-Path $private 'state')) | Out-Null
    $bytes=New-Object byte[] 48
    $rng=[Security.Cryptography.RandomNumberGenerator]::Create();$rng.GetBytes($bytes)
    $newPassword=[Convert]::ToBase64String($bytes);[Array]::Clear($bytes,0,$bytes.Length)
    $newSecure=ConvertTo-SecureString -String $newPassword -AsPlainText -Force
    $destinationPfx=Join-Path $private 'signaling.pfx'
    # Re-encrypt in memory without importing into any OS certificate store.
    # Original ACME PFX/vault stay untouched. AES256/SHA256 is retained.
    Export-PfxCertificate -PfxData $pfx -FilePath $destinationPfx -Password $newSecure -CryptoAlgorithmOption AES256_SHA256 -ChainOption PfxDataOnly -ErrorAction Stop | Out-Null
    $verified=Get-PfxData -FilePath $destinationPfx -Password $newSecure -ErrorAction Stop
    if(@($verified.EndEntityCertificates).Count -ne 1 -or
       ([BitConverter]::ToString($sha.ComputeHash($verified.EndEntityCertificates[0].RawData))).Replace('-','') -cne $pin){throw 'Re-encrypted PFX verification failed. Stop; private is incomplete.'}
    $config=[ordered]@{
        port=8443;certificateFile=$destinationPfx;certificatePassword=$newPassword
        devices=@();pendingSeconds=30;sessionSeconds=600
        listenAddress='123.30.158.166';allowPublicListener=$true
        enableDesktopEnrollment=$true;allowLegacyCredentials=$false;desktopPasswordSeconds=600
        stateDirectory=(Join-Path $private 'state');ice=$null;behindProxy=$false
    }
    [IO.File]::WriteAllText((Join-Path $private 'server.json'),($config | ConvertTo-Json -Depth 8),(New-Object Text.UTF8Encoding($false)))
    [IO.File]::WriteAllText((Join-Path $base 'endpoint-public.json'),([ordered]@{url='wss://3tview.ezsoft.vn:8443/ws';certificateSha256=$pin;development=$false} | ConvertTo-Json),(New-Object Text.UTF8Encoding($false)))
    Write-Host 'PREPARATION_OK. No listener/service/firewall/IIS/trust-store change.'
    Write-Host 'Private PFX has a fresh random password; never send private/server.json or private/signaling.pfx.'
    Write-Host ('Public certificate SHA256: '+$pin)
    Write-Host 'STOP here. Review TCP 8443 exposure and startup with the operator before launching.'
} finally {
    $oldPassword.Dispose()
    if($newSecure){$newSecure.Dispose()}
    if($rng){$rng.Dispose()}
    if($sha){$sha.Dispose()}
    $newPassword=$null;$pfx=$null;$verified=$null;$config=$null
}
