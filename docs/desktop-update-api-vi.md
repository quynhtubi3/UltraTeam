# Cập nhật 3TViewer qua IIS trên máy 166

## Chuyển sang ZIP từ preview.120

Máy dùng preview.119 nhận bộ cài chuyển tiếp qua API cũ khi thoát. Máy đã cài preview.120 trở lên chỉ nhận ZIP có phiên bản mới hơn. Gói ZIP chứa toàn bộ ứng dụng và engine. Bản ghi zipManifest được ký RSA riêng và phải cùng phiên bản với manifest của bộ cài.

Khi tự kiểm tra, ứng dụng tải lúc rảnh, đếm ngược 15 giây và mở lại sau khi cập nhật. Có phiên mới thì đếm lại sau khi phiên kết thúc. Nếu chủ động thoát, ứng dụng chỉ kiểm tra khởi động rồi thoát. Riêng bản 120 có nút kiểm tra thủ công. Từ bản 121, ứng dụng tự kiểm tra trong nền. Thanh trên chỉ báo thời gian còn lại trước khi mở lại. Quyền nhận hỗ trợ của lần chạy trước không được chuyển sang lần chạy mới.

Trình cập nhật sao lưu các tệp bị thay thế, giữ nguyên biểu tượng lối tắt và dữ liệu người dùng. Khi thay tệp lỗi hoặc tiến trình mới thoát trước khi báo sẵn sàng, trình cập nhật thử khôi phục tệp cũ. Nếu sau 30 giây tiến trình mới vẫn chạy và chưa báo sẵn sàng, giữ bản sao lưu để kiểm tra thủ công. Xem phiên bản trên cửa sổ chính vì thông tin gỡ cài đặt của Windows vẫn theo bộ cài gần nhất.

## Cơ chế cũ đến preview.119

Bản 114 đến 118 đọc `/updates/latest.txt` theo cơ chế cũ. Phải phát hành bộ cài có số phiên bản cao hơn 118 đã tích hợp mã mới. Máy đang dùng bản cũ vẫn cần đồng ý chạy bộ cài lần chuyển tiếp này hoặc cài thủ công. Không phát hành lại bản 118 với nội dung khác.

## Hoạt động trên máy khách preview.119

Bản cài theo tài khoản Windows thường hiện nút **Cập nhật** trên cửa sổ chính. Bản portable, phiên chẩn đoán và ứng dụng chạy bằng quyền quản trị không tham gia tự cập nhật.

- Khi mở, ứng dụng đợi 3 giây rồi kiểm tra nếu máy đang rảnh. Khi bận, ứng dụng đợi một phút rồi kiểm tra lại. Sau lần kiểm tra thành công mà chưa có bản mới, ứng dụng kiểm tra lại sau 30 phút. Khi có lỗi, ứng dụng thử lại sau 5 phút.
- `GET /api/Plugin/Force_Download` trả XML chế độ 2. Ứng dụng tải bản mới, kiểm tra chữ ký, kích thước và SHA-256. Khi thấy **Cài bản …**, người dùng có thể bấm để cài lúc rảnh. Nếu để nguyên, bộ cài chạy khi người dùng thoát ứng dụng bình thường. Mở lại 3TViewer sau khi cài xong.
- Nút **Cập nhật** gọi `GET /api/Plugin/Update_Check` ở chế độ 0 khi chưa có gói chờ cài. Sau khi tải xong, bấm **Cài bản …** hoặc đồng ý khi thoát.
- Nếu API trả HTTP 404, máy khách đọc `/updates/latest.txt` và vẫn hỏi trước khi cài. Sai chữ ký hoặc sai địa chỉ tải sẽ dừng lần kiểm tra đó.
- Khi bắt đầu phiên, ứng dụng tạm dừng đọc dữ liệu gói cài. Nếu quá thời hạn 5 phút, lần kiểm tra sau tải lại. Cập nhật không chủ động đóng phiên điều khiển.

## Phát hành

1. Trên máy build, dùng `scripts/Publish-DesktopFeed.ps1` với `-Installer` là đường dẫn bộ cài đã kiểm thử, `-StageDirectory` là thư mục chứa đúng tệp ứng dụng dùng để tạo bộ cài và `-OutputDirectory` là thư mục phát hành mới. Thư mục có bộ cài, ZIP ứng dụng, `zip.txt`, `latest.txt`, `install.sig` và `Publish-ViewerUpdates.ps1`. Không đưa khóa riêng lên máy 166.
2. Nén sáu tệp, kiểm tra SHA-256 của gói sau khi chuyển sang 166 và giải nén trong thư mục mới. Chạy `.\Publish-ViewerUpdates.ps1 -ValidatePackage` để kiểm tra gói và xem nội dung XML dự kiến. Chạy `.\Publish-ViewerUpdates.ps1` để xem kế hoạch IIS.
3. Khi đã duyệt kế hoạch, chạy `.\Publish-ViewerUpdates.ps1 -Apply` và nhập `PUBLISH`. Lần đầu thêm quy tắc IIS có thể làm gián đoạn kết nối, nên chọn lúc không có phiên. Ghi lại vị trí bản sao lưu. Không thay backend signaling. Mỗi API ánh xạ tới một tệp XML do công cụ phát hành tạo từ gói đã ký. Không có API ghi cấu hình qua Internet.
4. Kiểm tra trên HTTPS sau phát hành, thay số phiên bản mẫu bằng bản vừa phát hành.

```powershell
$base='https://3tview.ezsoft.vn'
$revision=120
$ErrorActionPreference='Stop'
if ((Invoke-RestMethod "$base/health" -TimeoutSec 10).status -ne 'ok') {throw 'Health failed'}
$manifest=(Invoke-WebRequest "$base/updates/latest.txt" -UseBasicParsing).Content.Trim()
if ($manifest.Split('|')[1] -ne "$revision") {throw 'Unexpected release'}
foreach ($method in @('Force_Download','Update_Check')) {
    [xml]$xml=(Invoke-WebRequest "$base/api/Plugin/$method" -UseBasicParsing).Content
    $mode=if ($method -eq 'Force_Download') {'2'} else {'0'}
    if ($xml.item.zipManifest -cne (Get-Content -LiteralPath '.\zip.txt' -Raw).Trim()) {throw 'ZIP metadata mismatch'}
    if ($xml.item.version -ne "1.0.0.$revision" -or $xml.item.mandatory.mode -ne $mode -or
        $xml.item.manifest -cne $manifest -or
        $xml.item.url -cne "$base/updates/3TViewer-Setup-preview$revision.exe") {throw "Invalid $method"}
}
$download=Join-Path $env:TEMP ([IO.Path]::GetRandomFileName())
try {
    Invoke-WebRequest "$base/updates/3TViewer-Setup-preview$revision.exe" -UseBasicParsing -OutFile $download
    if ((Get-FileHash -LiteralPath $download).Hash -ne $manifest.Split('|')[3]) {throw 'Hash mismatch'}
    Invoke-WebRequest "$base/updates/3TViewer-Update-preview$revision.zip" -UseBasicParsing -OutFile $download
    if ((Get-FileHash -LiteralPath $download).Hash -ne $xml.item.zipManifest.Split('|')[3]) {throw 'ZIP hash mismatch'}
} finally {
    if (Test-Path -LiteralPath $download) {Remove-Item -LiteralPath $download}
}
```

Đối chiếu mã SHA-256 với bộ cài gốc. Trên một máy thử, kiểm tra nâng cấp từ bản cũ qua `latest.txt`. Sau đó dùng hai phiên bản có API mới để thử riêng kiểm tra thủ công, tải khi rảnh, mở phiên lúc đang tải, cài khi thoát và khởi động lại. Kiểm tra số phiên bản sau khi cài. HTTP 200 chưa chứng minh quá trình cài đặt thành công.
