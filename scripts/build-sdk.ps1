param([string]$Destination, [switch]$BuildNative, [string]$Generator='Visual Studio 17 2022')
$ErrorActionPreference='Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    if ($BuildNative) {
        if (!$env:SDK) { $env:SDK = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits/10' }
        if (!$env:SDKV) {
            $env:SDKV = Get-ChildItem "$env:SDK/Include" -Directory |
                Where-Object { Test-Path "$($_.FullName)/cppwinrt/winrt/Windows.Networking.Sockets.h" } |
                Sort-Object { [version]$_.Name } -Descending | Select-Object -First 1 -ExpandProperty Name
        }
        if (!(Get-Command cmake.exe -ErrorAction SilentlyContinue)) {
            $vswhere = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
            $vs = & $vswhere -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
            $env:Path = "$vs/Common7/IDE/CommonExtensions/Microsoft/CMake/CMake/bin;$env:Path"
        }
        & "$PSScriptRoot/build-network.ps1" -Generator $Generator -FetchDependencies
    }
    if (!(Test-Path 'build/network/bin/Release/3TViewer.Network.exe')) { throw 'Build the native runtime with -BuildNative first.' }
    if (!$Destination) { $Destination = "build/sdk/$(Get-Date -Format yyyyMMdd-HHmmss)" }
    $out = (New-Item -ItemType Directory -Path $Destination -ErrorAction Stop).FullName
    function Invoke-DotnetSdkBuild {
        & dotnet @args
        if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE)" }
    }
    foreach ($project in 'ThreeTViewer.Sdk','ThreeTViewer.Wpf') {
        Invoke-DotnetSdkBuild pack "sdk/$project" -c Release -o "$out/packages"
    }
    Invoke-DotnetSdkBuild publish examples/ViewerPlugin -c Release --no-self-contained -o "$out/demo"
    Invoke-DotnetSdkBuild publish examples/ViewerWpf -c Release --no-self-contained -o "$out/demo"
    Invoke-DotnetSdkBuild publish desktop/ThreeTView.Desktop -c Release --no-self-contained -o "$out/demo/runtime"
    if (!(Test-Path "$out/demo/runtime/engine/3TViewer.Network.exe")) { throw 'Incomplete runtime' }
    Copy-Item sdk/README.md "$out/README.md"
    New-Item -ItemType Directory "$out/examples/ViewerPlugin" | Out-Null
    Copy-Item examples/ViewerPlugin/Program.cs "$out/examples/ViewerPlugin"
    $version = ([xml](Get-Content version.props -Raw)).Project.PropertyGroup.ThreeTViewApplicationVersion
    $demo = (Get-Content examples/ViewerPlugin/ViewerPlugin.csproj -Raw).Replace('<ProjectReference Include="../../sdk/ThreeTViewer.Sdk/ThreeTViewer.Sdk.csproj"/>',('<PackageReference Include="ThreeTViewer.Sdk" Version="'+$version+'"/>'))
    Set-Content "$out/examples/ViewerPlugin/ViewerPlugin.csproj" -Value $demo -Encoding utf8
    New-Item -ItemType Directory "$out/examples/ViewerWpf" | Out-Null
    Copy-Item examples/ViewerWpf/Main.xaml* "$out/examples/ViewerWpf"
    $wpf = (Get-Content examples/ViewerWpf/ViewerWpf.csproj -Raw).Replace('<ProjectReference Include="../../sdk/ThreeTViewer.Wpf/ThreeTViewer.Wpf.csproj"/>',('<PackageReference Include="ThreeTViewer.Wpf" Version="'+$version+'"/>'))
    Set-Content "$out/examples/ViewerWpf/ViewerWpf.csproj" -Value $wpf -Encoding utf8
    Invoke-DotnetSdkBuild "$out/demo/ViewerPlugin.dll" "$out/demo/runtime/3TViewer.exe" --offline-test
    Compress-Archive -Path "$out/*" -DestinationPath "$out.zip"
    Write-Host "SDK bundle: $out.zip"
} finally { Pop-Location }