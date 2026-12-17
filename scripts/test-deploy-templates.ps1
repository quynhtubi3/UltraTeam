$ErrorActionPreference = 'Stop'
# Static consistency checks for the Ubuntu deployment templates. This does not
# contact a VPS, DNS, TLS endpoint or TURN server and makes no deployment claim.
$root = Split-Path -Parent $PSScriptRoot
$failures = 0

function Read-Text([string]$Relative) {
    $path = Join-Path $root $Relative
    if (-not (Test-Path -LiteralPath $path)) { throw "missing template: $Relative" }
    return [IO.File]::ReadAllText($path)
}
function Assert-Contains([string]$Text, [string]$Needle, [string]$Name) {
    if ($Text.Contains($Needle)) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name (missing: $Needle)" -ForegroundColor Red; $script:failures++ }
}
function Assert-NotContains([string]$Text, [string]$Needle, [string]$Name) {
    if (-not $Text.Contains($Needle)) { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name (unexpected: $Needle)" -ForegroundColor Red; $script:failures++ }
}
function Assert-Equal([object]$Actual, [object]$Expected, [string]$Name) {
    if ("$Actual" -eq "$Expected") { Write-Host "PASS  $Name" }
    else { Write-Host "FAIL  $Name (expected '$Expected', got '$Actual')" -ForegroundColor Red; $script:failures++ }
}

$readme = Read-Text 'deploy/README.vi.md'
$service = Read-Text 'deploy/signaling/3tview-signaling.service'
$timer = Read-Text 'deploy/systemd/3tview-signaling-health.timer'
$healthService = Read-Text 'deploy/systemd/3tview-signaling-health.service'
$restore = Read-Text 'deploy/scripts/3tview-restore.sh'
$backup = Read-Text 'deploy/scripts/3tview-backup.sh'
$preflight = Read-Text 'deploy/scripts/3tview-preflight.sh'
$turnCheck = Read-Text 'deploy/scripts/3tview-turn-check.sh'
$ufw = Read-Text 'deploy/firewall/ufw-nova.sh'
$coturn = Read-Text 'deploy/coturn/turnserver.conf.example'
$nginx = Read-Text 'deploy/nginx/3tview-signaling.conf.example'
$server = Read-Text 'deploy/signaling/server.json.example' | ConvertFrom-Json
$env = Read-Text 'deploy/signaling/3tview-signaling.env.example'
$runbook = Read-Text 'deploy/RUNBOOK-UBUNTU-24.04-VI.md'
$endpointDoc = Read-Text 'deploy/ENDPOINT-SIGNING-RELEASE-VI.md'

$installed = @{
    '3tview-health-check.sh' = 'health-check.sh'
    '3tview-backup.sh'       = 'backup.sh'
    '3tview-restore.sh'      = 'restore.sh'
    '3tview-backup-crypto.sh' = '3tview-backup-crypto.sh'
    '3tview-preflight.sh'    = 'preflight.sh'
    '3tview-turn-check.sh'   = 'turn-check.sh'
}
foreach ($source in $installed.Keys) {
    $target = $installed[$source]
    Assert-Contains $readme "deploy/scripts/$source" "README installs $source"
    Assert-Contains $readme "/usr/local/lib/nova/$target" "README references /usr/local/lib/nova/$target"
}

Assert-Contains $healthService 'ConditionPathExists=/usr/local/lib/nova/health-check.sh' 'health unit uses installed health-check.sh'
Assert-Contains $healthService '/usr/local/lib/nova/health-check.sh' 'health unit executes installed health-check.sh'
Assert-Contains $healthService 'StateDirectory=3tview-health' 'health unit owns its state directory'
Assert-Contains $timer 'OnUnitInactiveSec=1min' 'health timer retries after a failed oneshot'
Assert-NotContains $timer 'OnUnitActiveSec=' 'health timer does not rely on OnUnitActiveSec'
Assert-Contains $restore 'backup_script="$(dirname "$0")/backup.sh"' 'restore resolves backup.sh beside itself'
Assert-Contains $restore '/usr/local/lib/nova/backup.sh' 'restore has an installed fallback path'
Assert-NotContains $restore '/usr/local/lib/nova/backup.sh /var/backups/3tview-signaling-pre-restore' 'restore does not call a hard-coded backup path'
Assert-Contains $restore 'grep -Eq' 'restore rejects traversal paths'
Assert-Contains $backup 'rm -f -- "$old" "$old.sha256"' 'backup prunes checksums with archives'

$crypto = Read-Text 'deploy/scripts/3tview-backup-crypto.sh'
Assert-Contains $backup 'nova_backup_crypto_spec' 'backup fails closed on malformed encryption configuration'
Assert-Contains $backup 'nova_backup_encrypt' 'backup encrypts when a recipient is configured'
Assert-Contains $backup 'tar.gz.age' 'backup retention covers encrypted archives'
Assert-Contains $backup 'WARNING' 'backup warns when it would write plaintext'
Assert-Contains $restore 'nova_backup_decrypt' 'restore decrypts encrypted archives'
Assert-Contains $restore 'mktemp -d /var/tmp/3tview-restore.' 'restore decrypts into a private temporary directory'
Assert-Contains $crypto 'age --encrypt --recipient' 'crypto helper encrypts with age'
Assert-Contains $crypto '--trust-model always' 'crypto helper encrypts with gpg'
Assert-Contains $crypto '--identity' 'crypto helper decrypts with an explicit age identity'
Assert-Contains $crypto 'Invalid backup encryption recipient' 'crypto helper rejects malformed recipients'
$cryptoSelfTest = Join-Path $root 'scripts/test-backup-crypto.sh'
if (Test-Path -LiteralPath $cryptoSelfTest) { Write-Host 'PASS  backup crypto self-test exists' } else { Write-Host 'FAIL  backup crypto self-test missing' -ForegroundColor Red; $script:failures++ }

$limits = Read-Text 'deploy/nginx/3tview-limits.conf.example'
Assert-Contains $limits 'limit_req_zone $binary_remote_addr zone=nova_ws' 'nginx limits define the WebSocket zone'
Assert-Contains $limits 'zone=nova_api' 'nginx limits define the desktop API zone'
Assert-Contains $limits 'limit_conn_zone $binary_remote_addr zone=nova_conn' 'nginx limits define the connection zone'
Assert-Contains $nginx 'limit_req zone=nova_ws' 'nginx applies the WebSocket request limit'
Assert-Contains $nginx 'limit_conn nova_conn 32;' 'nginx caps concurrent connections per client IP'
Assert-Contains $nginx 'limit_req zone=nova_api' 'nginx applies the desktop API request limit'
Assert-Contains $readme '3tview-limits.conf' 'README installs the nginx limit zones'
Assert-Contains $runbook '3tview-limits.conf' 'runbook installs the nginx limit zones'
Assert-Contains $readme 'backup-recipient' 'README configures the public-key backup recipient'
Assert-Contains $runbook 'backup-recipient' 'runbook configures the public-key backup recipient'
Assert-Contains $runbook 'NOVA_BACKUP_AGE_IDENTITY' 'runbook restores an age-encrypted archive'
Assert-Contains $runbook '.tar.gz.gpg' 'runbook restores a gpg-encrypted archive'

Assert-Equal $server.port 8081 'server.json uses port 8081'
Assert-Equal $server.listenAddress '127.0.0.1' 'server.json binds signaling to loopback'
Assert-Equal $server.behindProxy $true 'server.json runs behind the trusted proxy'
Assert-Equal ($server.trustedProxies -contains '127.0.0.1') $true 'server.json trusts only the local nginx proxy'
Assert-Equal $server.enableDesktopEnrollment $true 'server.json enables product desktop enrollment'
Assert-Equal $server.allowLegacyCredentials $false 'server.json refuses legacy credentials'
Assert-Equal $server.stateDirectory '/var/lib/3tview-signaling' 'server.json stores state in the service StateDirectory'
Assert-Contains $service 'EnvironmentFile=/etc/3tview-signaling/3tview-signaling.env' 'service reads the documented environment file'
Assert-Contains $env 'NOVA_SIGNAL_CONFIG=/etc/3tview-signaling/server.json' 'environment file points at the documented server.json'
Assert-Contains $readme 'deploy/signaling/3tview-signaling.env.example' 'README installs the environment file template'
Assert-Contains $readme 'deploy/signaling/server.json.example' 'README installs the server.json template'
Assert-Contains $nginx 'proxy_pass http://127.0.0.1:8081;' 'nginx proxies signaling on loopback 8081'
Assert-Contains $nginx 'proxy_set_header Upgrade $http_upgrade;' 'nginx forwards WebSocket upgrade'
Assert-Contains $nginx 'proxy_set_header X-Forwarded-Proto $scheme;' 'nginx forwards the TLS scheme'
$acme = Read-Text 'deploy/nginx/3tview-acme-bootstrap.conf.example'
Assert-Contains $readme 'deploy/nginx/3tview-acme-bootstrap.conf.example' 'README uses the HTTP-only ACME bootstrap site'
Assert-Contains $readme 'rm -f /etc/nginx/sites-enabled/3tview-acme' 'README disables the ACME bootstrap site after issuance'
Assert-Contains $acme 'root /var/www/certbot;' 'ACME bootstrap serves the certbot webroot'
Assert-NotContains $acme 'ssl_certificate' 'ACME bootstrap does not require a certificate before issuance'
Assert-Contains $service 'ReadWritePaths=/var/lib/3tview-signaling' 'service may write only its state directory'
Assert-Contains $service 'StateDirectoryMode=0700' 'service creates its state directory private'
Assert-Contains $readme 'sessionSeconds' 'README documents session lifetime'
Assert-Equal $server.sessionSeconds 3600 'server.json session lifetime matches the deployment guide'

$min = [int]([regex]::Match($coturn, '(?m)^min-port=(\d+)').Groups[1].Value)
$max = [int]([regex]::Match($coturn, '(?m)^max-port=(\d+)').Groups[1].Value)
$quota = [int]([regex]::Match($coturn, '(?m)^total-quota=(\d+)').Groups[1].Value)
$ports = $max - $min + 1
Assert-Equal ($ports -ge 2) $true 'coturn relay range has at least two ports'
Assert-Equal ($quota -le $ports) $true "coturn total-quota ($quota) does not exceed relay ports ($ports)"
Assert-Contains $readme ("{0}" -f $min) 'README documents the coturn relay start port'
Assert-Contains $readme ("{0}/udp" -f $max) 'README documents the coturn relay end port'
Assert-Contains $ufw 'min_port=49160' 'ufw defaults to the coturn range'
Assert-Contains $ufw '/etc/turnserver.conf' 'ufw reads the live coturn range'
Assert-Contains $ufw 'SSH_CONNECTION' 'ufw checks the active SSH port before enabling'

Assert-Contains $turnCheck 'total-quota' 'turn-check validates total-quota'
Assert-Contains $turnCheck 'ufw status' 'turn-check validates the firewall'
Assert-Contains $turnCheck 'turnutils_uclient -p "$port" -u "$user" -w "$password" -n 1 -m 1 "$host"' 'turn-check uses a valid UDP allocation command'
Assert-NotContains $turnCheck ' -y ' 'turn-check does not use client-to-client mode'
Assert-Contains $preflight 'HTTP/1.1 101 Switching Protocols' 'preflight validates the WSS upgrade'
Assert-Contains $preflight 'NOVA_ENDPOINT_PUBLIC_KEY' 'preflight can verify the endpoint signature'
Assert-Contains $preflight 'current certificate pin is present' 'preflight compares the live certificate pin'
Assert-Contains $preflight 'notAfter' 'preflight checks endpoint validity'
Assert-Contains $preflight '3tview-backup-crypto.sh' 'preflight requires the shared backup crypto helper'
Assert-Contains $preflight 'backup-recipient' 'preflight checks the backup encryption recipient'
Assert-Contains $preflight '3tview-limits.conf' 'preflight checks the nginx edge limit zones'

Assert-Contains $readme 'renewal-hooks/deploy' 'README installs a certbot deploy hook'
$hook = Join-Path $root 'deploy/letsencrypt/reload-nginx.sh'
if (Test-Path -LiteralPath $hook) { Write-Host 'PASS  certbot reload hook exists' } else { Write-Host 'FAIL  certbot reload hook missing' -ForegroundColor Red; $script:failures++ }
Assert-Contains (Read-Text 'deploy/letsencrypt/reload-nginx.sh') 'systemctl reload nginx' 'certbot hook reloads nginx'

Assert-Contains $coturn 'external-ip=__PUBLIC_IP__' 'TURN template keeps the public IP as a placeholder'
Assert-Contains $coturn 'static-auth-secret=__TURN_SECRET__' 'TURN template keeps the secret as a placeholder'
Assert-Contains $readme '**CH' 'README keeps the unverified warning marker'

Assert-Contains $runbook 'Ubuntu 24.04 LTS' 'runbook targets Ubuntu 24.04 LTS'
Assert-Contains $runbook 'dotnet publish server/ThreeTView.Signaling -c Release -r linux-x64' 'runbook publishes the real Linux signaling project'
Assert-Contains $runbook '--self-contained true' 'runbook publishes a self-contained signaling binary'
Assert-Contains $runbook 'deploy/signaling/server.json.example' 'runbook installs the documented server.json template'
Assert-Contains $runbook 'deploy/signaling/3tview-signaling.env.example' 'runbook installs the documented environment file'
Assert-Contains $runbook 'deploy/signaling/3tview-signaling.service' 'runbook installs the real systemd unit'
Assert-Contains $runbook 'deploy/nginx/3tview-acme-bootstrap.conf.example' 'runbook issues the certificate with the HTTP-only ACME site'
Assert-Contains $runbook 'certbot certonly --webroot' 'runbook obtains the certificate through the webroot challenge'
Assert-Contains $runbook 'deploy/nginx/3tview-signaling.conf.example' 'runbook enables the real TLS site'
Assert-Contains $runbook 'deploy/letsencrypt/reload-nginx.sh' 'runbook installs the certbot deploy hook'
Assert-Contains $runbook 'deploy/coturn/turnserver.conf.example' 'runbook installs the coturn template'
Assert-Contains $runbook 'NOVA_PRIVATE_IP' 'runbook handles 1:1 NAT through the optional private IP'
Assert-Contains $runbook '--preserve-env=SSH_CONNECTION' 'runbook preserves the SSH connection guard'
Assert-Contains $runbook 'deploy/scripts/3tview-preflight.sh' 'runbook runs the installed preflight script'
Assert-Contains $runbook 'deploy/scripts/3tview-turn-check.sh' 'runbook runs the installed turn-check script'
Assert-Contains $runbook 'deploy/scripts/3tview-backup.sh' 'runbook runs the installed backup script'
Assert-Contains $runbook 'deploy/scripts/3tview-restore.sh' 'runbook runs the installed restore script'
Assert-Contains $runbook '--generate-endpoint-key' 'runbook generates the offline endpoint key'
Assert-Contains $runbook '--sign-endpoint' 'runbook signs the endpoint document'
Assert-Contains $runbook '--verify-endpoint' 'runbook verifies the signed endpoint'
Assert-Contains $runbook 'certbot renew --dry-run' 'runbook verifies certificate renewal'
Assert-Contains $runbook 'credentialSeconds' 'runbook verifies TURN credentials cover the session'
Assert-Contains $runbook 'I-01' 'runbook references the Internet qualification matrix'
Assert-NotContains $runbook 'BEGIN PRIVATE KEY' 'runbook never embeds a private key'
Assert-Equal ([regex]::IsMatch($runbook, '(?i)\b[0-9a-f]{64}\b')) $false 'runbook never embeds a 64-hex TURN secret'
Assert-Contains $runbook 'env TURN_SECRET=' 'runbook passes the TURN secret through the environment, not argv'
$rootReadme = Read-Text 'README.md'
Assert-Contains $rootReadme 'deploy/RUNBOOK-UBUNTU-24.04-VI.md' 'root README links the operator runbook'
Assert-Contains (Read-Text 'PLANS.md') 'deploy/RUNBOOK-UBUNTU-24.04-VI.md' 'PLANS links the operator runbook'

$security = Read-Text 'artifacts/phase4b2-security-cost.md'
Assert-Contains $security '128' 'security review states the signaling session cap'
Assert-Contains $security '1024' 'security review states the device directory cap'
Assert-Contains $security '100' 'security review states the TURN allocation cap'
Assert-Contains $security 'credentialSeconds' 'security review ties TURN credentials to the authorized session'
Assert-Contains $security 'limit_req' 'security review records the nginx edge limits'
Assert-Contains $security 'backup-recipient' 'security review records public-key backup encryption'
Assert-Equal ([int]$server.ice.credentialSeconds -ge [int]$server.sessionSeconds) $true 'server.json TURN credentials cover the whole session'
Assert-Contains $security '0.45' 'security review states the bandwidth conversion'
Assert-Contains $security '120' 'security review requires the bounded public soak'
Assert-Contains $security '15' 'security review keeps the local retention cycle count'
Assert-Contains (Read-Text 'README.md') 'artifacts/phase4b2-security-cost.md' 'root README links the security review'
Assert-Contains (Read-Text 'PLANS.md') 'artifacts/phase4b2-security-cost.md' 'PLANS links the security review'
$phaseReport = Read-Text 'artifacts/phase4b2-report.md'
Assert-Contains $phaseReport '122 PASS' 'phase report records the template result'
Assert-Contains $phaseReport 'publicServiceConfigured' 'phase report records the endpoint state'
Assert-Contains $phaseReport 'CH' 'phase report keeps the unverified marker'
Assert-Contains (Read-Text 'README.md') 'artifacts/phase4b2-report.md' 'root README links the phase report'
Assert-Contains (Read-Text 'PLANS.md') 'artifacts/phase4b2-report.md' 'PLANS links the phase report'
$phase4b3 = Read-Text 'artifacts/phase4b3-report.md'
Assert-Contains $phase4b3 '165 PASS' 'phase 4B.3 report records the template result'
Assert-Contains $phase4b3 'sourceDirty=false' 'phase 4B.3 report records the clean build'
Assert-Contains $phase4b3 'NO-GO' 'phase 4B.3 report keeps the public verdict explicit'
Assert-Contains $phase4b3 '65/65' 'phase 4B.3 report records the signaling suite'
Assert-Contains (Read-Text 'README.md') 'artifacts/phase4b3-report.md' 'root README links the Phase 4B.3 audit'
Assert-Contains (Read-Text 'PLANS.md') 'artifacts/phase4b3-report.md' 'PLANS links the Phase 4B.3 audit'

Assert-Contains $endpointDoc '--generate-endpoint-key' 'endpoint guide generates the offline key'
Assert-Contains $endpointDoc '--sign-endpoint' 'endpoint guide signs the document'
Assert-Contains $endpointDoc '--verify-endpoint' 'endpoint guide verifies the document'
Assert-Contains $endpointDoc 'prepare-release-endpoint.ps1' 'endpoint guide binds the trust anchor through the release script'
Assert-Contains $endpointDoc '-Apply' 'endpoint guide requires an explicit apply step'
Assert-Contains $endpointDoc 'embedded-endpoint.json' 'endpoint guide names the embedded trust anchor'
Assert-Contains $endpointDoc 'publicServiceConfigured=false' 'endpoint guide keeps the unconfigured release state explicit'
Assert-Contains $endpointDoc 'publicServiceConfigured=true' 'endpoint guide states the configured release state'
$qualification = Read-Text 'deploy/QUALIFICATION-INTERNET-VI.md'
Assert-Contains $qualification 'I-17' 'qualification matrix includes the resource retention case'
Assert-Contains $qualification 'I-18' 'qualification matrix includes the long relay session case'
Assert-Contains $qualification 'signaling-retention.ps1' 'qualification runs the local retention gate'
Assert-Contains $qualification '3TView.ResourceProbe.exe signaling' 'qualification repeats the probe against the public service'
Assert-Contains $qualification '120' 'qualification requires a bounded public soak'
Assert-Contains $qualification 'BLOCKED' 'qualification marks missing retention evidence as blocked'
Assert-Contains $endpointDoc '--verify-embedded' 'endpoint guide verifies the proposed trust anchor'
Assert-Contains $endpointDoc 'private key' 'endpoint guide keeps the private key offline'
Assert-Contains $endpointDoc 'pin-continuity' 'endpoint guide requires pin continuity when replacing the trust anchor'
$prepare = Read-Text 'scripts/prepare-release-endpoint.ps1'
Assert-Contains $prepare 'pin-continuity' 'release script refuses a trust anchor with no pin continuity'
Assert-Contains $prepare '--verify-embedded' 'release script verifies the proposed trust anchor end to end'
Assert-Contains $security 'serial' 'security review records the client serial limitation'
Assert-NotContains $endpointDoc '-----BEGIN PRIVATE KEY-----' 'endpoint guide never embeds a private key'
Assert-NotContains $endpointDoc 'signal.invalid/ws' 'endpoint guide does not use a fake endpoint'
Assert-Contains (Read-Text 'deploy/README.vi.md') 'ENDPOINT-SIGNING-RELEASE-VI.md' 'deploy README links the endpoint guide'

Write-Host ''
if ($failures -ne 0) {
    Write-Host "Deploy template checks failed: $failures issue(s)." -ForegroundColor Red
    exit 1
}
Write-Host 'Deploy template checks passed. No VPS, DNS, TLS or TURN deployment is implied.'
