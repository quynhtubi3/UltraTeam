# Kiểm tra 3TViewer trên Windows 7 SP1

Mục tiêu đầu tiên là Windows 7 SP1 32-bit có [.NET Framework 4.8](https://learn.microsoft.com/en-us/dotnet/framework/install/on-windows-7). Tiến trình x86 cũng chạy được dưới WOW64 để đối chiếu. Công cụ này chỉ kiểm tra thành phần máy. Để mở phiên, xem [bộ cài thử nghiệm ba nhánh](windows7-preview-vi.md).

## Chạy kiểm tra

1. Chép `3TViewer-KiemTra-Win7-SP1-x86.exe` sang máy cần thử và mở bằng tài khoản thông thường. Tệp thử nghiệm chưa ký số. Đối chiếu SHA-256 với máy dựng trước khi chạy.
2. Chờ bốn dòng đầu có kết quả. Công cụ dựng giao diện trong bộ nhớ, thử chữ ký với danh tính tạm, kiểm tra kênh nội bộ rồi xử lý video mẫu.
3. Nếu có mạng, bấm **Kiểm tra máy chủ** để kiểm tra riêng HTTPS và WebSocket tới máy chủ 3TViewer. Công cụ không đăng ký thiết bị, gửi ID hay mật khẩu, mở phiên, đọc màn hình, thu âm hoặc gửi thao tác.
4. Bấm **Sao chép kết quả**. Nội dung gồm phiên bản Windows, kiến trúc, các kết quả kiểm tra và số khung hình mẫu. Đóng cửa sổ để trình chạy dọn thư mục tạm. Bản 3TViewer đã cài giữ nguyên.

Nếu Windows báo thiếu .NET, kiểm tra Service Pack và bản .NET đã cài trước khi thử lại. Lỗi MEDIA_EXIT cần đối chiếu thành phần Media Foundation và bộ mã H.264. Lỗi HTTPS hoặc WSS cần kiểm tra ngày giờ, cập nhật chứng chỉ gốc và kết nối mạng. Giữ nguyên kiểm tra chứng chỉ và TLS.

## Dựng và kiểm thử

Từ thư mục gốc trên máy dựng Windows x64, dùng PowerShell đã nạp môi trường MSVC x86 với Windows SDK, CMake, Ninja, .NET SDK 10 và Inno Setup 6 có hỗ trợ Windows 7 SP1.

```powershell
& .\scripts\build-win7-check.ps1
```

Thêm `-CheckPublic` để thử hai điểm kết nối công khai. Mặc định các bài kiểm tra dùng dữ liệu cục bộ. NuGet cần mạng nếu máy chưa có các gói phụ thuộc. Script dựng riêng từng lần vào `build\win7\package-…`, chạy tự kiểm tra trên cả bộ tệp và EXE đóng gói, sau đó in đường dẫn và SHA-256.

Bài thử H.264 kiểm tra đường đi từ bitmap GDI trong bộ nhớ qua NV12, mã hóa, giải mã và vẽ lại trên bitmap thứ hai. Kiểm tra độ sáng, màu và hướng ảnh. Bộ mã có thể giữ lại vài khung cuối. Điều kiện đạt của phép thử tương thích là giải mã được ít nhất 30 trong 90 khung, gồm ít nhất 10 sáng và 10 tối, mọi khung đã giải mã phải đúng hai vùng màu. Dùng số thực tế trong kết quả để so sánh giữa các máy. Phép thử không đo FPS hay độ trễ phiên.

## Phạm vi kiểm tra

- Xác minh trên Windows 7 SP1 32-bit. Kiểm thử cả trường hợp thiếu thành phần hệ thống và cấu hình DPI khác nhau.
- Bộ cài thử nghiệm sử dụng GDI vì [DuplicateOutput không hoạt động trên Windows 7](https://learn.microsoft.com/en-us/windows/win32/api/dxgi1_2/nf-dxgi1_2-idxgioutput1-duplicateoutput). Công cụ kiểm tra chỉ dùng ảnh mẫu.
- Phải thử chuyển đường truyền, gia hạn, thu hồi, âm thanh, nhập liệu, chat và gửi nhận tệp trên hai máy. Không đưa công cụ kiểm tra lên kênh cập nhật của khách hàng.
