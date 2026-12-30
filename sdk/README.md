# 3TViewer SDK cho Windows x64

Gói thử nghiệm dùng .NET Core 3.1.32 Windows Desktop Runtime. Mỗi ứng dụng gọi một tiến trình 3TViewer riêng. Bản 3TViewer mở trực tiếp vẫn dùng hồ sơ và trình cập nhật cũ.

## Chạy nhanh

1. Giải nén nguyên gói vào thư mục riêng. Chạy `demo/ViewerPlugin.exe` (WinForms) hoặc `demo/ViewerWpf.exe` (WPF). Các nút bên dưới mô tả mẫu WinForms.
2. Chọn **Cửa sổ riêng**, **Toàn bộ** hoặc **Chỉ Viewer**. Khi khởi tạo, desktop có thể đăng ký thiết bị với máy chủ đã cấu hình. Nút **ID của tôi** mở màn hình kết nối gốc.
3. Nhập ID và PIN của đối tác rồi bấm **Kết nối**. Sau khi có phiên, chọn phiên trong danh sách để xem, mở chat, chụp ảnh, chuyển F11 hoặc ngắt riêng. Dùng giao diện gốc để gửi tệp, quản lý nhiều máy và nhận hỗ trợ.
4. Đóng ứng dụng mẫu để dọn các phiên của plugin. Có thể chạy `demo/runtime/3TViewer.exe` trực tiếp như bản độc lập.

## Tích hợp

Thêm thư mục `packages` làm nguồn NuGet cục bộ và cài `ThreeTViewer.Sdk` cho WinForms hoặc `ThreeTViewer.Wpf` cho WPF. Dùng phiên bản trong gói. Đặt TargetFramework là `netcoreapp3.1`, PlatformTarget là `x64`. Sao chép **toàn bộ** `demo/runtime` bên cạnh EXE của ứng dụng, giữ nguyên engine, tài nguyên và giấy phép. Không trộn DLL và runtime của các bản khác nhau. Chỉ chạy runtime từ thư mục cài đặt đáng tin cậy.

### WinForms

```csharp
using ThreeTViewer.Sdk;

// Giữ client ở cấp Form trong suốt vòng đời plugin.
var path = Path.Combine(AppContext.BaseDirectory, "runtime", "3TViewer.exe");
client = await ViewerClient.OpenAsync(path);
await client.StartAsync(ViewerMode.Workspace, panel.Handle);

// Trong sự kiện bấm nút của người dùng
await client.ConnectAsync(id.Text, pin.Text);
pin.Clear();
```

Xem `examples/ViewerPlugin/Program.cs` để quản lý đóng Form bất đồng bộ và cập nhật trạng thái. Khi chạy lại mẫu từ mã nguồn, truyền đường dẫn tuyệt đối của 3TViewer.exe làm đối số đầu tiên hoặc sao chép runtime vào output.

### WPF

Bật cả `UseWPF` và `UseWindowsForms` trong csproj. Dùng namespace `xmlns:tv="clr-namespace:ThreeTViewer.Wpf;assembly=ThreeTViewer.Wpf"` trên Window.

```xml
<tv:ViewerPanel x:Name="Remote" MinWidth="680" MinHeight="520" />
```

```csharp
// Gọi một lần khi panel đã Loaded. Dùng luồng UI.
await Remote.StartAsync(path, ViewerMode.Workspace);
await Remote.SetModeAsync(ViewerMode.Video);
var state = await Remote.Client!.GetStateAsync();
// Khi đóng, chờ hoàn tất trước khi hủy cửa sổ chủ.
await Remote.DisposeAsync();
```

Đăng ký `ViewFailed` để nhận lỗi khi panel tái tạo HWND. Không dùng Wait hoặc Result trên luồng UI. Khi chỉ đổi tab, giữ panel và client. Với WinForms, gọi SetViewAsync lại nếu handle được tạo lại.

## Hành vi API

- `OpenAsync` bắt tay với runtime. `StartAsync` khởi tạo một lần. `SetViewAsync` đổi cách hiển thị. Separate không cần panel.
- `GetStateAsync` trả ID cục bộ, trạng thái, CanConnect, Online, Hosting, Pending và Sessions. Có thể đọc mỗi giây. Chỉ dùng SessionInfo.Id trong vòng đời phiên đó.
- `ConnectAsync` gửi yêu cầu từ thao tác rõ ràng của người dùng. Kết quả tức thời là trạng thái sau khi tiếp nhận lệnh. Theo dõi Presenting để biết đã có hình ảnh. Không tự động thử lại PIN.
- `SelectAsync`, `ShowChatAsync`, `ToggleFullscreenAsync`, `CaptureAsync`, `DisconnectAsync` nhận ID phiên. Capture dùng thư mục và thông báo của Viewer. `DisconnectAllAsync` yêu cầu dừng các phiên, kể cả phía nhận khi lệnh dừng khả dụng.
- `ShowConnectionAsync` và `ShowSettingsAsync` mở giao diện gốc. Phê duyệt, chọn tập tin, xác nhận nhận tệp và các thao tác nâng cao do người dùng thực hiện ở đây hoặc trong Viewer/chat. SDK không trả PIN máy chủ, nội dung chat hay dữ liệu video thô.
- Khi pipe đóng hoặc hết thời gian, hủy client bằng `DisposeAsync` và tạo lại khi người dùng yêu cầu. Không tái gửi lệnh chưa biết kết quả. Không ghi PIN vào log hoặc dòng lệnh.
- Profile plugin ở `%LOCALAPPDATA%/3TViewer.SDK/<hash>` theo đường dẫn EXE chủ. Mỗi đường dẫn có một runtime tại một thời điểm. Dùng apphost EXE riêng cho từng sản phẩm, vì chạy qua dotnet.exe dùng chung định danh. Không sao chép hồ sơ vào bộ cài. Khi cập nhật plugin phải đóng runtime rồi thay đồng bộ các tệp.

## Giới hạn cần kiểm tra khi tích hợp

Workspace căn giữa cửa sổ kết nối kích thước gốc và đặt Viewer theo vùng panel. Video ẩn cửa sổ kết nối và thanh tab Viewer. Đây là cửa sổ WPF nổi có owner, đồng bộ vị trí theo HWND của panel. Không dùng SetParent với bề mặt video đang chạy. Cửa sổ có thể phủ lên lớp giao diện khác, không bị cắt theo ScrollViewer hoặc các vùng che một phần. Dành riêng một panel hiển thị trọn vẹn. Chat, hộp thoại, cửa sổ phụ và toàn màn hình hoạt động riêng. Chọn Workspace để truy cập lại thanh công cụ đầy đủ.

Kiểm tra trên hai máy được phép trước khi phát hành, gồm xác nhận và từ chối phiên, chuyển tab khi giữ phím, DPI khác nhau, F11, mất mạng, chat, nhận/hủy tệp và đóng ứng dụng chủ giữa phiên. Bài kiểm tra offline không chứng minh các tình huống này.

## Build trong kho nguồn

Chạy `./scripts/build-sdk.ps1 -BuildNative` trong PowerShell với .NET 10 SDK, Git, Python, Visual Studio 2022 C++ và Windows SDK có C++/WinRT. Nếu đã build engine Release thì bỏ -BuildNative. Script tạo thư mục mới và ZIP dưới build/sdk. Kiểm thử không đăng ký thiết bị bằng `dotnet demo/ViewerPlugin.dll demo/runtime/3TViewer.exe --offline-test` từ thư mục giải nén.