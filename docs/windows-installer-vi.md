# Bộ cài 3TViewer cho Windows x86 và x64

Tùy chọn `-Universal` đóng gói hai bộ tệp độc lập trong một EXE. Inno Setup kiểm tra kiến trúc **hệ điều hành**. Windows x64 chọn toàn bộ bộ tệp x64 kể cả khi chạy Setup từ tiến trình 32-bit. Windows x86 chọn bộ tệp x86. Mỗi bộ có sẵn WPF, .NET, trình kết nối và thư viện âm thanh. Giữ nguyên mã cài đặt, đường dẫn theo người dùng và tùy chọn mở ứng dụng sau khi cài.

Mốc tối thiểu của bộ cài hai kiến trúc là Windows 10 build 17763. Bộ cài thử nghiệm ba nhánh bên dưới bổ sung Windows 7 SP1. Không có bản cho ARM64, Windows 8 hay 8.1.

## Đóng gói

Chuẩn bị các phụ thuộc đã ghim của dự án, .NET SDK 10, Inno Setup 6.3 trở lên và môi trường MSVC có cả x86 lẫn x64. Giữ nguyên quy trình dựng phần mạng x64 và ChatDevices.dll x64 của dự án. Với các thư mục x64 đã dựng sẵn, chạy từ thư mục gốc trong PowerShell.

```powershell
& .\scripts\build-network.ps1 -X86 -Test
& .\scripts\build-release.ps1 -Universal -SkipNativeBuild -SkipPortable -ServiceProfile .\desktop\ThreeTView.Desktop\server166.production.json
```

Nếu dùng Ninja, chạy lệnh dựng x86 trong môi trường MSVC x86 với `-Generator Ninja`, đặt `SDK` và `SDKV` trỏ tới Windows SDK có cppwinrt. Dùng cùng trình tạo CMake cho các lần dựng tiếp theo. Thư mục đầu ra có hậu tố `-universal`. Tệp `release-manifest.json` chứa danh sách SHA-256 riêng trong `payload` và `payloadX86`.

## Kiểm tra

Chạy `scripts/test-universal-installer.ps1 -ReleaseDir <thư mục phát hành>` trên Windows x64. Bài thử biên dịch lại phần chọn tệp của Setup trong một trình giải nén độc lập, mô phỏng nhánh x86, kiểm tra từng SHA-256, mở chế độ kiểm tra khởi động và thử lời gọi âm thanh với thiết bị rỗng. Hai tiến trình thật kiểm tra việc từ chối gói cập nhật sai kiến trúc. Không ghi đè ứng dụng đã cài.

Trước khi phổ biến rộng, kiểm tra cài mới, nâng cấp, gỡ cài đặt và phiên có hình, tiếng trên Windows 10 x86, Windows 10 x64 và Windows 11 x64. Chạy x86 trên WOW64 chưa kiểm chứng máy Windows 32-bit.

## Cập nhật

Kênh x64 giữ nguyên. Nhánh x86 chỉ kiểm tra `/updates/win-x86/Update_Check.xml` và các gói trong cùng thư mục. Tên miền chữ ký là `3TViewer-win-x86-preview-v1` và `3TViewer-win-x86-zip-v1`. Phải chuẩn bị và ký riêng gói ZIP x86 trước khi phát hành kênh này. Nếu thiếu kênh, máy x86 bỏ qua cập nhật. Việc tạo EXE trên máy dựng không thay đổi máy 166.

## Nhánh thử nghiệm Windows 7 SP1

Xem [hướng dẫn bộ cài thử nghiệm ba nhánh](windows7-preview-vi.md). Trên Windows 7 SP1, Setup dùng ứng dụng x86 chạy trên .NET Framework 4.8. Trên Windows 10 và 11, Setup giữ bộ tệp hiện đại đúng kiến trúc. Chạy riêng [công cụ kiểm tra](windows7-check-vi.md) khi chỉ cần kiểm tra thành phần máy.
