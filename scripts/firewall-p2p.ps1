[CmdletBinding(SupportsShouldProcess=$true, ConfirmImpact='High')]
param(
    [ValidateSet('Status','Enable','Disable')]
    [string]$Action='Status',
    [string]$EnginePath=(Join-Path $env:LOCALAPPDATA 'Programs\3TViewer\engine\3TViewer.Network.exe')
)
$ErrorActionPreference='Stop'
$ruleName='ThreeTView P2P (Private LAN, inbound UDP)'

function Test-Administrator {
    $identity=[Security.Principal.WindowsIdentity]::GetCurrent()
    $principal=New-Object Security.Principal.WindowsPrincipal($identity)
    return $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
}
function Show-Rules {
    $rules=@(Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)
    if($rules.Count -eq 0){Write-Host "No rule named '$ruleName' exists."; return}
    $rules | ForEach-Object {
        $address=$_ | Get-NetFirewallAddressFilter
        $application=$_ | Get-NetFirewallApplicationFilter
        $port=$_ | Get-NetFirewallPortFilter
        [pscustomobject]@{
            DisplayName=$_.DisplayName
            Enabled=$_.Enabled
            Direction=$_.Direction
            Action=$_.Action
            Profile=$_.Profile
            Protocol=$port.Protocol
            LocalPort=$port.LocalPort
            RemoteAddress=$address.RemoteAddress
            Program=$application.Program
        }
    } | Format-List
}

if($Action -eq 'Status'){Show-Rules; return}

if(!(Test-Administrator)){
    throw 'This action needs an elevated PowerShell window. Open PowerShell as Administrator and rerun; the script never self-elevates.'
}
if(!(Test-Path -LiteralPath $EnginePath)){
    throw "Engine not found: $EnginePath. Pass -EnginePath for a portable installation."
}
$engine=[IO.Path]::GetFullPath($EnginePath)

if($Action -eq 'Enable'){
    $existing=@(Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue)
    if($existing.Count -gt 0){Write-Host "Rule already exists. Use -Action Status to review or -Action Disable to remove."; Show-Rules; return}
    Write-Host "About to allow unsolicited inbound UDP to exactly this program:"
    Write-Host "  Program : $engine"
    Write-Host "  Profile : Private (domain and public stay blocked)"
    Write-Host "  Scope   : LocalSubnet only"
    Write-Host "  Ports   : ephemeral UDP used by the engine (no fixed range)"
    if($PSCmdlet.ShouldProcess("Windows Defender Firewall","Create inbound UDP rule '$ruleName' for $engine")){
        New-NetFirewallRule -DisplayName $ruleName -Description 'Optional ThreeTView LAN P2P rule. Created manually with explicit consent; remove when unused.' -Direction Inbound -Action Allow -Protocol UDP -Program $engine -Profile Private -RemoteAddress LocalSubnet -Enabled True | Out-Null
        Write-Host 'Rule created. It will not be removed automatically by the uninstaller.'
    }
    return
}

if($Action -eq 'Disable'){
    if($PSCmdlet.ShouldProcess("Windows Defender Firewall","Remove rule '$ruleName'")){
        Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
        Write-Host 'Rule removed (if it existed).'
    }
}
