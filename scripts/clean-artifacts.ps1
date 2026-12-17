# Reclaims disk space from regenerable build/test output. Dry-run by default:
# pass -Apply to delete. Never touches source, build/, .tools/ or Desktop copies.
[CmdletBinding()]
param(
    [switch]$Apply,
    [int]$EvidenceKeepDays=7,
    [int]$PreviewKeep=2
)
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$artifacts=Join-Path $root 'artifacts'
if(!(Test-Path -LiteralPath $artifacts)){throw "No artifacts directory at $artifacts"}

$targets=New-Object System.Collections.Generic.List[object]
function Add-Target([string]$path,[string]$reason){
    if(Test-Path -LiteralPath $path){$targets.Add([pscustomobject]@{Path=$path;Reason=$reason})}
}

# Old per-scenario end-to-end staging snapshots (each 190-360 MB).
$snapshots=Join-Path $artifacts 'release-3tview'
if(Test-Path -LiteralPath $snapshots){
    Get-ChildItem -LiteralPath $snapshots -Directory | ForEach-Object {Add-Target $_.FullName 'release-3tview snapshot'}
}
# Superseded preview packages; the newest $PreviewKeep stay for handing off.
$releases=Join-Path $artifacts 'release'
if(Test-Path -LiteralPath $releases){
    Get-ChildItem -LiteralPath $releases -Directory |
        Where-Object {$_.Name -like '3TView-*' -or $_.Name -like 'NovaRemote-*'} |
        Sort-Object LastWriteTimeUtc -Descending | Select-Object -Skip $PreviewKeep |
        ForEach-Object {Add-Target $_.FullName 'superseded preview'}
}
foreach($name in @('release-phase4b2','release-phase4b3','release-pointer-fix-20261102')){
    Add-Target (Join-Path $artifacts $name) 'stale release staging'
}
# Old UI-automation evidence; session logs stay readable for the retention window.
$evidence=Join-Path $artifacts 'desktop'
if(Test-Path -LiteralPath $evidence){
    $cutoff=[DateTime]::UtcNow.AddDays(-$EvidenceKeepDays)
    Get-ChildItem -LiteralPath $evidence -Directory | Where-Object {$_.LastWriteTimeUtc -lt $cutoff} |
        ForEach-Object {Add-Target $_.FullName 'old desktop evidence'}
}
# Decoded frames are evidence for one probe run only.
Get-ChildItem -LiteralPath $artifacts -Recurse -File -Filter '*.decoded.bmp' -ErrorAction SilentlyContinue |
    ForEach-Object {Add-Target $_.FullName 'regenerable decoded frame'}

$bytes=0
foreach($target in $targets){
    $size=if(Test-Path -LiteralPath $target.Path -PathType Container){(Get-ChildItem -LiteralPath $target.Path -Recurse -File -ErrorAction SilentlyContinue | Measure-Object Length -Sum).Sum}else{(Get-Item -LiteralPath $target.Path).Length}
    $bytes+=$size
    '{0,10:N1} MB  {1}  ({2})' -f ($size/1MB),$target.Path.Substring($root.Length+1),$target.Reason
}
'{0} target(s), {1:N2} GB' -f $targets.Count,($bytes/1GB)
if(!$Apply){Write-Host 'Dry run. Re-run with -Apply to delete.';exit 0}
foreach($target in $targets){
    Remove-Item -LiteralPath $target.Path -Recurse -Force -ErrorAction Stop
}
Write-Host ("Deleted {0:N2} GB" -f ($bytes/1GB))
