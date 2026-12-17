param([string]$Root=(Split-Path -Parent $PSScriptRoot))
# Dot-source this file to get Get-NovaVersion; release, installer and report scripts share one identity.
function Get-NovaVersion {
    param([string]$RepositoryRoot=$Root)
    [xml]$props=Get-Content -LiteralPath (Join-Path $RepositoryRoot 'version.props') -Raw
    $group=$props.Project.PropertyGroup
    $commit='unknown'
    if(Test-Path (Join-Path $RepositoryRoot '.git')) {
        $resolved=& git -C $RepositoryRoot rev-parse HEAD 2>$null
        if($LASTEXITCODE -eq 0 -and $resolved -match '^[0-9a-f]{40}$'){$commit=$resolved}
    }
    $short=if($commit -eq 'unknown'){'unknown'}else{$commit.Substring(0,12)}
    [pscustomobject]@{
        ApplicationVersion=[string]$group.ThreeTViewApplicationVersion
        AssemblyVersion=[string]$group.ThreeTViewAssemblyVersion
        FileVersion=[string]$group.ThreeTViewFileVersion
        ReleaseChannel=[string]$group.ThreeTViewReleaseChannel
        ProductName=[string]$group.ThreeTViewProductName
        Publisher=[string]$group.ThreeTViewPublisher
        Copyright=[string]$group.ThreeTViewCopyright
        GitCommit=$commit
        GitShortCommit=$short
        Source=$RepositoryRoot
    }
}
