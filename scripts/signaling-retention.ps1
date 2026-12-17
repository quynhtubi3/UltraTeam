param(
    [ValidateRange(3, 50)][int]$Cycles = 15,
    [string]$OutputDirectory = 'artifacts/network/phase4a-retention/current',
    [switch]$SkipRun
)
# Reproducible signaling-only retention measurement. It starts a local TLS
# signaling server with a private probe CA, performs $Cycles secure WSS
# registrations in one process, and summarizes handle/memory/WinHTTP ownership.
# It never captures the desktop and never generates media.
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)

if (-not $SkipRun) {
    & powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/resource-isolation.ps1 -SignalingOnly -Cycles $Cycles -OutputDirectory $OutputDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Signaling isolation probe failed' }
}

$csv = Join-Path $OutputDirectory 'signaling.ownership.csv'
if (-not (Test-Path -LiteralPath $csv)) { throw "Thiếu tệp kết quả: $csv" }
$rows = Import-Csv -LiteralPath $csv

function Get-Snapshot([string]$Stage) {
    $group = @($rows | Where-Object { $_.stage -eq $Stage })
    if ($group.Count -eq 0) { throw "Không thấy snapshot '$Stage' trong $csv" }
    $first = $group[0]
    $event = $group | Where-Object { $_.type -eq 'Event' } | Select-Object -First 1
    [pscustomobject]@{
        Stage = $Stage
        Handles = [int]$first.process_handles
        Events = if ($event) { [int]$event.count } else { 0 }
        PrivateBytes = [long]$first.private_bytes
        Opened = [int]$first.http_opened
        Closed = [int]$first.http_closed
        Failures = [int]$first.http_close_failures
    }
}

$start = Get-Snapshot 'before_0'
$warm = Get-Snapshot 'after_0'
$last = Get-Snapshot ('after_' + ($Cycles - 1))
$idle3 = Get-Snapshot 'idle_after_3s'
$idle30 = Get-Snapshot 'idle_after_30s'
$reconnects = $Cycles - 1
$eventDelta = $last.Events - $warm.Events
$perCycle = if ($reconnects -gt 0) { [math]::Round($eventDelta / $reconnects, 2) } else { 0 }
$handleDelta = $last.Handles - $warm.Handles
$handlesPerReconnect = if ($reconnects -gt 0) { [math]::Round($handleDelta / $reconnects, 2) } else { 0 }
# Release gate: the known WebIO behavior is one retained Event per reconnect.
# Allow modest measurement noise, but fail if growth exceeds these limits or
# continues while idle. Do not relax these to make a run pass.
$maxEventsPerReconnect = 1.5
$maxHandlesPerReconnect = 2.0

$lines = @(
    '# Đo lưu giữ tài nguyên signaling'
    ''
    "- Thời điểm (UTC): $([DateTime]::UtcNow.ToString('u'))"
    "- Số chu kỳ đăng ký WSS: $Cycles (máy chủ TLS cục bộ, CA thử nghiệm riêng)"
    "- Thư mục kết quả: ``$OutputDirectory``"
    "- DLL đã dùng: WinHTTP/WebIO theo bản Windows hiện tại (xem stack trong ``signaling.handle-stacks.csv``)"
    ''
    '| Snapshot | Handle | Event | Private bytes | WinHTTP mở/đóng/lỗi |'
    '| --- | ---: | ---: | ---: | --- |'
)
foreach ($snapshot in @($start, $warm, $last, $idle3, $idle30)) {
    $lines += "| $($snapshot.Stage) | $($snapshot.Handles) | $($snapshot.Events) | $($snapshot.PrivateBytes) | $($snapshot.Opened)/$($snapshot.Closed)/$($snapshot.Failures) |"
}
$lines += @(
    ''
    "Chênh lệch Event sau khởi động qua $reconnects lần kết nối lại: **$eventDelta** (~$perCycle Event mỗi chu kỳ)."
    "Chênh lệch handle tiến trình: **$handleDelta** (~$handlesPerReconnect handle mỗi chu kỳ)."
    ''
    "Giới hạn phát hành: Event/chu kỳ <= $maxEventsPerReconnect; handle/chu kỳ <= $maxHandlesPerReconnect;"
    'không tăng thêm sau 30 giây nhàn rỗi.'
    ''
    'Kết luận:'
    ''
    "- WinHTTP sau 30 giây: mở $($idle30.Opened), đóng $($idle30.Closed), lỗi đóng $($idle30.Failures)."
    "- Event sau chu kỳ cuối và sau 30 giây: $($last.Events) và $($idle30.Events)."
    '- Số đếm theo tiến trình chưa xác định chủ sở hữu từng Event hoặc xu hướng dài hạn. Cần đối chiếu stack và đo dài hạn trước khi kết luận nguyên nhân hoặc khả năng phát hành.'

)

$summary = Join-Path $OutputDirectory 'retention-summary.md'
Set-Content -LiteralPath $summary -Value ($lines -join "`n") -Encoding UTF8
Write-Host ($lines -join "`n")

if ($last.Opened -ne $last.Closed) { throw "Handle WinHTTP chưa đóng hết: mở $($last.Opened), đóng $($last.Closed)" }
if ($last.Failures -ne 0) { throw "Có $($last.Failures) lỗi đóng handle WinHTTP" }
if ($idle30.Opened -ne $idle30.Closed) { throw 'Handle WinHTTP chưa đóng hết sau 30 giây nhàn rỗi' }
if ($perCycle -gt $maxEventsPerReconnect) { throw "Event tăng $perCycle/chu kỳ, vượt giới hạn $maxEventsPerReconnect" }
if ($handlesPerReconnect -gt $maxHandlesPerReconnect) { throw "Handle tăng $handlesPerReconnect/chu kỳ, vượt giới hạn $maxHandlesPerReconnect" }
if ($idle30.Events -gt $last.Events) { throw "Event vẫn tăng khi nhàn rỗi: $($last.Events) -> $($idle30.Events)" }
Write-Host ''
Write-Host "Đo hoàn tất. Tóm tắt: $summary"
