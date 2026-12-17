param([Parameter(Mandatory)][string]$OutputDirectory,[string]$ServiceProfile,[switch]$Diagnostic)
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
if(Test-Path -LiteralPath $OutputDirectory){throw 'Publish into a fresh directory; preserve prior packages'}
if(!(Test-Path build/network/bin/Release/3TViewer.Network.exe)){throw 'Native engine must be built before publishing'}
$publicProfile=$null
if($ServiceProfile){
    $p=Get-Content -LiteralPath $ServiceProfile -Raw|ConvertFrom-Json
    if(@($p.PSObject.Properties.Name|Where-Object {$_ -notin @('url','certificateSha256','trustedRootFile','development')}).Count){throw 'Service profile must contain public endpoint/trust settings only, no credentials'}
    $uri=[Uri]$p.url
    if($uri.Scheme -ne 'wss' -or $uri.UserInfo -or $uri.Query -or $uri.Fragment -or $uri.AbsolutePath -ne '/ws' -or $p.certificateSha256 -notmatch '^[A-Fa-f0-9]{64}$'){throw 'Invalid publisher service profile'}
    if(!$Diagnostic -and ($p.development -or $p.trustedRootFile -or $uri.IsLoopback)){throw 'Product package requires normal public TLS plus verified pin; no development CA'}
    if($p.trustedRootFile){throw 'Do not package machine-specific CA paths; diagnostic users configure file-scoped trust locally'}
    $publicProfile=@{url=$p.url;certificateSha256=$p.certificateSha256;development=[bool]$p.development}
}elseif(!$Diagnostic){throw 'A verified publisher service profile is required; use Diagnostic only for unconfigured preview'}
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source}
$target=[IO.Path]::GetFullPath($OutputDirectory)
& $dotnet publish desktop/ThreeTView.Desktop -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false --nologo -o $target
if($LASTEXITCODE -ne 0){throw 'Self-contained publish failed'}
if($publicProfile){$publicProfile|ConvertTo-Json|Set-Content (Join-Path $target 'service-profile.json') -Encoding UTF8}
if($Diagnostic){'Unsigned desktop preview. Public service, physical network/hardware qualification and commercial release gates remain incomplete.'|Set-Content (Join-Path $target 'PREVIEW-NOT-FOR-COMMERCIAL-RELEASE.txt')}
@{source=(git rev-parse HEAD);sourceDirty=(@(git status --porcelain).Count -gt 0);diagnostic=[bool]$Diagnostic;nativeSha256=(Get-FileHash (Join-Path $target 'engine/3TViewer.Network.exe')).Hash;applicationSha256=(Get-FileHash (Join-Path $target '3TViewer.dll')).Hash;utc=[DateTime]::UtcNow.ToString('o')}|ConvertTo-Json|Set-Content (Join-Path $target 'build-manifest.json') -Encoding UTF8
Write-Host 'Self-contained folder ready. No SDK required on client. Signing/installer/public-service qualification is separate; no system configuration was changed.'
