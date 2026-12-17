[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)][string]$SignedEndpoint,
    [Parameter(Mandatory = $true)][string]$PublicKey,
    [ValidateSet('production', 'staging')][string]$Environment = 'production',
    [string]$EmbeddedPath,
    [switch]$Apply,
    [switch]$Force
)
# Verifies an operator-signed endpoint document and, with -Apply, writes the
# build-time trust anchor (desktop/ThreeTView.Desktop/embedded-endpoint.json).
# The private signing key is never read here: only the base64 public key.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $EmbeddedPath) { $EmbeddedPath = Join-Path $root 'desktop/ThreeTView.Desktop/embedded-endpoint.json' }

function Fail([string]$Message) { Write-Host "LỖI: $Message" -ForegroundColor Red; exit 1 }

foreach ($path in @($SignedEndpoint, $PublicKey)) {
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { Fail "Không tìm thấy tệp: $path" }
}
$SignedEndpoint = (Resolve-Path -LiteralPath $SignedEndpoint).Path
$PublicKey = (Resolve-Path -LiteralPath $PublicKey).Path
$keyText = [IO.File]::ReadAllText($PublicKey, [Text.Encoding]::UTF8).Trim()
if ($keyText -match 'PRIVATE KEY') { Fail 'Tệp khóa là private key. Chỉ truyền public key (.pub) do --generate-endpoint-key tạo ra.' }
try { $keyBytes = [Convert]::FromBase64String($keyText) } catch { Fail 'Public key phải là base64 SubjectPublicKeyInfo (tệp .pub), không phải PEM.' }
if ($keyBytes.Length -ne 91) { Fail "Public key P-256 SPKI phải dài 91 byte (nhận $($keyBytes.Length))." }

$dotnet = Join-Path $root '.tools/dotnet10/dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) {
    $command = Get-Command dotnet.exe -ErrorAction SilentlyContinue
    if ($command) { $dotnet = $command.Source }
}
if (-not $dotnet) { Fail 'Không tìm thấy .NET SDK. Cài .NET 10 SDK hoặc chạy scripts/build-network.ps1 để tải công cụ.' }
$dotnetVersion = & $dotnet --version
if ($LASTEXITCODE -ne 0 -or $dotnetVersion -notmatch '^10\.') { Fail "Cần .NET 10 SDK để xác minh endpoint; hiện tại: $dotnetVersion" }

& $dotnet build (Join-Path $root 'server/ThreeTView.Signaling') -c Release --nologo -v quiet
if ($LASTEXITCODE -ne 0) { Fail 'Build server signaling thất bại' }
$dll = Join-Path $root 'server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll'
if (-not (Test-Path -LiteralPath $dll)) { Fail "Không tìm thấy $dll" }

$payloadJson = & $dotnet $dll --verify-endpoint $SignedEndpoint $PublicKey
if ($LASTEXITCODE -ne 0) { Fail 'Tài liệu endpoint bị từ chối (chữ ký, thời hạn, URL hoặc pin không hợp lệ).' }
try { $payload = $payloadJson | ConvertFrom-Json } catch { Fail 'Không đọc được payload đã xác minh.' }
if ($payload.environment -ne $Environment) { Fail "Tài liệu ghi môi trường '$($payload.environment)', không khớp -Environment $Environment." }
if (-not $payload.url -or -not $payload.pins -or @($payload.pins).Count -lt 1) { Fail 'Payload thiếu URL hoặc pin.' }

$candidate = [ordered]@{
    environment      = $payload.environment
    url              = $payload.url
    pins             = @($payload.pins)
    signingPublicKey = $keyText
}
$json = $candidate | ConvertTo-Json -Depth 4
$temp = [IO.Path]::GetTempFileName()
try {
    [IO.File]::WriteAllText($temp, $json, (New-Object Text.UTF8Encoding($false)))
    & $dotnet $dll --verify-embedded $temp $SignedEndpoint | Out-Null
    if ($LASTEXITCODE -ne 0) { Fail 'Xác minh trust anchor đề xuất thất bại.' }

    if (-not $Apply) {
        Write-Host 'Tài liệu hợp lệ. Nội dung đề xuất (chưa ghi):'
        Write-Host $json
        Write-Host ''
        Write-Host "Chạy lại với -Apply để ghi $EmbeddedPath"
        exit 0
    }

    if (Test-Path -LiteralPath $EmbeddedPath) {
        try { $existing = Get-Content -LiteralPath $EmbeddedPath -Raw -Encoding UTF8 | ConvertFrom-Json }
        catch { Fail "Tệp embedded hiện tại không đọc được: $EmbeddedPath" }
        $configured = ($existing.url -or $existing.signingPublicKey -or ($existing.pins -and @($existing.pins).Count -gt 0))
        if ($configured) {
            if (-not $Force) { Fail 'embedded-endpoint.json đã có cấu hình. Đổi trust anchor phải có chủ đích: thêm -Force để ghi đè.' }
            # Installed clients trust the old embedded pins when the signed cache is
            # unavailable; the new document must keep at least one of them or those
            # clients can no longer connect. The operator keeps the old pin for the
            # rotation window and removes it only after clients have refreshed.
            $oldPins = @($existing.pins | Where-Object { $_ })
            $newPins = @($payload.pins)
            $shared = @($oldPins | Where-Object { $newPins -contains $_ }).Count
            if ($shared -eq 0) { Fail 'Tài liệu mới không chứa pin nào của trust anchor hiện tại; máy khách đã cài sẽ mất kết nối. Giữ ít nhất một pin cũ trong tài liệu trong thời gian chuyển tiếp (pin-continuity).' }
        }
        Copy-Item -LiteralPath $EmbeddedPath -Destination ($EmbeddedPath + '.bak') -Force
        Write-Host "Bản cũ đã lưu tại $EmbeddedPath.bak (không commit)."
    }
    [IO.File]::WriteAllText($EmbeddedPath, $json, (New-Object Text.UTF8Encoding($false)))
    Write-Host "Đã ghi $EmbeddedPath"
    Write-Host ''
    Write-Host 'Tiếp theo:'
    Write-Host ' 1. Triển khai tài liệu đã ký lên VPS: /etc/3tview-signaling/signed-endpoint.json (0640, root:3tview-signaling).'
    Write-Host ' 2. Build lại desktop và chạy scripts/build-release.ps1 (báo cáo sẽ ghi endpoint đã cấu hình).'
    Write-Host ' 3. Không commit private key. Chỉ commit embedded-endpoint.json (dữ liệu công khai).'
} finally {
    Remove-Item -LiteralPath $temp -Force -ErrorAction SilentlyContinue
}
