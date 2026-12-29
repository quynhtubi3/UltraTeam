param([switch]$FetchDependencies, [switch]$Test, [string]$Generator='Visual Studio 16 2019', [switch]$X86)
$ErrorActionPreference='Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
$cmake=Join-Path (Get-Location) '.tools/cmake/cmake/data/bin/cmake.exe'
if (!(Test-Path $cmake)) { $cmake=(Get-Command cmake.exe -ErrorAction Stop).Source }
$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe'
if (!(Test-Path $dotnet)) { $dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source }
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'; $env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
function Checked([string]$Program,[string[]]$Arguments) { & $Program @Arguments; if($LASTEXITCODE -ne 0){throw "$Program failed ($LASTEXITCODE)"} }
foreach($dependency in @(
    @('libdatachannel','https://github.com/paullouisageneau/libdatachannel.git','6b1e2e620f1e37f0eafeee702eaea0043cb305fd'),
    @('mbedtls','https://github.com/Mbed-TLS/mbedtls.git','068ff080b369adfac81509f9b57b2afabaf82dc5'))) {
    $path=Join-Path '.tools/deps' $dependency[0]
    if(!(Test-Path $path)) {
        if(!$FetchDependencies){throw 'Missing native source. Use -FetchDependencies to fetch pinned upstream revisions.'}
        Checked 'git' @('clone','--no-checkout',$dependency[1],$path)
        Checked 'git' @('-C',$path,'checkout','--detach',$dependency[2])
        Checked 'git' @('-C',$path,'submodule','update','--init','--recursive')
    }
    $revision=& git -C $path rev-parse HEAD
    if($LASTEXITCODE -ne 0 -or $revision -ne $dependency[2]) {throw "Unexpected dependency revision: $path; existing source preserved"}
    $changes=& git -C $path status --porcelain
    if($changes) {throw "Modified dependency: $path; review it before building"}
}
$header=Join-Path (Get-Location) 'cmake/mbedtls-user.h'
if($X86){
    # Separate from the x64 SDK and service. Both builds use the pinned sources above.
    $base=Join-Path (Get-Location) 'build/universal'
    $prefix=Join-Path $base 'mbed-x86'
    $mbed=Join-Path $base 'mbed-build-x86'
    $network=Join-Path $base 'network-x86'
    $call=Join-Path $base 'call-x86'
    $arch=@('-G',$Generator,'-A','Win32')
    if($Generator -eq 'Ninja'){
        # Run from the x86 Native Tools environment.
        $arch=@('-G','Ninja','-DCMAKE_BUILD_TYPE=Release')
    }
    Checked $cmake (@('-S','.tools/deps/mbedtls','-B',$mbed)+$arch+@('-DENABLE_TESTING=OFF','-DENABLE_PROGRAMS=OFF','-DMBEDTLS_FATAL_WARNINGS=OFF','-DCMAKE_POLICY_DEFAULT_CMP0091=NEW','-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded',"-DMBEDTLS_USER_CONFIG_FILE=$header"))
    Checked $cmake @('--build',$mbed,'--config','Release','--parallel','3')
    Checked $cmake @('--install',$mbed,'--config','Release','--prefix',$prefix)
    Checked $cmake (@('-S','.','-B',$network)+$arch+@('-DNOVA_BUILD_NETWORK=ON','-DNOVA_TURN_TLS_PILOT=ON',"-DNOVA_MBED_ROOT=$prefix","-DCMAKE_RUNTIME_OUTPUT_DIRECTORY_RELEASE=$network/bin/Release"))
    Checked $cmake @('--build',$network,'--config','Release','--parallel','3','--target','ThreeTView.Network','ThreeTView.NetworkTests','ThreeTView.ChatTests')
    Checked $cmake (@('-S','native/call','-B',$call)+$arch+@('-DBUILD_TESTING=ON',"-DCMAKE_RUNTIME_OUTPUT_DIRECTORY_RELEASE=$call/Release"))
    Checked $cmake @('--build',$call,'--config','Release','--parallel','2')
    if($Test){
        $ctest=Join-Path (Split-Path $cmake) 'ctest.exe'
        Checked $ctest @('--test-dir',$network,'-C','Release','-R','^(network_contracts|chat_local_sctp)$','--no-tests=error','--output-on-failure')
        Checked $ctest @('--test-dir',$call,'-C','Release','--no-tests=error','--output-on-failure')
    }
    return
}
$prefix=Join-Path (Get-Location) '.tools/deps/mbedtls-install'
Checked $cmake @('-S','.tools/deps/mbedtls','-B','build/mbedtls','-G',$Generator,'-A','x64','-DENABLE_TESTING=OFF','-DENABLE_PROGRAMS=OFF','-DMBEDTLS_FATAL_WARNINGS=OFF','-DCMAKE_POLICY_DEFAULT_CMP0091=NEW','-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded',"-DMBEDTLS_USER_CONFIG_FILE=$header")
Checked $cmake @('--build','build/mbedtls','--config','Release','--parallel','4')
Checked $cmake @('--install','build/mbedtls','--config','Release','--prefix',$prefix)
Checked $cmake @('-S','.','-B','build/network','-G',$Generator,'-A','x64','-DNOVA_BUILD_NETWORK=ON','-DCMAKE_RUNTIME_OUTPUT_DIRECTORY=bin')
Checked $cmake @('--build','build/network','--config','Release','--parallel','4')
Checked $dotnet @('build','server/ThreeTView.Signaling','-c','Release','--nologo')
if($Test) {
    Checked (Join-Path (Split-Path $cmake) 'ctest.exe') @('--test-dir','build/network','-C','Release','--output-on-failure')
    Checked $dotnet @('test','server/ThreeTView.Signaling.Tests','-c','Release','--nologo')
}
