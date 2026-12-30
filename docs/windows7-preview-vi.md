# 3TViewer thử nghiệm cho Windows 7 SP1, Windows 10 và Windows 11

## Chạy thử

Chọn thư mục **Windows 7 SP1** cho Windows 7 SP1 32 hoặc 64 bit. Chọn **Windows 10-11** cho Windows 10 từ bản 1809 hoặc Windows 11 x64. Chạy bộ cài bằng tài khoản Windows sẽ dùng 3TViewer. Không bật chế độ tương thích của Windows cho Setup.

Windows 7 dùng ứng dụng 32 bit trên cả hai kiến trúc. Bộ cài Windows 10 và 11 tự chọn kiến trúc. Nếu Windows 7 thiếu .NET Framework 4.8, cài thành phần này từ Microsoft trước khi chạy lại Setup. Bản Windows 7 cần cập nhật thủ công bằng đúng gói Windows 7.

Trên trang **Tùy chọn cài đặt**, bấm nút cờ bên trái ô tạo lối tắt. Chọn **Tiếng Việt**, **English**, **简体中文**, **繁體中文**, **한국어** hoặc **日本語** trong danh sách xổ xuống. Dấu tích xanh cho biết ngôn ngữ đang chọn. Khi nâng cấp, ngôn ngữ cũ được chọn sẵn. Bạn có thể chọn lại ở đây hoặc dùng nút hình lá cờ cạnh nút Cài đặt trong ứng dụng.

| Hệ điều hành | Bộ tệp | Điều kiện |
| --- | --- | --- |
| Windows 7 SP1 x86 hoặc x64 | win7-x86 | Cần [.NET Framework 4.8](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-7) và Media Foundation có mã H.264 |
| Windows 10 từ 1809 | win-x86 hoặc win-x64 | Dùng đúng kiến trúc Windows |
| Windows 11 x64 | win-x64 | Giữ nguyên bộ tệp x64 |

Windows 7 chưa cài SP1, Windows 8, 8.1, Windows 10 trước 1809 và ARM64 nằm ngoài phạm vi. Setup chạy theo người dùng và giữ mã nhận dạng bộ cài hiện tại. Thử trên máy không có phiên cần giữ vì nâng cấp tại chỗ có thể yêu cầu đóng ứng dụng. Bản thử chưa ký số, chưa được phát hành qua máy chủ.

Trên Win7, mở **3TViewer – Kiểm tra tương thích** từ menu Start nếu muốn kiểm tra trước khi nhận hỗ trợ. Hàng **Khởi động thành phần kết nối** chạy đúng tiến trình native với cấu hình trống, đòi hỏi tiến trình phải trả đúng lỗi thiếu cấu hình. Thử nghiệm này phát hiện tình trạng không nạp được thư viện ngay lúc khởi động. Nút **Kiểm tra máy chủ** chỉ kiểm tra HTTPS và WSS. Không gửi ID, mật khẩu hoặc tệp cấu hình khi báo kết quả.

Để thử một phiên thực tế, mở ứng dụng từ lối tắt 3TViewer trên hai máy do bạn quản lý. Bắt đầu với một phiên chỉ xem đã cho phép. Kiểm tra chuyển động, F11, vị trí con trỏ và khả năng khôi phục hình sau khi thu nhỏ cửa sổ. Thử riêng chiều ngược lại, âm thanh, quyền điều khiển, tệp và dừng phiên. Kiểm tra khi qua hai mốc gia hạn và khi mạng gián đoạn ngắn. Không dùng bản thử cho diện rộng khi chưa xác minh trên Win7 thật.

## Khác biệt của nhánh Windows 7

- Giao diện WPF dùng .NET Framework 4.8. Đường báo hiệu dùng TLS 1.2 và WebSocket trong ứng dụng WPF, giữ xác minh tên máy chủ, chuỗi chứng chỉ và mã ghim. Tiến trình truyền hình giao tiếp riêng với ứng dụng cùng người dùng, kiểm tra PID hai chiều. Cấu hình CA thử nghiệm riêng không được hỗ trợ.
- Hình ảnh dùng GDI trên màn hình đã cho phép và H.264 phần mềm. Chỉ lấy hình trên desktop tương tác Default. Chế độ này có thể tốn CPU hơn bản Windows mới. Giữ kiểm tra quyền và thời hạn phiên ở lớp truyền tải chung.
- Dùng P2P và TURN UDP theo cấu hình của máy chủ. Nhánh này chưa dùng TURN TLS. Mạng chặn UDP có thể không thiết lập được đường truyền. Âm thanh dùng đường WASAPI thông thường, chưa tách được âm thanh theo tiến trình như trên Windows mới.
- Không dùng bộ tự cập nhật .NET 10 cho nhánh Win7. Khi nâng cấp Win7 cần chạy bộ cài phù hợp. Không sửa đổi các kênh cập nhật x86 và x64 hiện có.

## Dựng lại

Dùng môi trường MSVC x86, CMake, Ninja, .NET SDK 10, Inno Setup 6 hỗ trợ Win7 SP1 và các phụ thuộc đã ghim. Chuẩn bị [bản hai kiến trúc](windows-installer-vi.md) cùng phiên bản trước, gồm thư mục portable, win-x86 và release-manifest.json. Dùng thư viện Mbed TLS x86 đã dựng theo cấu hình của dự án.

```powershell
$modern = (Resolve-Path '.\build\universal\dual-01\3TViewer-1.0.0-preview.161-universal').Path
& .\scripts\build-win7-check.ps1 -ModernRelease $modern -Win7Only
```

Giữ bộ cài Windows 10 và 11 trong thư mục `$modern`. Lệnh trên tạo riêng bộ cài Windows 7 và in đường dẫn SETUP cùng SHA256. Có thể chỉ định đường dẫn thư viện bằng tham số `-MbedX86`. Khi bỏ cả `-ModernRelease` và `-Win7Only`, lệnh chỉ tạo công cụ chẩn đoán. Để dựng lại bộ cài chung ba hệ điều hành, bỏ `-Win7Only` và dùng `-ModernRelease $modern` trong cả lệnh dựng lẫn lệnh kiểm tra Windows 7.

```powershell
$preview = (Get-ChildItem '.\build\win7\package-*\preview-manifest.json' |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1).DirectoryName
& .\scripts\test-win7-preview.ps1 -Win7Only -Preview $preview
& .\scripts\test-universal-installer.ps1 -ReleaseDir $modern
```

Kiểm tra SHA-256 của Setup và biên dịch riêng quy tắc chọn tệp với năm tình huống mô phỏng. So sánh mọi tệp đã giải nén rồi chạy tự kiểm tra trong các thư mục cách ly. Phép thử không cài đè, tạo lối tắt hay đăng ký phiên. Kết quả trên WOW64 không chứng minh máy Windows 7 hay Windows 32-bit thật hoạt động đầy đủ.
