[CmdletBinding(SupportsShouldProcess=$true,ConfirmImpact='High')]
param([Parameter(Mandatory)][ValidateSet('A','B')][string]$Computer,
      [Parameter(Mandatory)][ipaddress]$LocalAddress,[Parameter(Mandatory)][ipaddress]$PeerAddress,
      [ValidateRange(1024,65535)][int]$Port=8443,[switch]$Apply,[switch]$Remove)
$ErrorActionPreference='Stop';Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
foreach($ip in $LocalAddress,$PeerAddress){$b=$ip.GetAddressBytes();if($b.Length -ne 4 -or !($b[0] -eq 10 -or ($b[0] -eq 172 -and $b[1] -ge 16 -and $b[1] -le 31) -or ($b[0] -eq 192 -and $b[1] -eq 168))){throw 'Exact RFC1918 IPv4 peers required'}}
if($LocalAddress.Equals($PeerAddress)){throw 'Distinct physical addresses required'}
if($Apply -and !(Get-NetIPAddress -AddressFamily IPv4|Where-Object IPAddress -eq $LocalAddress.IPAddressToString)){throw 'Apply requires an address assigned to this computer'}
$native=(Resolve-Path build/network/bin/Release/3TViewer.Network.exe).Path
$rules=@(@{Name="ThreeTView-LAN-$Computer-Media";Program=$native;Protocol='UDP';LocalPort='50000-50009'})
if($Computer -eq 'A'){$dotnet=Join-Path (Get-Location) '.tools/dotnet10/dotnet.exe';if(!(Test-Path $dotnet)){$dotnet=(Get-Command dotnet.exe -ErrorAction Stop).Source};$rules+=@{Name='ThreeTView-LAN-A-Signal';Program=$dotnet;Protocol='TCP';LocalPort="$Port"}}
foreach($rule in $rules){
    Write-Host "$($rule.Name): inbound $($rule.Protocol) $LocalAddress`:$($rule.LocalPort), peer $PeerAddress, Private profile, program $($rule.Program)"
    if(!$Apply){continue}
    if($PSCmdlet.ShouldProcess($rule.Name,$(if($Remove){'Remove development firewall rule'}else{'Allow inbound LAN traffic'}))){
        if($Remove){Remove-NetFirewallRule -Name $rule.Name -ErrorAction Stop}
        else{New-NetFirewallRule @rule -DisplayName $rule.Name -Direction Inbound -Action Allow -Profile Private -LocalAddress $LocalAddress -RemoteAddress $PeerAddress -EdgeTraversalPolicy Block|Out-Null}
    }
}
if(!$Apply){Write-Host 'PLAN ONLY. No firewall change. Apply requires -Apply, explicit confirmation and administrator privileges.'}
