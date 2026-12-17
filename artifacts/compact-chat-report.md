# Thanh chat nhỏ gọn — 2026-11-18

## Phạm vi và checkpoint

Tiếp tục source `92a6e4c`, giữ mốc `3tview-before-compact-chat-92a6e4c` trước khi sửa.
Commit chứa báo cáo này là checkpoint mới của phần chat. Không triển khai lên 166,
không đổi cấu hình dịch vụ, firewall, trust store, password, quota hoặc quyền điều khiển.
Không đổi C++, DXGI, H.264, libdatachannel hay wire protocol. `NativeEngine.cs`
là lớp C# đọc owner IPC, không phải media engine C++.

Source vẫn mang version preview.40; **chưa tạo/cập nhật bộ cài hoặc portable**.
Các gói preview.40 cũ không chứa giao diện này. Thay đổi có sẵn trong build WPF
Release ở `desktop/ThreeTView.Desktop/bin/Release/net10.0-windows/`.
Không sao chép riêng DLL/EXE này thay cho bộ phát hành WPF + native được kiểm tra.

Giữ nguyên thay đổi có sẵn trong `scripts/desktop-local-e2e.ps1` và thư mục
`artifacts/release40/`; chúng không thuộc commit chat và không bị xóa/ghi đè.

## Đã triển khai

- Một workspace chat cho các phiên incoming và outgoing, thay nhiều popup riêng.
  MainWindow sở hữu workspace; Viewer chỉ mượn dock và gắn vị trí cửa sổ.
  Chọn người nhận không chọn tab video, không cấp quyền input hay file.
- Rộng 290, cao mặc định 380 DIP; đổi cao 335–600 bằng mép dưới; kéo tiêu đề để
  đặt nổi. Ưu tiên khoảng trống sát phải Viewer. Khi thiếu chỗ dùng cạnh phải
  chồng lên video, **không resize/reparent HWND video**. Clamp theo monitor work area.
- Thu gọn 34 × 100 DIP, có unread badge. Ghim, thu gọn và X đóng chat về tab;
  chỉ nút ngắt rõ ràng mới gọi disconnect. Các nút ngắt ở màn hình chính/Viewer
  và cơ chế thu hồi vẫn giữ nguyên. Nút `Dừng chia sẻ` của Host chính vẫn là stop-all
  theo MainViewModel hiện có; các participant bổ sung có nút ngắt riêng.
- Chọn hàng máy để chat riêng, bản nháp độc lập. `Tất cả` chỉ gửi văn bản khi người
  dùng chọn rõ; chụp người nhận + generation trước lần await đầu tiên, không
  chuyển tiếp lịch sử riêng và không chuyển yêu cầu sang phiên thay thế.
  Trạng thái từng máy dựa trên native sent/ACK, không dựa vào việc ghi xong owner pipe.
- Dòng tin nhỏ, bên trái đối tác/bên phải bản thân, tên máy, giờ và ACK. Tin/file
  chung một timeline theo thứ tự đến; progress cập nhật đúng card. Vẫn giữ theo
  cuối khi đang ở cuối, giữ vị trí khi đọc cũ và nút về tin mới.
- Ô nhập một dòng, Enter gửi, placeholder F1, kẹp giấy. F1 ở video đang có quyền
  điều khiển được giữ cho remote; mở chat cục bộ sẽ focus composer và giải phóng
  input của Viewer đang chọn qua cơ chế cũ.
- Chọn file → preview tên/kích thước → xác nhận/hủy; không có offer trước xác nhận.
  Giữ cảnh báo executable, người nhận tự chọn thư mục, xác nhận overwrite và
  native SHA256. Đổi người nhận/generation trong modal không được gửi sang máy mới.
  File `Done` chỉ từ native complete; không báo xong vì progress đạt 100%.
- Mỗi timeline 200 mục, 8 archive chỉ đọc, 50 tin broadcast, queue file tối đa 32.
  Archive chỉ trong RAM, giữ nội dung theo phiên cũ; bỏ path, delegate engine và
  lệnh nhận/hủy/mở thư mục. Đóng ứng dụng bỏ workspace; không thêm database/log chat.
  Không cam kết xóa vật lý pagefile/crash dump của Windows.
- Bổ sung hàng rào `chatEpoch` cho `chat-delivered` trong owner reader. ACK cũ không
  được xác nhận sequence trùng ở phiên mới. Không thêm I/O chờ vào owner reader.
- Chặn lỗi async của lần gửi file/tin cũ tác động queue/lần gửi mới sau reset.
  Loại đăng ký nhận file trùng từ panel legacy bị ẩn; dọn dock ở cả đường Closed.

## Build, test và bằng chứng

| Nhóm | Kết quả thực hiện | Phạm vi |
|---|---|---|
| WPF Release build | PASS, 0 warning / 0 error ở build sản phẩm cuối | .NET 10 Windows x64 |
| Native CTest | PASS 25/25, 34,61 s | Contracts, codec/recovery, DXGI GPU, input, chat/file, SRTP |
| Signaling | PASS 233/233, 46 s | Bộ server hiện có; source server không sửa |
| Desktop | PASS 185/185, 20 s ở lượt cuối | 175 hồi quy cũ + 10 kiểm thử model/owner mới; UI checks nằm trong SharingWindowTests |
| UI controls / automation | PASS | Open/collapse/close không disconnect, bounds anchor giữ nguyên, 12 vòng Viewer, tab HWND, người nhận, All, file preview cancel/confirm/rebind |
| Chat hai chiều | PASS cục bộ | UI Automation → native fixture → ICE/DTLS/SCTP thật; tiếng Việt/emoji, Enter, giới hạn, disconnect |
| Chat/file SCTP native | PASS cục bộ | 3 vòng chat, ACK/replay/permission; file 300.000 byte đi, 90.000 byte về, SHA256 và bytes match |
| File 64 MiB | PASS cục bộ | FileBridge trên SCTP thật; 64 MiB đi, 90.000 byte về; so sánh bytes và SHA256 |
| Hủy/stall/checksum/path/expiry file | PASS contract | Bridge giả lập kết nối, đọc/ghi file thật; không phải mất mạng Internet thật |
| Theme | PASS UI rendering Sáng/Tối | Đã xem ảnh render WPF thực tế, dữ liệu fixture |
| Scale 100/125/150/200% | PASS bitmap renders | Không phải qualification chuyển monitor/mixed DPI thật |
| Hai máy + file/hủy/mất mạng từ dock mới | UNVERIFIED | Chưa có lượt operator ở hai máy trong nhiệm vụ này |
| Input thủ công và video/performance khi chat nhiều máy | UNVERIFIED | Không gọi SendInput/chấp thuận Host tự động; không đo FPS/latency mới |
| Soak/memory và per-monitor DPI thật | UNVERIFIED | Không suy ra ổn định dài hạn từ UI loops |

Tổng ba bộ regression cuối: **443/443 PASS**. Build test vẫn có cảnh báo CS4014
có sẵn ở `FocusBurstTests.cs:69`; build sản phẩm cuối không có warning.

Lượt đầu đã phát hiện và sửa binding All chồng private panel, cleanup dock khi đóng
shell và các chuỗi Unicode. Timeout fixture cũ là do hộp preview file mới đang chờ
xác nhận: test được cập nhật chỉ điều khiển modal của file fixture, gồm Hủy và đổi
recipient khi modal mở. Không bỏ preview để làm test qua. TRX thất bại được giữ
cùng kết quả cuối; `desktop-final-compact.trx` là kết quả source cuối.

File benchmark native (không qua UI, không có video): 67.108.864 byte,
MTU 1400; transfer 5,491 s = 11,7 MiB/s; tổng 12,476 s kể cả tạo/so sánh file,
5,1 MiB/s theo tổng thời gian. CPU 23,188 s = 185,9% **một core**, không phải phần
trăm toàn máy; peak working set của cả harness 159,2 MiB. Không dùng số này làm
benchmark phần mềm hai máy hoặc đánh giá độ mượt video.

Raw evidence (gitignored, giữ trên máy phát triển):

- `artifacts/desktop/compact-chat-tests/desktop-final-compact.trx`
- `artifacts/desktop/compact-chat-tests/server-final.trx`
- `artifacts/desktop/compact-chat-tests/native-ctest.log`
- `artifacts/desktop/compact-chat-tests/native-last-test.log`
- `artifacts/desktop/compact-chat-tests/file-sctp-64mib.log`
- `artifacts/desktop/compact-chat-tests/ui/` — 10 PNG + mô tả phạm vi.

## Ảnh giao diện

Ảnh từ production WPF controls, **văn bản và trạng thái file là dữ liệu fixture**.
Không phải ảnh phiên remote hoặc bằng chứng file gửi thật từ UI.

- [Hội thoại Sáng](desktop/compact-chat-tests/ui/transcript-light.png)
- [Hội thoại Tối](desktop/compact-chat-tests/ui/transcript-dark.png)
- [Timeline file](desktop/compact-chat-tests/ui/chat-light-100.png)
- [Render 200%](desktop/compact-chat-tests/ui/chat-dark-200.png)

## File thay đổi

| File trong repository | Mục đích |
|---|---|
| `desktop/ThreeTView.Desktop/MainWindow.xaml.cs` | Sở hữu workspace/dock chung, nối incoming/outgoing, cleanup |
| `desktop/ThreeTView.Desktop/Services/NativeEngine.cs` | Fence ACK chat theo epoch |
| `desktop/ThreeTView.Desktop/ViewModels/ChatViewModel.cs` | Timeline chung, generation, send/ACK, snapshot chỉ đọc |
| `desktop/ThreeTView.Desktop/ViewModels/ChatWorkspaceViewModel.cs` (mới) | Người nhận, fanout rõ ràng, archive bounded |
| `desktop/ThreeTView.Desktop/ViewModels/FileTransferViewModel.cs` | Queue bounded, snapshot bỏ path/actions, async fence |
| `desktop/ThreeTView.Desktop/Views/ChatPanel.xaml` và `.xaml.cs` | Tin/file nhỏ gọn, scroll, composer và preview fence |
| `desktop/ThreeTView.Desktop/Views/ChatWorkspacePanel.xaml` và `.xaml.cs` (mới) | Danh sách máy + giao diện All |
| `desktop/ThreeTView.Desktop/Views/FileOfferPreviewWindow.cs` (mới) | Xác nhận file trước offer |
| `desktop/ThreeTView.Desktop/Views/SharingWindow.xaml` và `.xaml.cs` | Dock 290 DIP, collapse/close/pin/resize/placement |
| `desktop/ThreeTView.Desktop/Views/ViewerWindow.xaml.cs` | Mượn dock, chọn chat độc lập, F1 không chiếm remote input |
| `desktop/ThreeTView.Desktop.Tests/ChatWorkspaceTests.cs` (mới) | 9 tests routing, archive, queue, async/ACK |
| `desktop/ThreeTView.Desktop.Tests/CompactChatUiChecks.cs` (mới) | Production UI render, selector/close/bounds/theme |
| `desktop/ThreeTView.Desktop.Tests/MultiSessionChecks.cs` | File preview fixture Hủy/Xác nhận/rebind |
| `desktop/ThreeTView.Desktop.Tests/OwnerObservationTests.cs` | Named pipe thật, chặn ACK cũ |
| `desktop/ThreeTView.Desktop.Tests/SharingWindowTests.cs` | Gắn UI checks, adjacency/close-chat contract mới |
| `CHAT_TESTING_VI.md`, `AGENTS.md`, báo cáo này | Hướng dẫn và giới hạn đã kiểm chứng |

## Lệnh tái hiện

Chạy trong repository trên Windows desktop có tương tác, dependencies đã có.
Không cần ExecutionPolicy Bypass cho các lệnh executable sau:

```powershell
Set-Location 'C:\Users\ABC\Desktop\UltraTeam'
& .\.tools\dotnet10\dotnet.exe build desktop/ThreeTView.Desktop -c Release --nologo
& .\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release --output-on-failure
& .\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
& .\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
& .\build\network\bin\Release\3TView.ChatTests.exe --bench 64 1400
```

Lượt cuối có thêm `--results-directory artifacts/desktop/compact-chat-tests` và
`--logger 'trx;LogFileName=desktop-final-compact.trx'` cho Desktop;
`server-final.trx` cho server. CTest dùng
`--output-log artifacts/desktop/compact-chat-tests/native-ctest.log`.
Ảnh được tạo lại bởi `SharingWindowTests`; đường dẫn lượt mới trong
`.tools/compact-chat-preview-root.txt`. Ảnh báo cáo đã copy nguyên sang thư mục `ui`.

Để chuẩn bị một lượt sản phẩm local có operator, dùng hướng dẫn `CHAT_TESTING_VI.md`
và `tools/ThreeTView.ChatSmoke --launch-local`. Không chạy lượt này trong nhiệm vụ
hiện tại, không tự duyệt Host. Bước nghiệm thu tiếp: triển khai cùng bộ WPF/native,
operator tự duyệt, kiểm tra riêng từng máy/All, file nhỏ + 64 MiB, hủy/mất mạng,
ngắt một người xem và kiểm tra các phiên khác còn hoạt động; thu evidence hai phía.
