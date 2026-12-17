# Offline only: extract the pure transformer, never run updater entry point.
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$tokens=$null;$errors=$null
$ast=[Management.Automation.Language.Parser]::ParseFile((Join-Path $root 'deploy/windows/Update-Access166.ps1'),[ref]$tokens,[ref]$errors)
if($errors.Count){throw $errors[0]}
$function=$ast.Find({param($n) $n -is [Management.Automation.Language.FunctionDefinitionAst] -and $n.Name -eq 'New-AccessConfiguration'},$true)
if(!$function){throw 'Missing configuration transformer.'}
. ([scriptblock]::Create($function.Extent.Text))
$passed=0
$base='{"port":18081,"listenAddress":"127.0.0.1","sessionSeconds":600,"enableDesktopEnrollment":true,"allowLegacyCredentials":false,"stateDirectory":"C:\\private\\state","cloudflareTurn":{"keyId":"fixture-only","apiTokenFile":"C:\\private\\token"},"maxSessionsPerViewer":4,"maxViewersPerHost":4,"devices":[],"nested":{"null":null,"array":[1,2,3]}}'
foreach($mode in @('missing','false','true','case')){
    $source=$base|ConvertFrom-Json
    if($mode -eq 'case'){$source|Add-Member -NotePropertyName RenewableSessions -NotePropertyValue $false}
    elseif($mode -ne 'missing'){$source|Add-Member -NotePropertyName renewableSessions -NotePropertyValue ($mode -eq 'true')}
    $before=$source|ConvertTo-Json -Depth 64
    $actual=(New-AccessConfiguration $before)|ConvertFrom-Json
    if($actual.concurrentControl -ne $true -or $actual.passwordAccess -ne $true -or $actual.sessionSeconds -ne 600 -or $actual.maxViewersPerHost -ne 4 -or $actual.maxSessionsPerViewer -ne 4){throw 'Access/interval/quota regression.'}
    foreach($p in $source.PSObject.Properties){if($p.Name -in @('maxSessionsPerViewer','maxViewersPerHost','concurrentControl','passwordAccess')){continue};if((ConvertTo-Json -InputObject $p.Value -Depth 64 -Compress) -cne (ConvertTo-Json -InputObject $actual.($p.Name) -Depth 64 -Compress)){throw 'Unrelated property changed.'}}
    ++$passed
}
foreach($mutation in @('handoff','legacy','enrollment','state','short','long')){
    $source=$base|ConvertFrom-Json
    switch($mutation){
        handoff {$source|Add-Member -NotePropertyName liveControlHandoff -NotePropertyValue $true}
        legacy {$source.allowLegacyCredentials=$true}
        enrollment {$source.enableDesktopEnrollment=$false}
        state {$source.stateDirectory=''}
        short {$source.sessionSeconds=59}
        long {$source.sessionSeconds=3601}
    }
    $rejected=$false;try{$null=New-AccessConfiguration ($source|ConvertTo-Json -Depth 64)}catch{$rejected=$true}
    if(!$rejected){throw 'Unsafe configuration accepted.'};++$passed
}
foreach($bad in @('[]','null','42','{"bad":')){
    $rejected=$false;try{$null=New-AccessConfiguration $bad}catch{$rejected=$true}
    if(!$rejected){throw 'Malformed configuration accepted.'};++$passed
}
# Exercise the exact .NET Framework overload, preserving a real backup path.
$dir=Join-Path $root ('.tools/access-replace-'+[Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $dir|Out-Null
$original=Join-Path $dir 'current.json';$candidate=Join-Path $dir 'new.json';$backup=Join-Path $dir 'saved.json'
[IO.File]::WriteAllText($original,'old');[IO.File]::WriteAllText($candidate,'new')
[IO.File]::Replace($candidate,$original,$backup)
if([IO.File]::ReadAllText($original) -ne 'new' -or [IO.File]::ReadAllText($backup) -ne 'old'){throw 'Atomic replacement regression.'}
Write-Host "ACCESS_UPDATER_CONTRACTS=$passed/14 PASS; EXPLICIT_BACKUP_REPLACE_PASS; no deployment/process/network changes."
