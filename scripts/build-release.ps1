param(
    [string]$Configuration='Release',
    [string]$ReleaseRoot,
    [string]$ServiceProfile,
    [switch]$SkipNativeBuild,
    [switch]$SkipTests,
    [switch]$SkipPortable,
    [switch]$SkipInstaller,
    [switch]$Universal,
    [switch]$AllowDirty
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
if(!$ReleaseRoot){$ReleaseRoot=Join-Path $root 'artifacts/release'}
Set-Location -LiteralPath $root
. (Join-Path $PSScriptRoot 'version-info.ps1')
$version=Get-NovaVersion -RepositoryRoot $root

function Fail([string]$Message) { throw $Message }
function Assert-NativeMachine([string]$Path,[string]$Rid){
    $expected=if($Rid -eq 'win-x86'){0x014c}else{0x8664}
    $reader=[IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try{
        if($reader.ReadUInt16() -ne 0x5a4d){Fail "Missing MZ header: $Path"}
        $reader.BaseStream.Position=0x3c
        $reader.BaseStream.Position=$reader.ReadUInt32()
        if($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne $expected){
            Fail "Expected a $Rid binary: $Path"
        }
    }finally{$reader.Dispose()}
}
function Hash([string]$Path) { (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant() }
function Resolve-Tool([string]$Local,[string]$Command){
    $path=Join-Path $root $Local
    if(Test-Path -LiteralPath $path){return (Resolve-Path -LiteralPath $path).Path}
    $resolved=Get-Command $Command -ErrorAction SilentlyContinue
    if($resolved){
        if($resolved.Path){return $resolved.Path}
        if($resolved.Source){return $resolved.Source}
        return $resolved.Definition
    }
    return $null
}
function Find-InnoCompiler {
    $candidates=@()
    if($env:INNO_SETUP_HOME){$candidates+=Join-Path $env:INNO_SETUP_HOME 'ISCC.exe'}
    foreach($base in @(${env:ProgramFiles}, ${env:ProgramFiles(x86)}, (Join-Path $env:LOCALAPPDATA 'Programs'))){
        if($base){$candidates+=Join-Path $base 'Inno Setup 6\ISCC.exe'}
    }
    foreach($key in @(
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1')){
        if(Test-Path $key){
            $location=(Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).InstallLocation
            if($location){$candidates+=Join-Path $location 'ISCC.exe'}
        }
    }
    $command=Get-Command iscc.exe -ErrorAction SilentlyContinue
    if($command){$candidates+=$command.Source}
    foreach($candidate in $candidates){
        if($candidate -and (Test-Path -LiteralPath $candidate)){return (Resolve-Path -LiteralPath $candidate).Path}
    }
    return $null
}
function Get-InnoVersion([string]$Path){
    $value=([Diagnostics.FileVersionInfo]::GetVersionInfo($Path)).FileVersion
    if($value -and $value -ne '0.0.0.0'){return $value.Trim()}
    foreach($key in @(
        'HKCU:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1',
        'HKLM:\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Inno Setup 6_is1')){
        if(Test-Path $key){
            $display=(Get-ItemProperty -Path $key -ErrorAction SilentlyContinue).DisplayVersion
            if($display){return $display.Trim()}
        }
    }
    return 'unknown'
}
function Assert-BinaryVersion([string]$Path,[string]$Label,[string]$ExpectedProduct=$version.ApplicationVersion){
    if(!(Test-Path -LiteralPath $Path)){Fail "$Label is missing: $Path"}
    $info=[Diagnostics.FileVersionInfo]::GetVersionInfo($Path)
    # Inno Setup pads fixed version fields with spaces; compare normalized text.
    $fileVersion=$info.FileVersion.Trim()
    $productVersion=$info.ProductVersion.Trim()
    if($fileVersion -ne $version.FileVersion){Fail "$Label file version '$fileVersion' does not match $($version.FileVersion)"}
    if($productVersion -ne $ExpectedProduct){Fail "$Label product version '$productVersion' does not match $ExpectedProduct"}
}
function Invoke-Suite([string]$Name,[string]$Executable,[string[]]$Arguments,[string]$LogPath){
    # Windows PowerShell turns native stderr into ErrorRecords. Retain the
    # complete failure output instead of terminating at xUnit's first [FAIL].
    # The native exit code and parsed summary below still fail the release.
    $savedPreference=$ErrorActionPreference
    try {
        $ErrorActionPreference='Continue'
        $text=(& $Executable @Arguments 2>&1 | Out-String)
        $exit=$LASTEXITCODE
    } finally { $ErrorActionPreference=$savedPreference }
    Set-Content -LiteralPath $LogPath -Value $text -Encoding UTF8
    if($exit -ne 0){Fail "$Name tests failed (exit $exit); see $LogPath"}
    if($Name -eq 'native'){
        $match=[regex]::Match($text,'(\d+)% tests passed, \d+ tests failed out of (\d+)')
        if($match.Success){return [int]$match.Groups[2].Value}
    }else{
        $match=[regex]::Match($text,'Passed!\s+-\s+Failed:\s+0,\s+Passed:\s+(\d+)')
        if($match.Success){return [int]$match.Groups[1].Value}
    }
    Fail "Could not read the $Name result count; see $LogPath"
}
function Get-EmbeddedEndpointStatus {
    $path=Join-Path $root 'desktop/ThreeTView.Desktop/embedded-endpoint.json'
    $status=[ordered]@{configured=$false;environment='';url='';pins=0}
    if(!(Test-Path -LiteralPath $path)){Fail 'embedded-endpoint.json is missing'}
    try{$value=Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json}catch{Fail "embedded-endpoint.json is not valid JSON: $($_.Exception.Message)"}
    $hasUrl=![string]::IsNullOrEmpty($value.url)
    $hasKey=![string]::IsNullOrEmpty($value.signingPublicKey)
    $pinCount=if($value.pins){@($value.pins).Count}else{0}
    if(!$hasUrl -and !$hasKey -and $pinCount -eq 0){return $status}
    if(!$hasUrl -or !$hasKey -or $pinCount -lt 1){Fail 'embedded-endpoint.json is partially configured; use scripts/prepare-release-endpoint.ps1'}
    if($value.environment -notin @('staging','production')){Fail 'embedded-endpoint.json environment must be staging or production'}
    $uri=$null
    if(![Uri]::TryCreate([string]$value.url,[UriKind]::Absolute,[ref]$uri)){Fail 'embedded-endpoint.json url is not absolute'}
    if($uri.Scheme -ne 'wss' -or $uri.UserInfo -ne '' -or $uri.Query -ne '' -or $uri.Fragment -ne '' -or $uri.AbsolutePath -ne '/ws' -or $uri.IsLoopback -or [string]::IsNullOrEmpty($uri.Host)){Fail 'embedded-endpoint.json url must be a wss://host/ws URL without query, fragment, credentials or loopback'}
    if($pinCount -gt 4){Fail 'embedded-endpoint.json has more than 4 pins'}
    foreach($pin in @($value.pins)){if($pin -notmatch '^[0-9a-fA-F]{64}$'){Fail 'embedded-endpoint.json pins must be 64 hex characters'}}
    if((@($value.pins) | Select-Object -Unique).Count -ne $pinCount){Fail 'embedded-endpoint.json has duplicate pins'}
    try{$keyBytes=[Convert]::FromBase64String($value.signingPublicKey)}catch{Fail 'embedded-endpoint.json signingPublicKey is not base64'}
    if($keyBytes.Length -ne 91){Fail 'embedded-endpoint.json signingPublicKey must be a P-256 SubjectPublicKeyInfo (91 bytes)'}
    $status.configured=$true;$status.environment=$value.environment;$status.url=$value.url;$status.pins=$pinCount
    return $status
}

if($version.ApplicationVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$'){Fail "Invalid application version: $($version.ApplicationVersion)"}
if($version.FileVersion -notmatch '^[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+$'){Fail "Invalid file version: $($version.FileVersion)"}
if($version.GitCommit -eq 'unknown'){Fail 'Cannot resolve the Git commit; release metadata must not be guessed'}
if($version.ReleaseChannel -notin @('Preview','Stable')){Fail "Unknown release channel: $($version.ReleaseChannel)"}

$dotnet=Resolve-Tool '.tools/dotnet10/dotnet.exe' 'dotnet.exe'
$cmake=Resolve-Tool '.tools/cmake/cmake/data/bin/cmake.exe' 'cmake.exe'
$git=Resolve-Tool '.tools/git/cmd/git.exe' 'git.exe'
if(!$dotnet){Fail 'The .NET SDK was not found. Install .NET 10 SDK or run scripts/build-network.ps1 -FetchDependencies first.'}
if(!$cmake){Fail 'CMake 3.24+ was not found.'}
if(!$git){Fail 'Git was not found; the release commit cannot be resolved.'}
$dirty=@(& $git -C $root status --porcelain)
if($dirty.Count -gt 0 -and !$AllowDirty){Fail 'Working tree is dirty. Commit or stash changes before building a release, or pass -AllowDirty for a local dry run.'}
$endpoint=Get-EmbeddedEndpointStatus
$defaultProfile=$null
if($ServiceProfile){
    # Public routing information only, never a copy of the user's local store.
    $profilePath=(Resolve-Path -LiteralPath $ServiceProfile -ErrorAction Stop).Path
    if((Get-Item -LiteralPath $profilePath).Length -gt 16384){Fail 'Service profile exceeds the public configuration size limit'}
    $defaultProfile=Get-Content -LiteralPath $profilePath -Raw -Encoding UTF8 | ConvertFrom-Json
    foreach($property in $defaultProfile.PSObject.Properties.Name){
        if($property -notin @('url','certificateSha256','development','environment')){Fail 'Default service profile accepts public URL/pin/environment only; credentials and custom roots are forbidden'}
    }
    $publicUri=$null
    if(!$defaultProfile -or ![Uri]::TryCreate([string]$defaultProfile.url,[UriKind]::Absolute,[ref]$publicUri) -or
        $publicUri.Scheme -ne 'wss' -or $publicUri.IsLoopback -or $publicUri.HostNameType -ne [UriHostNameType]::Dns -or
        $publicUri.UserInfo -ne '' -or $publicUri.Query -ne '' -or $publicUri.Fragment -ne '' -or $publicUri.AbsolutePath -ne '/ws' -or
        $defaultProfile.certificateSha256 -notmatch '^[0-9a-fA-F]{64}$' -or $defaultProfile.development -isnot [bool] -or
        $defaultProfile.development -or $defaultProfile.environment -notin @('production','staging')){Fail 'Invalid public service profile; normal public TLS and a verified SHA256 pin are required'}
    $endpoint.configured=$true;$endpoint.environment=$defaultProfile.environment;$endpoint.url=$defaultProfile.url;$endpoint.pins=1
}
$iscc=$null
if(!$SkipInstaller){
    $iscc=Find-InnoCompiler
    if(!$iscc){
        Write-Host ''
        Write-Host 'Inno Setup 6 compiler (ISCC.exe) is required to build 3TViewer-Setup.exe.' -ForegroundColor Yellow
        Write-Host 'Install it yourself, then rerun this script:'
        Write-Host '  winget install --id JRSoftware.InnoSetup -e'
        Write-Host '  or download from https://jrsoftware.org/isdl.php (Inno Setup 6.3 or newer).'
        Write-Host 'No tool was installed and no system setting was changed by this script.'
        Write-Host ''
        exit 2
    }
}

$dotnetVersion=(& $dotnet --version | Select-Object -First 1)
$cmakeVersion=(& $cmake --version | Select-Object -First 1)
$innoVersion=if($iscc){Get-InnoVersion $iscc}else{'not used'}
$builtUtc=[DateTime]::UtcNow.ToString('o')
$releaseDir=Join-Path $ReleaseRoot ("3TViewer-"+$version.ApplicationVersion)
if($Universal){$releaseDir+='-universal'}
$releaseRootFull=[IO.Path]::GetFullPath($ReleaseRoot)
$releaseDirFull=[IO.Path]::GetFullPath($releaseDir)
if(!$releaseDirFull.StartsWith($releaseRootFull,[StringComparison]::OrdinalIgnoreCase) -or (Split-Path -Leaf $releaseDirFull) -notlike '3TViewer-*'){
    Fail "Refusing to clean unexpected release path: $releaseDirFull"
}
if(Test-Path -LiteralPath $releaseDirFull){Remove-Item -LiteralPath $releaseDirFull -Recurse -Force}
New-Item -ItemType Directory -Path $releaseDirFull | Out-Null
$stage=Join-Path $releaseDirFull 'portable'
New-Item -ItemType Directory -Path $stage | Out-Null

Write-Host "3TViewer $($version.ApplicationVersion) ($($version.ReleaseChannel)), commit $($version.GitShortCommit)"
if(!$SkipNativeBuild){
    Write-Host 'Building native engine...'
    & (Join-Path $PSScriptRoot 'build-network.ps1')
    if($LASTEXITCODE -ne 0){Fail 'Native build failed'}
    if($Universal){
        & (Join-Path $PSScriptRoot 'build-network.ps1') -X86 -Test:(!$SkipTests)
        if($LASTEXITCODE -ne 0){Fail 'x86 native build failed'}
    }
}
if(!(Test-Path -LiteralPath (Join-Path $root 'build/network/bin/Release/3TViewer.Network.exe'))){Fail 'Build the native engine before packaging'}

$serverCount=$null;$desktopCount=$null;$nativeCount=$null
if(!$SkipTests){
    Write-Host 'Running regression suites...'
    $serverCount=Invoke-Suite 'server' $dotnet @('test','server/ThreeTView.Signaling.Tests','-c',$Configuration,'--nologo') (Join-Path $releaseDirFull 'tests-server.log')
    $desktopCount=Invoke-Suite 'desktop' $dotnet @('test','desktop/ThreeTView.Desktop.Tests','-c',$Configuration,'--nologo') (Join-Path $releaseDirFull 'tests-desktop.log')
    $ctest=Join-Path (Split-Path -Parent $cmake) 'ctest.exe'
    if(!(Test-Path -LiteralPath $ctest)){Fail 'ctest.exe was not found next to cmake.exe'}
    $nativeCount=Invoke-Suite 'native' $ctest @('--test-dir','build/network','-C',$Configuration,'--output-on-failure') (Join-Path $releaseDirFull 'tests-native.log')
    Write-Host "Tests: server $serverCount, desktop $desktopCount, native $nativeCount"
}

function Publish-DesktopPayload([string]$stage, [string]$rid){
    Write-Host "Publishing self-contained desktop package $rid..."
    & $dotnet publish 'desktop/ThreeTView.Desktop' -c $Configuration -r $rid --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -p:SatelliteResourceLanguages=en "-p:ThreeTViewGitCommit=$($version.GitCommit)" --nologo -o $stage | Out-Host
    if($LASTEXITCODE -ne 0){Fail 'Desktop publish failed'}
    if($defaultProfile){
        # LocalStore's existing explicit profile keeps precedence on an upgrade.
        $defaultProfile | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $stage 'service-profile.json') -Encoding UTF8
    }
    Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object {$_.Extension -eq '.pdb'} | Remove-Item -Force
    # Defensive: some reference packs copy cultures even when the SDK property is set.
    $satellites=@(Get-ChildItem -LiteralPath $stage -Directory | Where-Object {$_.Name -match '^[a-z]{2}(-[A-Za-z]+)?$' -and $_.Name -ne 'en'})
    if($satellites.Count -gt 0){
        $saved=($satellites | ForEach-Object {(Get-ChildItem -LiteralPath $_.FullName -Recurse -File | Measure-Object Length -Sum).Sum} | Measure-Object -Sum).Sum
        $satellites | Remove-Item -Recurse -Force
        Write-Host ("Pruned {0} unused culture directories ({1:N1} MB)" -f $satellites.Count,($saved/1MB))
    }
    $app=Join-Path $stage '3TViewer.exe'
    $engine=Join-Path $stage 'engine/3TViewer.Network.exe'
    $runtime=(Get-Content -LiteralPath (Join-Path $stage '3TViewer.runtimeconfig.json') -Raw | ConvertFrom-Json).runtimeOptions
    if($runtime.tfm -ne 'netcoreapp3.1' -or $runtime.includedFrameworks.Count -ne 2 -or
       @($runtime.includedFrameworks | Where-Object { $_.version -ne '3.1.32' }).Count -ne 0){
        Fail 'Expected a self-contained .NET Core 3.1.32 client'
    }
    Assert-BinaryVersion $app '3TViewer.exe'
    Assert-BinaryVersion $engine '3TViewer.Network.exe'
    foreach($binary in @('3TViewer.exe','engine/3TViewer.Network.exe','ChatDevices.dll','coreclr.dll','hostfxr.dll','wpfgfx_cor3.dll')){
        Assert-NativeMachine (Join-Path $stage $binary) $rid
    }

    $forbidden=@(Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object {
        $_.Name -match '\.(pfx|p12|pem|key|snk)$' -or $_.Name -match '^(server\.json|secrets?\.json|\.env.*)$'
    })
    if($forbidden.Count -gt 0){Fail ('Sensitive file names in the package: '+($forbidden.FullName -join ', '))}
    $markers=@('-----BEGIN [A-Z ]*PRIVATE KEY-----','"turnSecret"\s*:','"signingPrivateKey"\s*:')
    foreach($file in Get-ChildItem -LiteralPath $stage -Recurse -File | Where-Object {$_.Length -lt 1048576 -and $_.Extension -match '^\.(json|txt|config|xml|md|ini)$'}){
        foreach($marker in $markers){
            if(Select-String -LiteralPath $file.FullName -Pattern $marker -Quiet -ErrorAction SilentlyContinue){
                Fail "Possible secret material in $($file.FullName)"
            }
        }
    }

}

$versionDocument=[ordered]@{
    product=$version.ProductName
    applicationVersion=$version.ApplicationVersion
    assemblyVersion=$version.AssemblyVersion
    fileVersion=$version.FileVersion
    releaseChannel=$version.ReleaseChannel
    gitCommit=$version.GitCommit
    gitShortCommit=$version.GitShortCommit
    signed=$false
    publicServiceConfigured=$endpoint.configured
    endpointEnvironment=$endpoint.environment
    builtUtc=$builtUtc
}
function Get-DesktopPayload([string]$stage, [string]$rid){
    Publish-DesktopPayload $stage $rid
    $info=$versionDocument + @{runtimeIdentifier=$rid}
    ($info | ConvertTo-Json) | Set-Content -LiteralPath (Join-Path $stage 'version.json') -Encoding UTF8
    Get-ChildItem -LiteralPath $stage -Recurse -File | Sort-Object FullName | ForEach-Object {
        [ordered]@{
            path=($_.FullName.Substring($stage.Length+1) -replace '\\','/')
            bytes=$_.Length
            sha256=Hash $_.FullName
        }
    }
}
$payload=@(Get-DesktopPayload $stage 'win-x64')
$extraDefines=@()
if($Universal){
    $stageX86=Join-Path $releaseDirFull 'win-x86'
    $payloadX86=@(Get-DesktopPayload $stageX86 'win-x86')
    $extraDefines+="/DStageDirX86=$stageX86"
}
$portable=$null
if(!$SkipPortable){
    Write-Host 'Compressing portable package...'
    $portable=Join-Path $releaseDirFull ("3TViewer-Portable-"+$version.ApplicationVersion+".zip")
    Compress-Archive -Path (Join-Path $stage '*') -DestinationPath $portable -CompressionLevel Optimal -Force
}

$installer=$null;$signed=$false
if(!$SkipInstaller){
    Write-Host "Compiling installer with $iscc..."
    & $iscc @extraDefines "/DStageDir=$stage" "/DAppVersion=$($version.ApplicationVersion)" "/DFileVersion=$($version.FileVersion)" "/DProductName=$($version.ProductName)" "/DPublisher=$($version.Publisher)" "/DCopyright=$($version.Copyright)" "/DOutputDir=$releaseDirFull" (Join-Path $root 'installer/3TView.iss')
    if($LASTEXITCODE -ne 0){Fail 'Inno Setup compilation failed'}
    $installer=Join-Path $releaseDirFull '3TViewer-Setup.exe'
    # Inno Setup requires numeric VersionInfoProductVersion, so the installer's
    # binary metadata carries FileVersion while AppVersion keeps the preview label.
    Assert-BinaryVersion $installer '3TViewer-Setup.exe' $version.FileVersion
    $signature=Get-AuthenticodeSignature -LiteralPath $installer
    $signed=($signature.Status -eq 'Valid')
}

$artifacts=[ordered]@{}
if($installer){$artifacts.installer=[ordered]@{name=(Split-Path -Leaf $installer);bytes=(Get-Item -LiteralPath $installer).Length;sha256=Hash $installer}}
if($portable){$artifacts.portable=[ordered]@{name=(Split-Path -Leaf $portable);bytes=(Get-Item -LiteralPath $portable).Length;sha256=Hash $portable}}
$artifacts.version=[ordered]@{name='version.json';sha256=Hash (Join-Path $stage 'version.json')}

$manifest=[ordered]@{
    schemaVersion=1
    product=$version.ProductName
    applicationVersion=$version.ApplicationVersion
    assemblyVersion=$version.AssemblyVersion
    fileVersion=$version.FileVersion
    releaseChannel=$version.ReleaseChannel
    gitCommit=$version.GitCommit
    gitShortCommit=$version.GitShortCommit
    sourceDirty=($dirty.Count -gt 0)
    signed=$signed
    publicServiceConfigured=$endpoint.configured
    endpointEnvironment=$endpoint.environment
    builtUtc=$builtUtc
    tools=[ordered]@{dotnet=$dotnetVersion;cmake=$cmakeVersion;innoSetup=$innoVersion}
    tests=[ordered]@{server=$serverCount;desktop=$desktopCount;native=$nativeCount}
    artifacts=$artifacts
    payload=$payload
}
if($Universal){$manifest.payloadX86=$payloadX86}
$manifestPath=Join-Path $releaseDirFull 'release-manifest.json'
($manifest | ConvertTo-Json -Depth 8) | Set-Content -LiteralPath $manifestPath -Encoding UTF8
Set-Content -LiteralPath (Join-Path $releaseDirFull 'version.json') -Value ($versionDocument | ConvertTo-Json) -Encoding UTF8
@(
    "dotnet $dotnetVersion"
    "cmake $cmakeVersion"
    "Inno Setup $innoVersion"
    "commit $($version.GitCommit)"
    "built $builtUtc"
) | Set-Content -LiteralPath (Join-Path $releaseDirFull 'TOOL-VERSIONS.txt') -Encoding UTF8

$sums=@()
foreach($file in @($installer,$portable,$manifestPath,(Join-Path $releaseDirFull 'version.json'))){
    if($file -and (Test-Path -LiteralPath $file)){$sums+=((Hash $file)+'  '+(Split-Path -Leaf $file))}
}
$sums | Set-Content -LiteralPath (Join-Path $releaseDirFull 'SHA256SUMS.txt') -Encoding UTF8

$templatePath=Join-Path $root 'installer/RELEASE-REPORT-VI.template.md'
if(!(Test-Path -LiteralPath $templatePath)){Fail 'Release report template is missing'}
$report=Get-Content -LiteralPath $templatePath -Raw -Encoding UTF8
function Format-Bytes([long]$Bytes){ if($Bytes -ge 1MB){'{0:N1} MiB' -f ($Bytes/1MB)}else{'{0:N0} bytes' -f $Bytes} }
$installerLine='Không tạo trong lần chạy này (thiếu Inno Setup hoặc dùng -SkipInstaller).'
if($installer){$installerLine="``$($installer)`` — $(Format-Bytes ((Get-Item -LiteralPath $installer).Length)), SHA256 ``$(Hash $installer)``"}
$portableLine='Bỏ qua bằng -SkipPortable.'
if($portable){$portableLine="``$($portable)`` — $(Format-Bytes ((Get-Item -LiteralPath $portable).Length)), SHA256 ``$(Hash $portable)``"}
$testLine=if($SkipTests){'Bỏ qua bằng -SkipTests.'}else{"Signaling $serverCount/$serverCount PASS, Desktop $desktopCount/$desktopCount PASS, Native $nativeCount/$nativeCount PASS."}
$gitState=if($dirty.Count -gt 0){'CÂY LÀM VIỆC BẨN (-AllowDirty): không dùng để phát hành chính thức.'}else{'Sạch tại thời điểm đóng gói.'}
$signatureText=if($signed){'Đã ký số và chữ ký hợp lệ.'}else{'CHƯA KÝ SỐ. Windows SmartScreen có thể cảnh báo; hãy đối chiếu SHA256 khi phân phối.'}
$publicServiceText=if($endpoint.configured){"Đã nhúng endpoint đã ký cho môi trường ``$($endpoint.environment)`` tại ``$($endpoint.url)`` với $($endpoint.pins) pin. Chữ ký chỉ được kiểm tra cấu trúc khi đóng gói; **chưa xác minh với tài liệu thật hay hạ tầng công cộng**."}else{'**CHƯA CẤU HÌNH** endpoint dịch vụ công cộng: `embedded-endpoint.json` là template rỗng. Bản dựng này không có dịch vụ Internet mặc định, chỉ dùng được cấu hình thủ công/dev. Không trình bày bản dựng này như dịch vụ đang hoạt động.'}
if($defaultProfile){$publicServiceText="Đóng kèm cấu hình công khai mặc định ``service-profile.json``: ``$($endpoint.url)``, môi trường ``$($endpoint.environment)``, TLS hệ thống + SHA256 leaf pin. Đây là profile mặc định, không phải tài liệu endpoint đã ký. Profile riêng đã lưu của người dùng vẫn được giữ ưu tiên. Việc đóng gói không chứng minh video Internet/TURN đã được kiểm định."}
$report=$report.Replace('{{APP_VERSION}}',$version.ApplicationVersion).Replace('{{CHANNEL}}',$version.ReleaseChannel).Replace('{{FILE_VERSION}}',$version.FileVersion).Replace('{{ASSEMBLY_VERSION}}',$version.AssemblyVersion).Replace('{{COMMIT}}',$version.GitCommit).Replace('{{SHORT_COMMIT}}',$version.GitShortCommit).Replace('{{BUILT_UTC}}',$builtUtc).Replace('{{GIT_STATE}}',$gitState).Replace('{{TEST_RESULTS}}',$testLine).Replace('{{INSTALLER}}',$installerLine).Replace('{{PORTABLE}}',$portableLine).Replace('{{SIGNATURE}}',$signatureText).Replace('{{PUBLIC_SERVICE}}',$publicServiceText).Replace('{{PAYLOAD_COUNT}}',[string]$payload.Count).Replace('{{RELEASE_DIR}}',$releaseDirFull)
Set-Content -LiteralPath (Join-Path $releaseDirFull 'RELEASE-REPORT.md') -Value $report -Encoding UTF8

Write-Host ''
Write-Host "Release directory: $releaseDirFull"
if($installer){Write-Host "Installer: $installer"}; if($portable){Write-Host "Portable: $portable"}
Write-Host "Manifest: $manifestPath"
Write-Host 'Done. Unsigned preview; external Internet/TURN/code-signing qualification is still required.'
