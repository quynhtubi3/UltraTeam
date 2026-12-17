# Đổi tên sản phẩm thành 3TView

Ngày: 03/11/2026. Checkpoint trước đổi tên: `3tview-before-rename-e317c73`.

## Tên mới

- Sản phẩm/giao diện/publisher: **3TView**.
- Ứng dụng Windows: `3TView.exe`; bộ cài: `3TView-Setup.exe`.
- Engine và công cụ: `3TView.Network.exe`, `3TView.MediaProbe.exe`,
  `3TView.NetworkTests.exe`, `3TView.ResourceProbe.exe`.
- Phiên bản: `1.0.0-preview.2`; file version `1.0.0.1`.
- Project/namespace C#: `ThreeTView.Desktop`, `ThreeTView.Signaling`,
  `ThreeTView.Endpoint`; C# không cho định danh bắt đầu bằng chữ số.
- Cấu hình triển khai mẫu dùng tên tệp/service `3tview-*`. Không thay đổi
  dịch vụ, DNS, chứng chỉ, firewall hay website trên server thật trong bước này.

## Build và test

```powershell
powershell -NoProfile -File scripts/build-desktop.ps1 -Generator 'Visual Studio 17 2022' -FetchDependencies -Test
```

Khi dependencies/toolchain đã có trên máy hiện tại:

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/network --config Release --parallel 2
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
```

Không đổi execution policy toàn máy chỉ để chạy script. Dùng chính sách được chủ
máy chấp thuận. Giữ build/kiểm thử GPU/benchmark tuần tự khi đo hiệu suất.

## Tương thích nâng cấp

Tên hiển thị được đổi; không đổi tùy tiện các chuỗi đã tham gia mật mã:

- Giữ `NovaRemote.identity.v1` làm entropy DPAPI, để đọc khóa thiết bị cũ.
- Giữ domain `NovaRemote.Desktop.Enroll.v1` và `NovaRemote.Endpoint.v1` để chữ ký
  enrollment/endpoint không bị vô hiệu chỉ do đổi thương hiệu.
- Giữ định dạng protocol, permission và label data channel cũ.
- Giữ AppId của bộ cài để nhận diện cùng sản phẩm khi nâng cấp.
- Cài mới dùng `%LOCALAPPDATA%\3TView`. Nếu đã có identity/cấu hình cũ và chưa có
  hồ sơ 3TView, ứng dụng dùng lại `%LOCALAPPDATA%\NovaRemote` tại chỗ. Không sao
  chép private key, không xóa hoặc ghi đè hồ sơ 3TView đã có.
- Mutex theo hồ sơ giữ tiền tố tương thích, ngăn hai thương hiệu cùng dùng một
  danh tính đồng thời. Tham số `--diagnostic-profile` vẫn tạo hồ sơ riêng khi yêu cầu.
- Biến cấu hình `NOVA_SIGNAL_CONFIG` và các định danh native nội bộ vẫn được giữ
  tương thích; đây không phải tên hiển thị sản phẩm.

Các báo cáo lịch sử trong `artifacts/` và bản ZIP đã bàn giao trước đây giữ tên
NovaRemote cùng hash gốc. Không đổi nhãn/đường dẫn bên trong báo cáo đo cũ rồi
trình bày như kết quả đo của 3TView. Dùng các đường dẫn project mới ở trên để build.

Đổi tên không đóng các gate còn mở: hardware codec, LAN/Internet vật lý, retention
WinHTTP/WebIO, ký số và vận hành thương mại. Không có phép đo FPS mới từ việc đổi tên.
