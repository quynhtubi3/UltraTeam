$ErrorActionPreference='Stop'
# Read-only: prints metadata differences, never prints backend/PFX credentials.
Add-Type -Path "$env:windir\System32\inetsrv\Microsoft.Web.Administration.dll"
$baseline=Get-Content -LiteralPath 'C:\3TView-IIS443\private\sites-before.json' -Raw | ConvertFrom-Json
$manager=New-Object Microsoft.Web.Administration.ServerManager
try {
    $changes=0
    foreach($old in $baseline){
        $site=$manager.Sites[$old.name]
        if(!$site){[PSCustomObject]@{Site=$old.name;Field='site';Before='present';After='missing'} | Format-List;++$changes;continue}
        $current=[ordered]@{name=$site.Name;id=$site.Id;state=[string]$site.State;autoStart=$site.ServerAutoStart
            bindings=@($site.Bindings | ForEach-Object {
                $certificate='';$store=''
                if($_.Protocol -eq 'https'){if($_.CertificateHash){$certificate=[Convert]::ToBase64String($_.CertificateHash)};$store=$_.CertificateStoreName}
                [ordered]@{protocol=$_.Protocol;binding=$_.BindingInformation;flags=[int]$_.SslFlags;certificate=$certificate;store=$store}
            })
            apps=@($site.Applications | ForEach-Object {
                $pool=$manager.ApplicationPools[$_.ApplicationPoolName]
                [ordered]@{path=$_.Path;pool=$_.ApplicationPoolName;clr=$pool.ManagedRuntimeVersion;bit32=$pool.Enable32BitAppOnWin64
                    dirs=@($_.VirtualDirectories | ForEach-Object {[ordered]@{path=$_.Path;physical=$_.PhysicalPath}})}
            })}
        foreach($field in @('name','id','state','autoStart','bindings','apps')){
            $left=ConvertTo-Json -InputObject $old.$field -Depth 12 -Compress
            $right=ConvertTo-Json -InputObject $current[$field] -Depth 12 -Compress
            if($left -cne $right){
                if($field -eq 'apps'){$left='[application/pool/directory metadata differs]';$right='[requires targeted review; paths not printed]'}
                [PSCustomObject]@{Site=$old.name;Field=$field;Before=$left;After=$right} | Format-List
                ++$changes
            }
        }
    }
    Write-Host ('CHANGED_FIELDS='+$changes)
    Write-Host ('BEFORE_ORDER='+($baseline.name -join ', '))
    Write-Host ('CURRENT_ORDER='+(@($manager.Sites | Where-Object Name -ne '3TView-Signaling443' | ForEach-Object Name) -join ', '))
}finally{$manager.Dispose()}
