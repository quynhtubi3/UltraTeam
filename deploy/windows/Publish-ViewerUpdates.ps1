# Run from the extracted feed directory on 166. Without -Apply this is read-only.
[CmdletBinding()]
param([switch]$Apply,[switch]$ValidatePackage)
$ErrorActionPreference='Stop'
if($Apply -and $ValidatePackage){throw 'Select one operation'}
$root='C:\3TView-IIS443'
$site=Join-Path $root 'site'
$web=Join-Path $site 'web.config'
$dest=Join-Path $site 'updates'
function Assert-ReleaseReadable([string]$Path,[switch]$Repair){
    $acl=Get-Acl -LiteralPath $Path
    $read=[Security.AccessControl.FileSystemRights]::Read
    foreach($rule in $acl.GetAccessRules($true,$true,[Security.Principal.SecurityIdentifier])){
        if($rule.IdentityReference.Value -ne $poolSid.Value){continue}
        if($rule.AccessControlType -eq 'Deny' -and ($rule.FileSystemRights -band $read)){throw "Pool read denied: $Path"}
        if($rule.AccessControlType -eq 'Allow' -and ($rule.FileSystemRights -band $read) -eq $read){return}
    }
    if(!$Repair){throw "Missing pool read access: $Path"}
    $acl.AddAccessRule([Security.AccessControl.FileSystemAccessRule]::new($poolSid,$read,'Allow'))
    Set-Acl -LiteralPath $Path -AclObject $acl
    Assert-ReleaseReadable $Path
}
$manifest=Join-Path $PSScriptRoot 'latest.txt'
$parts=[IO.File]::ReadAllText($manifest).Trim().Split('|')
if($parts.Count -ne 5 -or $parts[0] -cne '3TViewer-win-x64-preview-v1' -or $parts[1] -notmatch '^[1-9]\d{0,4}$'){throw 'Bad manifest'}
if([int]$parts[1] -gt 65535 -or $parts[2] -notmatch '^[1-9][0-9]{0,8}$' -or [long]$parts[2] -gt 268435456 -or $parts[3] -notmatch '^[0-9a-f]{64}$'){throw 'Invalid release fields'}
$signed=$parts -join '|'
$rsa=New-Object Security.Cryptography.RSACryptoServiceProvider
$rsa.PersistKeyInCsp=$false
try{
    $rsa.FromXmlString('<RSAKeyValue><Modulus>obTQUCrzFzin3yBqCxEn1RYWKOz15axpti34UnV1r8yzXAndt6fn0cVmTWT1MWZNgnqF66Pa1rNt70yUml0S+1NTfsM7qMVpdALT9ViDEOCmj0g3HBsAhax70JD60NKjpinug/pH8dhRCgFSEE6M19vJ25lNe+s+DfQOJ3riDsEKQlKPCQf97if3y4uE/ckK9G2Q1G9fkQfT6w0xLhJlSSsUaWLyR3T1kY5zsVNSmJnVYkd/WEUTafVG/SpVwEy+mlH7C5vL+sPVi7tt1nZyasz7ahmJwhhJnDeFaRKNRSOZzJe2QtiBnH+vihBK5Vziz3isE/dURz0zKYL10wBxy4JKMNblVOjTSIlB+AuHElpPWPKAOX0RF+WmcKL3zo58a95tGWgt1/Gg0Go798R4iGhNOSz4CDyLEjACtP7GWXqhbMi7mt9NOAO7GBSgGsbH+8ojQykk8NAvR0F9LHmzdhe7pp/49o59pd2+RTxcbbbrEmq2DiRRfKCZ+uX4pHoJ</Modulus><Exponent>AQAB</Exponent></RSAKeyValue>')
    $bytes=[Text.Encoding]::ASCII.GetBytes(($parts[0..3] -join '|'))
    if(!$rsa.VerifyData($bytes,'SHA256',[Convert]::FromBase64String($parts[4]))){throw 'Signature failed'}
    $zipSigned=[IO.File]::ReadAllText((Join-Path $PSScriptRoot 'zip.txt')).Trim()
    $z=$zipSigned.Split('|')
    if($z.Count -ne 5 -or $z[0] -cne '3TViewer-win-x64-zip-v1' -or $z[1] -cne $parts[1] -or $z[2] -notmatch '^[1-9][0-9]{0,8}$' -or [long]$z[2] -gt 268435456 -or $z[3] -notmatch '^[0-9a-f]{64}$'){throw 'Invalid ZIP metadata'}
    if(!$rsa.VerifyData([Text.Encoding]::ASCII.GetBytes(($z[0..3] -join '|')),'SHA256',[Convert]::FromBase64String($z[4]))){throw 'Invalid ZIP signature'}
    $zipName="3TViewer-Update-preview$($parts[1]).zip"
    $zip=Join-Path $PSScriptRoot $zipName
    if((Get-FileHash -LiteralPath $zip).Hash -ne $z[3] -or (Get-Item $zip).Length -ne [long]$z[2]){throw 'Invalid ZIP'}
}finally{$rsa.Dispose()}
$name="3TViewer-Setup-preview$($parts[1]).exe"
$source=Join-Path $PSScriptRoot $name
if((Get-FileHash -LiteralPath $source).Hash -ne $parts[3] -or (Get-Item -LiteralPath $source).Length -ne [long]$parts[2]){throw 'Invalid installer'}
if((Get-Item -LiteralPath $source).VersionInfo.FileVersion.Trim() -ne "1.0.0.$($parts[1])"){throw 'Installer version mismatch'}
$feeds=[ordered]@{}
# Publish the opt-in API only. Never promote this revision on the legacy forced feed.
$feeds['Update_Check.xml']="<item><version>1.0.0.$($parts[1])</version><url>https://3tview.ezsoft.vn/updates/$name</url><mandatory mode='0'>false</mandatory><manifest>$signed</manifest><zipManifest>$zipSigned</zipManifest></item>"
$feeds['latest.txt']=$signed
if($ValidatePackage){$feeds;return}
$poolSid=([Security.Principal.NTAccount]'IIS AppPool\3TView-Signaling443').Translate([Security.Principal.SecurityIdentifier])
foreach($path in @($root,$site,$web,(Join-Path $root 'private'),$dest,(Join-Path $dest $zipName),(Join-Path $dest 'latest.txt'),(Join-Path $dest 'Force_Download.xml'),(Join-Path $dest 'Update_Check.xml'),(Join-Path $dest $name))){
    if((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)){throw 'Linked path'}
}
$hash=(Get-FileHash -LiteralPath $web).Hash
[xml]$xml=[IO.File]::ReadAllText($web)
$rules=$xml.SelectSingleNode('/configuration/system.webServer/rewrite/rules')
$reject=$rules.SelectSingleNode("rule[@name='Reject all other paths']")
if(!$reject -or !$rules.SelectSingleNode("rule/action[contains(@url,'127.0.0.1:18081')]")){throw 'Review existing IIS rules'}
$existing=$rules.SelectSingleNode("rule[@name='3TViewer signed releases']")
[xml]$rule=@'
<rule name="3TViewer signed releases" stopProcessing="true">
  <match url="^updates/(latest\.txt|3TViewer-Setup-preview[1-9][0-9]{0,4}\.exe)$" />
  <conditions logicalGrouping="MatchAll">
    <add input="{HTTP_HOST}" pattern="^3tview\.ezsoft\.vn(?::443)?$" />
    <add input="{HTTPS}" pattern="^on$" />
    <add input="{REQUEST_METHOD}" pattern="^(GET|HEAD)$" />
  </conditions>
  <action type="None" />
</rule>
'@
if(!$existing){[void]$rules.InsertBefore($xml.ImportNode($rule.DocumentElement,$true),$reject)}
elseif($existing.OuterXml -cne $rule.DocumentElement.OuterXml){throw 'Review existing release rule'}
$configChanged=!$existing
$zipRule=$rule.DocumentElement.CloneNode($true)
$zipRule.SetAttribute('name','3TViewer signed ZIP')
$zipRule.SelectSingleNode('match').SetAttribute('url','^updates/3TViewer-Update-preview[1-9][0-9]{0,4}\.zip$')
$priorZip=$rules.SelectSingleNode("rule[@name='3TViewer signed ZIP']")
if(!$priorZip){[void]$rules.InsertBefore($xml.ImportNode($zipRule,$true),$reject);$configChanged=$true}
elseif($priorZip.OuterXml -cne $zipRule.OuterXml){throw 'Review existing ZIP rule'}
[xml]$api=@'
<rule name="3TViewer update API" stopProcessing="true">
  <match url="^api/Plugin/(Force_Download|Update_Check)$" />
  <conditions logicalGrouping="MatchAll">
    <add input="{HTTP_HOST}" pattern="^3tview\.ezsoft\.vn(?::443)?$" />
    <add input="{HTTPS}" pattern="^on$" />
    <add input="{REQUEST_METHOD}" pattern="^(GET|HEAD)$" />
  </conditions>
  <action type="Rewrite" url="updates/{R:1}.xml" appendQueryString="false" />
</rule>
'@
$apiRule=$rules.SelectSingleNode("rule[@name='3TViewer update API']")
if(!$apiRule){[void]$rules.InsertBefore($xml.ImportNode($api.DocumentElement,$true),$reject);$configChanged=$true}
elseif($apiRule.OuterXml -cne $api.DocumentElement.OuterXml){throw 'Review existing update API rule'}
$live=Join-Path $dest 'latest.txt'
if(Test-Path -LiteralPath $live){
    $published=[IO.File]::ReadAllText($live).Trim().Split('|')
    if([int]$published[1] -ge [int]$parts[1]){throw 'Already published or newer'}
}
Write-Host "Verified $name. IIS rules changed: $configChanged. Interactive Update_Check only. Force_Download unchanged. Signaling backend unchanged."
if(!$Apply){Write-Host 'PLAN_OK. No change made.';return}
if((Read-Host 'Publish this release? Type PUBLISH') -cne 'PUBLISH'){return}
if((Get-FileHash -LiteralPath $web).Hash -ne $hash){throw 'Config changed'}
$backup=Join-Path $root ('private\release-'+[Guid]::NewGuid().ToString('N'))
[void][IO.Directory]::CreateDirectory($backup)
[void][IO.Directory]::CreateDirectory($dest)
$publishedZip=Join-Path $dest $zipName
if(!(Test-Path -LiteralPath $publishedZip)){[IO.File]::Copy($zip,$publishedZip,$false)}
if((Get-FileHash -LiteralPath $publishedZip).Hash -ne $z[3]){throw 'ZIP mismatch'}
Assert-ReleaseReadable $publishedZip -Repair
$target=Join-Path $dest $name
if(!(Test-Path -LiteralPath $target)){[IO.File]::Copy($source,$target,$false)}
if((Get-FileHash -LiteralPath $target).Hash -ne $parts[3]){throw 'Published bytes mismatch'}
Assert-ReleaseReadable $target -Repair
Assert-ReleaseReadable $web -Repair
if($configChanged){
    # Stage beside the destination so inherited permissions match the site.
    $temp=Join-Path $site ([IO.Path]::GetRandomFileName())
    $xml.Save($temp)
    Assert-ReleaseReadable $temp -Repair
    [IO.File]::Replace($temp,$web,(Join-Path $backup 'web.config'))
    Assert-ReleaseReadable $web -Repair
}
foreach($entry in $feeds.GetEnumerator()){
    $live=Join-Path $dest $entry.Key
    $temp=Join-Path $dest ([IO.Path]::GetRandomFileName())
    [IO.File]::WriteAllText($temp,$entry.Value,[Text.Encoding]::ASCII)
    Assert-ReleaseReadable $temp -Repair
    if(Test-Path -LiteralPath $live){
        Assert-ReleaseReadable $live -Repair
        [IO.File]::Replace($temp,$live,(Join-Path $backup $entry.Key))
    }else{[IO.File]::Move($temp,$live)}
    Assert-ReleaseReadable $live -Repair
}
Write-Host "Published. Backup: $backup. Verify HTTPS health, Update_Check, manifest and installer."
