# NovaRemote — Báo cáo phục hồi & trạng thái (2026-10-29)

Báo cáo tổng hợp việc tiếp nhận dự án UltraTeam từ OpenAI Codex, xác minh hiện trạng, và kết quả các mốc Phase 3A (desktop product view-only), Phase 3B (điều khiển chuột/bàn phím từ xa có cấp quyền) và Phase 3C (trải nghiệm người dùng cuối kiểu UltraViewer + package tự chứa chạy bằng double-click). Mọi kết quả build/test dưới đây đã được **thực thi thực tế** trên máy hiện tại (2026-10-29). Các cổng kiểm định mạng vật lý, Internet, phần cứng và phát hành thương mại vẫn **UNVERIFIED**.

## 1. Git commit và trạng thái working tree

- Nhánh: `master`, không có remote.
- HEAD trước khi phục hồi: `627e53f Prepare secure Phase 2B LAN deployment and qualification workflow`.
- Checkpoint Phase 3A: `20a4133 Checkpoint interrupted Phase 3A desktop product work` + tag `desktop-recovery-20a4133` (38 file, 840 dòng thêm, 18 dòng xoá).
- Checkpoint Phase 3B: `97ab324 Checkpoint verified Phase 3B authorized remote control` + tag `desktop-phase3b-verified` (22 file, 944 dòng thêm, 42 dòng xoá).
- HEAD hiện tại: `2792f7a Complete Phase 3C end-user session lifecycle and localized UI` (11 file, 251 dòng thêm, 42 dòng xoá).
- Working tree sạch sau commit; package tự chứa được publish lại từ đúng commit này với `sourceDirty: false`.
- Các checkpoint **không chứa** secret, chứng chỉ, token, build artifact hay dữ liệu desktop; chỉ chứa source, test và harness.

## 2. Thay đổi chưa commit của Codex

Toàn bộ công việc dở dang của Codex đã được đưa vào checkpoint `20a4133`:

- `desktop/NovaRemote.Desktop/` — ứng dụng WPF .NET 10 (host + viewer trong một app), MVVM, DPAPI identity, named-pipe IPC, các cửa sổ Sharing/Settings/Incoming/Viewer.
- `desktop/NovaRemote.Desktop.Tests/` — test bảo mật desktop và tích hợp enrollment.
- `server/NovaRemote.Signaling/DesktopDirectory.cs` — enrollment ECDSA P-256, mật khẩu tạm PBKDF2, hạn dùng, rate-limit.
- `server/NovaRemote.Signaling/Protocol.cs`, `Program.cs` — định tuyến desktop enrollment, thu hồi thiết bị, tách khỏi legacy dev credential.
- `native/network/desktop_pipe.h`, `main.cpp`, `shared.h`, `session.h`, `transport.cpp` — cầu nối IPC phiên bản 1, kiểm tra owner PID, sự kiện trạng thái/duyệt/metrics.
- `scripts/build-desktop.ps1`, `scripts/publish-desktop.ps1`.

Trước checkpoint, các file này **chưa từng được commit**; không có commit cũ nào bị khôi phục đè lên.

## 3. Cấu trúc dự án

```
native/            Engine C++ (DXGI Desktop Duplication, D3D11, Media Foundation H.264, libdatachannel WebRTC)
native/network/    Tiến trình mạng host/viewer, signaling client, transport WebRTC, IPC desktop
server/            ASP.NET Core .NET 10 signaling (SessionHub, enrollment, TLS, rate limit)
server/*.Tests/    xUnit test signaling (46 test, gồm TLS sống và hạn mật khẩu cấu hình được)
desktop/           WPF .NET 10 app (host + viewer) + test (16 test)
tests/             Native CTest: GPU, network, resource, native contracts (11 test)
scripts/           Build, publish, smoke, benchmark, LAN/Internet qualification, E2E desktop
examples/          Cấu hình Internet mẫu
licenses/          Giấy phép bên thứ ba
artifacts/         Chứng cứ E2E, ảnh chụp, package tự chứa (bị gitignore)
```

## 4. Tính năng đang hoạt động (đã kiểm chứng)

- **Native engine**: capture DXGI Desktop Duplication, chuyển BGRA→NV12 trên GPU, encode H.264 bằng Media Foundation (ưu tiên hardware MFT), decode và render qua D3D11 video processor với letterbox, xử lý xoay màn hình và cursor.
- **WebRTC**: libdatachannel 0.24.6 + Mbed TLS, DTLS-SRTP, kênh dữ liệu telemetry, RTP H.264, NACK/PLI/REMB, ICE (libjuice, TURN UDP).
- **Signaling**: WSS + pin SHA-256 leaf + chuỗi tin cậy, xác thực thiết bị theo token hash, phê duyệt phiên bởi host, nonce/fingerprint binding, resume/revoke, rate limit.
- **Desktop product (Phase 3A/3B/3C)**:
  - Một app vừa là Host vừa là Viewer; Computer ID 24 hex ổn định (DPAPI); mật khẩu tạm hiển thị/ẩn/sao chép.
  - Viewer nhập Remote ID + mật khẩu, Connect; host nhận hộp thoại phê duyệt và phải chấp nhận thủ công, chọn **Chỉ xem** hoặc **Cho điều khiển**.
  - Video hiển thị trong cửa sổ nhúng (native child window), toàn màn hình, disconnect, dọn phiên.
  - Enrollment desktop qua HTTPS challenge/register; credential hết hạn 30 phút; mật khẩu tạm hết hạn 10 phút (cấu hình được phía server cho mục đích test).
  - Trạng thái server, metrics FPS/CPU/bộ nhớ/RTT, lịch sử phiên (đã băm), xoá clipboard sau khi copy mật khẩu.
  - Khi host cấp `view-control`: chuột (di chuyển/nhấn/nhả/cuộn) và bàn phím được chuyển qua data channel riêng, ánh xạ letterbox + toạ độ desktop, SendInput với scan code, nhả toàn bộ phím/nút khi ngắt, mất focus, hết hạn hoặc suspend.
  - Viewer không bao giờ chuyển tiếp input tổng hợp (injected) nhắm vào chính cửa sổ viewer, tránh vòng lặp phản hồi khi host/viewer chạy cùng máy hoặc khi có IME/automation cục bộ.
  - **View-only được ép buộc**: nếu host chọn chỉ xem, server phát `permission="view-only"`, host xoá mọi input đến và viewer không gửi input; E2E xác nhận `input_applied=0`.
- **Trải nghiệm người dùng cuối (Phase 3C)**:
  - Đồng hồ đếm ngược hạn mật khẩu ngay trên cửa sổ chính; hết hạn thì khoá mật khẩu và hướng dẫn thao tác kế tiếp.
  - **Kết nối lại máy chủ** (Resume) tái dùng enrollment còn hạn, không quay vòng mật khẩu khi phiên trước vừa kết thúc.
  - **Tạo mật khẩu mới** (Regenerate) có bước xác nhận nội tuyến; server thu hồi phiên cũ, quay vòng token và phát mật khẩu mới trước khi app kết nối lại.
  - Trạng thái lỗi cụ thể được giữ lại khi engine báo `Terminated` (bị từ chối, hết hạn, thu hồi) thay vì bị thay bằng thông báo chung.
  - Sao chép ID/mật khẩu có phản hồi trạng thái; thông báo lỗi tiếng Việt rõ ràng theo loại lỗi.
  - Thanh tiến trình khi kết nối; chủ đề Sáng/Tối chọn trong Cài đặt và được ghi nhớ giữa các lần chạy.
  - Không có placeholder giả: mọi trạng thái UI đều lấy từ identity/enrollment/engine thật.

## 5. Tính năng chưa hoàn thiện / còn thiếu

- **Chat/clipboard/file transfer**: chưa có (ưu tiên sau).
- **Internet production**: STUN/TURN mới ở mức chuẩn bị; chưa kiểm chứng Internet thực tế, chưa có TURN TCP/TLS (chủ trương giữ UDP).
- **Installer Windows x64**: có script publish và package tự chứa, chưa có installer/ký số/updater.
- **Kiểm định thương mại**: chưa đạt; không được tuyên bố production-ready.
- **Kiểm thử phần cứng/mạng vật lý**: UNVERIFIED (nhiều màn hình, DPI khác nhau, màn hình xoay, LAN thật, Internet thật, hai máy thật).
- **Input nâng cao**: chưa có phím Unicode/IME composition từ xa, chưa hỗ trợ phím tắt hệ thống đặc biệt (Ctrl+Alt+Del), chưa có clipboard đồng bộ.
- **Cấu hình dịch vụ**: chưa nhúng endpoint công khai; người dùng vẫn cần đơn vị vận hành cung cấp WSS URL + pin một lần qua Cài đặt.
- **Rò rỉ tài nguyên WinHTTP/WebIO**: vẫn đang được theo dõi, chưa xử lý triệt để.

## 6. Kết quả build/test thực tế trên commit `2792f7a`

| Hạng mục | Lệnh đã chạy | Kết quả |
|---|---|---|
| Native Release | `cmake --build build/network --config Release` | 0 lỗi |
| Native CTest | `ctest --test-dir build/network -C Release` | **11/11 pass** (18.5 s) |
| Signaling | `.tools/dotnet10/dotnet.exe test server/NovaRemote.Signaling.Tests -c Release` | **46/46 pass** (gồm TLS sống và hạn mật khẩu cấu hình được) |
| Desktop build | `dotnet publish ... -c Release -r win-x64 --self-contained true` | 0 lỗi |
| Desktop tests | `.tools/dotnet10/dotnet.exe test desktop/NovaRemote.Desktop.Tests -c Release` | **16/16 pass** |
| E2E GUI nội bộ | `scripts/desktop-local-e2e.ps1` | **PASS** |
| Khởi chạy package | `.tools/tmp/publish-launch-check.ps1` | **PASS**, thoát mã 0 |

Hai test TLS sống (`WrongSessionNonceIsRejectedOverTls`, `ExpiredSessionCredentialsAreRejectedOverTls`) từng chập chờn khi Kestrel khởi động nguội; đã sửa harness bằng cách retry cả `OperationCanceledException` và tăng timeout bắt tay mỗi lần từ 2s lên 3s. Không thay đổi bất kỳ assertion bảo mật nào.

**E2E desktop** (chứng cứ `artifacts/desktop/e2e-20261029-161346/result.txt`), chạy với UniKeyNT.exe (IME tiếng Việt) đang hoạt động:

```
PASS
view-only: encoded=327 decoded=330 presented=330 input_applied=0
view-control: encoded=356 decoded=353 presented=353 input_applied=7 keys=2 mouse=5
reconnect: same password plus fresh approval
rotation: live session revoked, old password rejected
reject: wrong password and host rejection denied without approval prompt
expired: short-lived password rejected
```

Ý nghĩa: phiên chỉ xem không áp dụng input nào; phiên có cấp quyền áp dụng đủ 5 sự kiện chuột và đúng 2 sự kiện bàn phím (một cặp nhấn/nhả, không lặp echo dù IME đang bật); kết nối lại dùng lại mật khẩu cũ nhưng vẫn cần phê duyệt mới; quay vòng mật khẩu thu hồi phiên đang sống và từ chối mật khẩu cũ; sai mật khẩu và bị host từ chối đều không hiện hộp thoại phê duyệt; mật khẩu hết hạn bị từ chối.

Trong quá trình E2E Phase 3B đã phát hiện và sửa một lỗi thật: khi host và viewer chạy **cùng một máy**, input do host bơm vào (SendInput) rơi vào cửa sổ viewer đang foreground và bị chuyển tiếp ngược, tạo vòng lặp phím (đo được 16–54 lần áp dụng cho một cặp phím, kèm phím Backspace do IME UniKey sinh ra). Fix: viewer cài low-level hook chỉ trong thời gian được cấp `view-control`, bỏ qua input có cờ `LLKHF_INJECTED`/`LLMHF_INJECTED` khi nhắm vào cửa sổ viewer; hook không phải là kiểm soát uỷ quyền duy nhất — quyền vẫn do host/server quyết định. Sau fix, E2E cố định đúng 2 phím và 5 sự kiện chuột; UniKey vẫn chạy trong lúc kiểm thử. Đây là bảo vệ chống echo, không ảnh hưởng input thật của người dùng cục bộ/trợ năng.

**Package tự chứa** (`artifacts/desktop/publish-phase3c`, publish lần cuối từ `2792f7a`):

```
sourceDirty: false
source: 2792f7a0d7bed05521c863ed4fc89e7b53f1a23b
nativeSha256: 8C858070C9A703322A83721D3724F8A9708D9F6D81B966C4B60C297BB39366F1
applicationSha256: B6D758BE2F2EEFAD93D43AD9E2D5AF1B611356E64D2F3CA7AF111FB1AB6DE030
diagnostic: true
```

Kiểm tra khởi chạy tương đương double-click (chứng cứ `artifacts/desktop/publish-launch-final/`):

```
window opened: NovaRemote
computer id exposed: E9D03192FF2B66BECDBC5467
temporary password field present: Chưa có mật khẩu
server indicator present: Chưa cấu hình dịch vụ
connection status present: Sẵn sàng
application exited cleanly with code 0
PASS
```

Ảnh chụp cửa sổ: `artifacts/desktop/publish-launch-final/launch.png`.

## 7. Các file đã thay đổi trong Phase 3C (commit `2792f7a`)

- `desktop/NovaRemote.Desktop/ViewModels/MainViewModel.cs` — đếm ngược hạn mật khẩu, Resume/Regenerate có xác nhận, giữ lý do kết thúc phiên, phản hồi copy, thông báo lỗi theo loại.
- `desktop/NovaRemote.Desktop/App.xaml.cs` — lưu/đọc chủ đề Sáng/Tối.
- `desktop/NovaRemote.Desktop/MainWindow.xaml(.cs)` — nút Tạo mật khẩu mới, Kết nối lại, xác nhận nội tuyến, thanh tiến trình, nhãn hạn mật khẩu, AutomationId cho test UI.
- `desktop/NovaRemote.Desktop/Views/SettingsWindow.xaml(.cs)` — bộ chọn chủ đề Tối/Sáng.
- `server/NovaRemote.Signaling/Protocol.cs`, `Program.cs`, `DesktopDirectory.cs` — `desktopPasswordSeconds` cấu hình được (5–3600 s).
- `server/NovaRemote.Signaling.Tests/DesktopDirectoryTests.cs` — test hạn mật khẩu cấu hình được.
- `scripts/desktop-local-e2e.ps1` — thêm kịch bản từ chối, sai mật khẩu, hết hạn, kết nối lại, quay vòng mật khẩu; quét mọi cửa sổ top-level khi tìm control.
- `artifacts/desktop-recovery-report.md` — báo cáo này.

## 8. Thiết kế Phase 3B (đã kiểm chứng)

- `server/NovaRemote.Signaling/Protocol.cs` + `SessionHub` — approve mang `permission` (`view-only`/`view-control`), lưu và phát lại khi resume; từ chối giá trị lạ.
- `desktop/…/MainViewModel.cs`, `Views/IncomingWindow.xaml(.cs)` — hai nút duyệt riêng; nhãn quyền hiển thị ở viewer.
- `native/network/input.h` — parse input nghiêm ngặt, rate limit (chuột 300/s, phím 100/s), SendInput scan-code + ánh xạ tuyệt đối virtual desktop, chỉ bật khi host cấp quyền, nhả toàn bộ khi disable/teardown.
- `native/network/transport.cpp`, `main.cpp`, `desktop_pipe.h` — data channel input id 2 (negotiated), chuyển sự kiện chuột native + phím WPF qua IPC, telemetry đếm `input_applied/key/mouse`.
- `native/capture.h/.cpp` — xuất toạ độ desktop thật để ánh xạ chính xác.
- `desktop/…/Views/ViewerWindow.xaml.cs` + `Views/InjectedInputFilter.cs` — gửi phím khi có quyền, nhả khi mất focus, chặn input tổng hợp phản hồi.
- `scripts/desktop-local-e2e.ps1` — kịch bản độc lập với profile riêng, kiểm tra cả "bất động" (view-only) và "điều khiển thật" (view-control).

## 9. Quy trình ID/mật khẩu hoạt động thực tế

Đã kiểm chứng end-to-end tự động:

1. Máy A chạy app, app tự enroll và hiển thị ID 24 hex + mật khẩu tạm 12 ký tự (hạn 10 phút).
2. Máy B nhập ID + mật khẩu, bấm Kết nối; host nhận hộp thoại phê duyệt.
3. A chọn Chỉ xem hoặc Cho điều khiển; B thấy video; quyền điều khiển chỉ có hiệu lực sau khi A cấp.
4. Sai mật khẩu / mật khẩu hết hạn / bị từ chối đều không mở phiên và hiển thị lý do rõ ràng.
5. Kết nối lại sau khi ngắt dùng lại mật khẩu còn hạn nhưng vẫn cần A phê duyệt; tạo mật khẩu mới thì thu hồi phiên cũ và vô hiệu mật khẩu cũ.

Mã thiết bị một mình không đủ để truy cập: server luôn yêu cầu mật khẩu tạm còn hạn và host phải phê duyệt thủ công.

## 10. Cách chạy NovaRemote bằng double-click

1. Mở thư mục `artifacts/desktop/publish-phase3c`.
2. Double-click `NovaRemote.exe` (self-contained win-x64, không cần cài .NET SDK/runtime).
3. Nếu chưa có cấu hình dịch vụ, app báo "Chưa cấu hình dịch vụ" và mở Cài đặt để nhập địa chỉ signaling (WSS + pin SHA-256) do đơn vị vận hành cung cấp.
4. Chạy trên hai máy, nhập ID/mật khẩu của nhau như mục 9.

Build từ source:

```powershell
cd C:\Users\ABC\Desktop\UltraTeam
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\build-desktop.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish-desktop.ps1 -Output artifacts\desktop\publish-phase3c -Diagnostic
```

Chạy E2E tự động (tự provision server TLS cục bộ, enroll, duyệt view-only/view-control, từ chối, hết hạn, kết nối lại, quay vòng mật khẩu):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\desktop-local-e2e.ps1
```

Script trả về `PASS` cùng số liệu telemetry hai phía và lưu bằng chứng (log, CSV, ảnh chụp) dưới `artifacts/desktop/e2e-<timestamp>/`.

## 11. Tiến độ tổng thể

- Phase 1 (video engine): hoàn tất phần local.
- Phase 2A/2B (network view-only, LAN workflow): hoàn tất phần mô phỏng/local; LAN/Internet thật UNVERIFIED.
- Phase 3A (desktop product view-only): hoàn tất và đã kiểm chứng end-to-end local.
- Phase 3B (authorized remote control): hoàn tất phần local, đã kiểm chứng tự động.
- Phase 3C (trải nghiệm người dùng cuối + package chạy được): **hoàn tất phần local**; package tự chứa khởi chạy PASS; dịch vụ công khai vẫn chưa triển khai.
- Phase 4 (installer, Internet production, commercial): chưa bắt đầu.

## 12. Cổng UNVERIFIED bắt buộc

Các mục sau **chưa được kiểm chứng** và không được coi là đạt:

- Hai máy vật lý riêng biệt qua LAN/Internet thật; NAT, firewall, TURN relay thật.
- Nhiều màn hình, DPI scaling khác 100%, màn hình xoay, độ phân giải khác 1920×1080.
- Độ trễ/độ mượt điều khiển từ xa dưới mạng có mất gói/jitter thực.
- IME/Unicode composition từ xa, phím hệ thống đặc biệt, clipboard/file transfer.
- Dịch vụ signaling/TURN công khai; installer, ký số, auto-update, phát hành thương mại và kiểm định bảo mật độc lập.

## 13. Mốc ưu tiên tiếp theo

Triển khai và xác minh một signaling + TURN công khai (TLS hợp lệ, pin, tài liệu vận hành), sau đó chạy bộ kiểm định hai máy thật qua LAN và Internet theo `scripts/qualify-lan.ps1` / `scripts/qualify-internet.ps1`, cập nhật trạng thái UNVERIFIED tương ứng. Song song, xử lý triệt để rò rỉ tài nguyên WinHTTP/WebIO và bổ sung installer có ký số.
