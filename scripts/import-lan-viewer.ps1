param([Parameter(Mandatory)][string]$Source,[Parameter(Mandatory)][string]$Destination,
      [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedRootSha256,
      [Parameter(Mandatory)][ValidatePattern('^[A-Fa-f0-9]{64}$')][string]$ExpectedServerPin)
$ErrorActionPreference='Stop'
# Verify public fingerprints obtained independently BEFORE trusting bundle data.
foreach($item in @(@('root.cer',$ExpectedRootSha256),@('server.cer',$ExpectedServerPin))){
    if((Get-FileHash -LiteralPath (Join-Path $Source $item[0]) -Algorithm SHA256).Hash -ne $item[1]){throw 'Certificate fingerprint mismatch'}
}
$config=Get-Content -LiteralPath (Join-Path $Source 'viewer.json') -Raw|ConvertFrom-Json
if($config.role -ne 'viewer' -or $config.certificateSha256 -ne $ExpectedServerPin -or ([Uri]$config.url).Scheme -ne 'wss'){throw 'Invalid viewer package'}
if(Test-Path -LiteralPath $Destination){throw 'Destination must not exist'}
$target=[IO.Path]::GetFullPath($Destination)
New-Item -ItemType Directory -Path $target|Out-Null
$identity=[Security.Principal.WindowsIdentity]::GetCurrent().Name
& icacls.exe $target /inheritance:r /grant:r ('{0}:(OI)(CI)F' -f $identity)|Out-Null
if($LASTEXITCODE -ne 0){throw 'Cannot restrict viewer directory ACL'}
# Allowlist, never Copy-Item -Recurse on a credential bundle.
foreach($name in 'root.cer','server.cer'){Copy-Item -LiteralPath (Join-Path $Source $name) -Destination (Join-Path $target $name)}
if((Get-FileHash (Join-Path $target 'root.cer') -Algorithm SHA256).Hash -ne $ExpectedRootSha256 -or (Get-FileHash (Join-Path $target 'server.cer') -Algorithm SHA256).Hash -ne $ExpectedServerPin){throw 'Certificate changed during transfer; do not use incomplete destination'}
$config.trustedRootFile=Join-Path $target 'root.cer'
$config|ConvertTo-Json -Depth 8|Set-Content -LiteralPath (Join-Path $target 'viewer.json') -Encoding UTF8
Write-Host 'Viewer package imported with restricted ACL. No private key, server/host credential or trust-store installation.'
