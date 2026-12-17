# Offline function-level tests. Never invoke the deployment script or stop a process.
$ErrorActionPreference='Stop'
$tokens=$null;$errors=$null
$path=Join-Path (Split-Path -Parent $PSScriptRoot) 'deploy/windows/Update-OneToMany166.ps1'
$ast=[Management.Automation.Language.Parser]::ParseFile($path,[ref]$tokens,[ref]$errors)
if($errors.Count){throw $errors[0]}
$function=$ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'New-OneToManyConfiguration'},$true)
if(!$function){throw 'Configuration transformer missing.'}
. ([scriptblock]::Create($function.Extent.Text))
$passed=0
foreach($inputJson in @(
    '{"sessionSeconds":600,"stateDirectory":"C:\\private\\state","cloudflareTurn":{"keyId":"fixture","apiTokenFile":"C:\\private\\token"},"behindProxy":true,"devices":[],"trustedProxies":["127.0.0.1"]}',
    '{"sessionSeconds":600,"maxSessionsPerViewer":1,"maxViewersPerHost":1,"nested":{"empty":null,"array":[1,2,3]}}',
    '{"sessionSeconds":600,"MaxSessionsPerViewer":1,"MaxViewersPerHost":1}'
)){
    $value=(New-OneToManyConfiguration $inputJson) | ConvertFrom-Json
    if($value.maxSessionsPerViewer -ne 4 -or $value.maxViewersPerHost -ne 1 -or $value.sessionSeconds -ne 600){throw 'Quota/lifetime regression'}
    $passed++
}
foreach($bad in @('[]','null','42','{"bad":')){
    $rejected=$false;try{$null=New-OneToManyConfiguration $bad}catch{$rejected=$true}
    if(!$rejected){throw 'Malformed configuration accepted'}
    $passed++
}
Write-Host "UPDATER_PARSE_OK; CONFIG_TRANSFORM_TESTS=$passed/7 PASS; full server switch UNVERIFIED"

# Exercise the actual .NET Framework replacement overload used during deployment.
# Keep all generated files in a fresh workspace directory; no recursive cleanup.
$testDir=Join-Path (Split-Path -Parent $PSScriptRoot) ('.tools/replace-regression-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testDir | Out-Null
$original=Join-Path $testDir 'current.json'
$candidate=Join-Path $testDir 'candidate.json'
$saved=Join-Path $testDir 'config-before-replace.json'
[IO.File]::WriteAllText($original,'original')
[IO.File]::WriteAllText($candidate,'new')
[IO.File]::Replace($candidate,$original,$saved)
if([IO.File]::ReadAllText($original) -ne 'new' -or
   [IO.File]::ReadAllText($saved) -ne 'original' -or
   (Test-Path -LiteralPath $candidate)){throw 'Configuration replacement regression'}
Write-Host 'EXPLICIT_BACKUP_REPLACE_PASS; original preserved; candidate consumed'
