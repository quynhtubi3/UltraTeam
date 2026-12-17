# 3TView

**N:1 thử nghiệm — 2026-11-12:** đã kiểm thử 4 Viewer cùng xem một Host bằng
desktop thật trên một máy A, từng người được duyệt thủ công; ngắt riêng một người
và Host thu hồi tất cả đều PASS. Native **19**, signaling **154**, desktop **153**
test đạt. Đây chưa phải kiểm chứng giữa nhiều máy vật lý hay bản thương mại.
1080p mã hóa phần mềm trên i7-2600 đạt khoảng **21,65–22,40 FPS/Viewer** trong
cửa sổ đo đồng thời 17,32 giây; chưa xác nhận 30 FPS. Server cần bản hỗ trợ
`hostPoolProtocol=1`, cấu hình `maxViewersPerHost=4`; mặc định vẫn là 1.
Xem [kết quả, cách chạy và giới hạn N:1](artifacts/n-to-one-development-report.md).

**Nhánh phát triển nhiều phiên — 2026-11-11:** đã tiếp nhận phần Qoder làm dở,
giữ checkpoint khôi phục và kiểm chứng thêm vòng đời tab, focus native và hạn mức
server. Đây là mã phát triển M2, **chưa phải bộ cài nhiều phiên đã nghiệm thu**.
Xem [báo cáo rà soát và các cổng kiểm thử còn mở](artifacts/multisession-m2-audit-report.md).

**preview.26**: thanh chat ghim ở góc màn hình cục bộ trên cả hai máy; bỏ nút
× trên thanh nhỏ, giữ Ngắt phiên trong bảng mở rộng và cửa sổ chính/Viewer.
Thêm ô **Gõ tiếng Việt** để soạn rồi gửi Unicode qua kênh điều khiển đã xác thực;
cần cập nhật cả hai máy và Host chấp thuận điều khiển. Chưa phải IME trong suốt.
Giữ mật khẩu 4 số và duyệt phiên theo lựa chọn của người dùng; server .18 giữ nguyên.
Kiểm thử native/desktop: **15/15 và 93/93 PASS**; nhập chữ trên hai máy thật còn
**UNVERIFIED**. Xem [báo cáo và giới hạn](artifacts/unicode-input-screen-dock-report.md)
và [hướng dẫn dùng](docs/preview26-guide.txt).

**preview.25**: bong bóng chat của bạn bên phải, đối tác bên trái,
phù hợp Sáng/Tối. Sửa cuộn cuối cho tin gửi/nhận và tin dài sau layout; giữ vị trí
khi đọc tin cũ, có nút về tin mới nhất. Không thay đổi quyền hoặc transport.
Đã build/đóng gói: **130 signaling, 82 desktop, 15 CTest PASS**. Kiểm thử giao
diện/cuộn ở cả hai khung và hai theme; vẫn cần xác nhận hai máy thật.
Xem [kiểm tra bong bóng và tự cuộn](artifacts/chat-bubbles-scroll-report.md).

**preview.24** thu gọn thanh phiên còn 200×38 DIP với nút `+`, `−`,
`×`; nút gửi là `→`. Bỏ ô tích chat: hai nút chấp thuận ghi rõ xem/điều khiển kèm
nhắn tin. Chat chỉ mở sau chấp thuận và xác thực kênh, không tự cấp điều khiển.
Đã build/đóng gói và kiểm thử: **130 signaling, 82 desktop, 15 CTest PASS**;
chat UI qua ICE/DTLS/SCTP cục bộ. Cài .24 trên cả hai máy; giữ server166 .18.
Xem [thanh gọn và chấp thuận chat](artifacts/compact-chat-consent-report.md).

**preview.23** thêm thanh phiên/chat thu gọn ở góc dưới trên cả
Host và Viewer, thu gọn/mở lại video, giữ nút ngắt và quyền Host riêng. Ẩn con trỏ
cục bộ đúng vùng video để giữ một con trỏ từ máy đích. Giữ server .18.
Đã build và đóng gói: **130 signaling, 76 desktop, 15 CTest PASS**. Có kiểm thử
chat UI qua ICE/DTLS/SCTP cục bộ; con trỏ/input và hai máy thật vẫn cần xác nhận.
Xem [giao diện phiên và con trỏ](artifacts/session-dock-cursor-report.md).

**preview.22** sửa lỗi ghép thuộc tính media type của .21 và siết
kiểm tra profile, progressive, tỷ lệ điểm ảnh. Giữ server .18 và các quyền phiên.
Đã build, đóng gói và kiểm thử: **130 signaling, 74 desktop, 15 CTest PASS**;
codec contracts lặp 25 lượt PASS. Video thật cục bộ trên A: 720p 29,99 FPS/15 s,
1080p 26,29 FPS/60 s, phần mềm. Không thay thế kết quả hai máy/Internet.
Xem [đợt kiểm tra mở rộng](artifacts/encoder-deep-review-report.md).

**preview.21** sửa lỗi `MF_E_TRANSFORM_STREAM_CHANGE` được ghi nhận
trên C khi tạo khung H.264 đầu tiên. Thêm thương lượng đầu ra có giới hạn, sửa
credit của encoder bất đồng bộ và fallback phần mềm một lần khi được phép.
Đã build và đóng gói: **130 signaling, 74 desktop, 15 CTest PASS**.
Giữ server .18; chưa xác nhận lại video A ↔ C trên máy thật.
Xem [chẩn đoán encoder C](artifacts/c-encoder-startup-stream-change-report.md).

**preview.20** sửa watchdog dừng sớm trước khung đầu và bổ sung giai đoạn lỗi,
HRESULT, bộ đếm RTP vào báo cáo có lọc riêng tư. Hồi quy **130 signaling,
74 desktop, 14 CTest PASS**, đã đóng gói khách; giữ server .18. Lỗi C khởi tạo
sau 0,56 giây vẫn cần báo cáo mới để xác định gốc, chưa tuyên bố hết đen màn hình.
Xem [phân tích báo cáo C](artifacts/c-report-startup-watchdog-report.md).

**preview.19** là bản sửa đang thử cho lỗi màn hình đen A↔C: khi desktop tĩnh,
yêu cầu keyframe được phục vụ từ NV12 desktop thật đã giữ lại. Đã kiểm tra
chụp/mã hóa/giải mã/Present khung phục hồi thật; hồi quy **130 signaling,
72 desktop, 14 CTest PASS**. Đã tạo bộ cài khách; giữ server preview.18. Chưa
kết luận đã khắc phục toàn bộ lỗi hai máy, còn cần báo cáo từ C và thử lại.
Xem [điều tra và kết quả](artifacts/ac-black-screen-static-recovery-report.md).

Mốc phát triển mới **preview.18** thêm chat trong phiên với quyền Host riêng,
mặc định tắt, không lưu lịch sử. Build Release và hồi quy: **130 signaling,
72 desktop, 13 CTest PASS**; đã truyền tiếng Việt hai chiều qua ICE/DTLS/SCTP thật
cục bộ. Chat qua toàn bộ ứng dụng đang chờ operator tự chấp thuận kiểm thử;
hai máy vật lý/Internet và tác động hiệu suất còn **UNVERIFIED**. Chưa triển khai
gửi file, chưa cập nhật server 166 hay phát hành bộ cài mới.
Xem [hướng dẫn chat](CHAT_TESTING_VI.md) và [báo cáo](artifacts/session-chat-report.md).
Các thông tin phiên bản và báo cáo bên dưới ghi lại những đợt phát hành trước.

Bộ cài khách mới nhất: **preview.14**, gộp PIN theo lượt mở, logo thanh tác vụ và
Sáng/Tối chỉ trong Cài đặt. Kiểm thử: **122 signaling, 55 desktop, 12 native PASS**;
đã mở EXE thật, kiểm tra biểu tượng trên taskbar A, lưu theme qua lần mở lại và
kiểm tra shortcut cài đặt riêng. Xem [biểu tượng và giao diện](artifacts/shell-icon-theme-report.md).
Gói tổng hợp có phần máy khách và phần quản trị máy 166; cần áp dụng phía máy chủ
để bật PIN theo lượt mở. Máy chủ hiện chưa tự cập nhật bởi quy trình build này.

Từ **preview.13**, giữ PIN trong một lượt mở ứng dụng bằng
xác thực máy chủ được duy trì tự động, thay cho bộ đếm 10 phút. Cần nâng cấp cả
ứng dụng và signaling để dùng cơ chế mới. Đóng ứng dụng thu hồi PIN; lỗi mạng dài
hoặc tắt đột ngột hết xác thực trong tối đa 90 giây từ lần duy trì cuối. Không
thay thời hạn cấp quyền video hay yêu cầu Host chấp thuận. Hồi quy: **122 signaling,
54 desktop, 12 native PASS**; kiểm tra cửa sổ WPF thật 100 giây giữ PIN và thu hồi
khi đóng PASS, không chụp/chấp thuận desktop. Xem
[mật khẩu theo lượt mở](artifacts/application-password-report.md).
Giữ giao diện 3TREMOTE, logo 3TSoft, ID 8 số/PIN 4 số của preview.12;
xem [ID số và biểu tượng](artifacts/numeric-id-pin-report.md).
Triển khai preview.13 trên máy 166 và kiểm chứng hai máy còn **UNVERIFIED**.

Lịch sử: bản chẩn đoán nội bộ **preview.10 chỉ trên A** ghi nguồn gián đoạn
và sửa nhãn chờ khi khôi phục; chưa tạo bộ cài khách preview.10. Hồi quy bản này:
115 signaling, 53 desktop, 12 native PASS; nguyên nhân lỗi A→C còn đang xác minh.
Xem [chẩn đoán riêng A](artifacts/a-interruption-diagnostics-report.md).

Bản **preview.9** sửa giới hạn bitrate cứng 6 Mbps sai giữa các chế độ
và phục hồi bitrate sau mất gói/tràn hàng đợi tạm thời. Độ nét B/C sau sửa chưa được đo.
Xem [phản hồi chất lượng video](artifacts/video-quality-feedback-report.md).
Giữ nút dùng máy chủ mặc định của bản cài sau xác nhận và chẩn đoán lỗi đăng ký.
Build Release và hồi quy: **115 signaling, 52 desktop, 12 native PASS**.
Máy C đã được operator xác nhận trực tuyến/có mật khẩu sau khi sửa cấu hình cũ.
Lượt B→C chỉ xem đã được operator xác nhận có hình desktop thật; chưa có số đo
hai đầu hoặc kiểm chứng đường ICE/ngắt phiên của lượt này.
Xem [khôi phục cấu hình và kiểm chứng](artifacts/stale-lan-profile-report.md).
Đo cục bộ thật trong báo cáo preview.6: 720p Balanced 28,876 FPS; 1080p Balanced
26,623 FPS; 1080p High Quality 26,469 FPS, mã hóa phần mềm. Chưa đạt 1080p30 ổn định.
Xem [kiểm thử và số đo chi tiết](artifacts/preview6-thorough-review-report.md).
Server đã có Cloudflare TURN UDP và đã qua cấp credential thật trên máy 166.
Lỗi màn hình đen B→máy đích, hiệu suất Internet đầy đủ và cổng thương mại vẫn **UNVERIFIED**.
Xem [tích hợp TURN](artifacts/cloudflare-turn-integration-report.md) và
[điều tra màn hình đen](artifacts/internet-black-screen-investigation.md).
Giữ [owner IPC v2 và ổn định input](artifacts/input-stability-report.md).

Tên sản phẩm đã đổi từ NovaRemote sang **3TView**; bộ cài khách hiện tại `1.0.0-preview.14`.
Xem [phạm vi đổi tên và tương thích nâng cấp](RENAMING_3TVIEW_VI.md).
Mã WPF nằm trong `desktop/ThreeTView.Desktop`, server trong
`server/ThreeTView.Signaling`; file chạy là `3TView.exe` và `3TView.Network.exe`.
Các báo cáo lịch sử bên dưới giữ nguyên tên/hash của bản được đo lúc đó.

Bản preview.3 bỏ việc dọn cả thư mục khi cài đè, sửa đường dẫn DLL trong công cụ
publish và làm native version tự cập nhật khi `version.props` thay đổi.

## Báo cáo lịch sử — Phase 4B.3 (trước triển khai công khai)

Mã nguồn hiện có bộ cài per-user bằng Inno Setup, script phát hành tái lập, bộ
triển khai Ubuntu mẫu và quy trình endpoint có chữ ký. Bản dựng đóng gói gần nhất
là `1.0.0-preview.1`: cài/gỡ đã được kiểm định cục bộ trên Windows 10 x64, nhưng
**chưa ký số** và **chưa cấu hình dịch vụ công cộng**. Phase 4B rà soát và sửa
các lỗi triển khai có thể xác minh cục bộ, bổ sung ma trận kiểm định Internet và
cổng tài nguyên phát hành. Phase 4B.2 thêm
[runbook triển khai công khai đầu tiên cho Ubuntu 24.04](deploy/RUNBOOK-UBUNTU-24.04-VI.md),
quy trình ký endpoint/ràng buộc bản Preview và kế hoạch bảo mật–chi phí.
Phase 4B.3 kiểm toán trước triển khai: TURN credential phủ toàn phiên (fail-closed),
giới hạn biên Nginx, backup mã hóa bằng khóa công khai, kiểm tra pin/serial/hạn
endpoint và quét bí mật gói phát hành.
**Chưa có VPS, DNS, TLS hay TURN công cộng nào được tạo.** Xem
[báo cáo Phase 4B.3 và bảng GO/NO-GO](artifacts/phase4b3-report.md),
[báo cáo Phase 4B.2](artifacts/phase4b2-report.md),
[báo cáo Phase 4B](artifacts/phase4b-deployment-readiness.md),
[báo cáo bảo mật và chi phí](artifacts/phase4b2-security-cost.md),
[checklist kiểm định Internet](deploy/QUALIFICATION-INTERNET-VI.md),
[báo cáo Phase 4A](artifacts/phase4a-report.md),
[hướng dẫn bộ cài](installer/README-VI.md) và
[hướng dẫn triển khai Ubuntu](deploy/README.vi.md).

```powershell
# Bộ cài cần Inno Setup 6.3+ (ISCC.exe). Script không tự cài công cụ.
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1
# Chạy toàn bộ test và đóng gói portable khi chưa có Inno Setup:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 -SkipInstaller
```

Current validation order: **physical LAN first, Internet second**.
See [readiness and remaining physical gates](artifacts/network-qualification-report.md).
Current operator confirmation: B is unavailable; only A preparation is complete.

Internet qualification preparation (not a deployed/verified Internet service):
[Vietnamese workflow and current TURN UDP limitation](INTERNET_TESTING_VI.md).
Native ICE validation and `scripts/run-internet.ps1` preserve the existing media
and authenticated approval path. Two-network execution remains UNVERIFIED.
See [executed local checks and open gates](artifacts/internet-preparation-report.md).

Phase 2B: [hướng dẫn kiểm định LAN hai máy bằng tiếng Việt](LAN_TESTING_VI.md),
[deployment and local-validation report](artifacts/phase2b-report.md).
Physical two-computer acceptance remains **UNVERIFIED**.

Current Phase 2A stabilization: [measured findings](artifacts/stabilization-report.md),
[reproduction commands and timing definitions](STABILIZATION_WINDOWS.md).
The verified `74e5985` source remains tagged `phase2a-verified-74e5985`.
Physical-computer/Internet and hardware codec qualification remain separate gates.

Windows x64 remote desktop project. Current deliverable: **Phase 2A native view-only network video engineering slice**, built on the preserved Phase 1 engine. Real desktop H.264 transmission through authenticated, host-approved libdatachannel WebRTC works in two local Windows processes. Physical-computer, STUN/TURN and Internet testing remain unverified; this is not a commercial release.

The [reliability update](artifacts/reliability-report.md) adds bounded NACK repair, approved-session reconnection, stage/thread profiling and reproducible loss/jitter/blackout tests. Run `scripts/network-reliability.ps1` after building client and signaling together; `scripts/summarize-network.ps1` summarizes the raw local measurements. The original Phase 2A report remains a historical checkpoint.

Start with [network build/run/testing instructions](NETWORK_WINDOWS.md), [current measured report](artifacts/phase2a-report.md) and [dependency/license inventory](THIRD_PARTY_NOTICES.md). Build native Release and ASP.NET Core .NET 10 signaling with `scripts/build-network.ps1 -FetchDependencies -Test`; test real local video with `scripts/network-smoke.ps1 -Mode Basic -Seconds 60 -Workload WindowDrag`. Provisioned secrets stay outside source control. Signaling verifies TLS certificate chains, hostname and pin before device authentication. Each session requires the visible host approval button.

The following sections document the independent **Phase 1** local diagnostic and remain useful for regression/hardware qualification.

Hướng dẫn bằng tiếng Việt: [VIDEO_ENGINE_WINDOWS.md](VIDEO_ENGINE_WINDOWS.md). Latest implementation/results: [Video Engine report](artifacts/video-engine-report.md). Earlier checkpoint/review reports are historical records. The current engine adds GPU cursor/rotation processing, three profiles, live resource diagnostics and a unified validation runner.

The native executable captures a real monitor using DXGI Desktop Duplication, normalizes rotation/composes separate cursors on the GPU, converts BGRA to NV12 on D3D11, encodes H.264 through a real Media Foundation transform, feeds those compressed samples to the Microsoft H.264 decoder, and renders the decoded surfaces through a Direct3D video processor and flip-model swap chain. No JPEG, screenshot transport, generated stream, WPF bitmap, or networking is involved.

## Build and run

Requires Windows 10/11 x64, MSVC with C++ tools, Windows 10 SDK and an interactive desktop. Only Windows system libraries are linked; no third-party codec package is assumed. Visual Studio 2019 16.11/MSVC 14.29 and SDK 10.0.19041 were used on the current machine. CMake 3.24+ is optional; the PowerShell build works without it.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build.ps1 -Test
.\build\native\3TView.MediaProbe.exe --probe
# Profile targets: balanced 1080p/30, low-latency 720p/up to 60, high-quality native/30:
.\build\native\3TView.MediaProbe.exe --profile low-latency --allow-software --seconds 15 --csv artifacts/engine/low-latency-live.csv
# Hardware encoding required by default:
.\build\native\3TView.MediaProbe.exe --seconds 15
# Explicitly permit software fallback if necessary:
.\build\native\3TView.MediaProbe.exe --allow-software --seconds 15 --csv artifacts/local.csv
# One costly content check; saves the actual decoded desktop as BMP:
.\build\native\3TView.MediaProbe.exe --allow-software --verify-content --seconds 3 --csv artifacts/content.csv
# Explicit CPU decoder fallback diagnostic:
.\build\native\3TView.MediaProbe.exe --allow-software --software-decoder --verify-content --seconds 3 --csv artifacts/cpu.csv
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/smoke.ps1 -Benchmark
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/cancellation-smoke.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/stability-smoke.ps1 -Seconds 60
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -SkipBuild -StabilitySeconds 120
```

Options: `--width`, `--height` (even, at most 7680×4320), `--fps` (1–120), `--bitrate` (bits/s), `--seconds` (1–3600), `--output` (zero-based attached monitor index), `--csv`. Defaults: 1920×1080, 30 FPS target, 8 Mb/s target, 15 seconds. Targets are not guarantees. The preview resizes its swap chain and preserves aspect ratio; encoded resolution remains the requested size. Minimized/occluded frames are excluded from presented FPS. `--software-decoder` requires `--allow-software` and validates CPU output. Close or Esc cancels pacing promptly, including at 1 FPS; an in-progress OS/driver call must return before cleanup completes. Completed-frame telemetry is retained on cancellation; unrelated media errors still fail the run.

The direct build writes to `build/native`; `-OutputDirectory` can select a different build directory. Older root-level `build/*.exe` files are obsolete. The test scripts accept `-Binary` and `-OutputDirectory`; their default logs/CSVs/images go to `artifacts/review`, preserving the original milestone artifacts.

CMake 3.31.6 was installed only under `.tools/cmake` for this review. To reproduce the tested CMake/CTest route without changing PATH:

```powershell
.\.tools\cmake\cmake\data\bin\cmake.exe -S . -B build/cmake -G "Visual Studio 16 2019" -A x64 -DCMAKE_RUNTIME_OUTPUT_DIRECTORY=bin
.\.tools\cmake\cmake\data\bin\cmake.exe --build build/cmake --config Release
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/cmake -C Release --output-on-failure
```

CTest includes native contracts and a real-desktop GPU resource/ownership test. The media scripts also exercise actual H.264 content through GPU-backed and CPU-backed decoder outputs, padded frames, CLI rejections, preview lifecycle and short stability. GPU tests require an unlocked interactive desktop; they cannot be replaced with synthetic frames in headless CI.

The window and console explicitly identify local capture. Run only when ready to capture the visible desktop. The opt-in content check writes a decoded desktop image; benchmark artifacts may contain sensitive desktop content. Delete them when no longer needed.

The GPU is mandatory. CPU encoding requires explicit permission and is printed prominently. A DXGI decoder surface proves GPU-backed output, not independently verified silicon decode execution. Missing capability is an error, not a fabricated pass. `--probe` only tests capture/conversion submission; it is not an end-to-end codec test.

See [PERFORMANCE.md](PERFORMANCE.md) for measurements and limitations, [PLANS.md](PLANS.md) for phase gates, [ARCHITECTURE.md](ARCHITECTURE.md) for boundaries, and [SECURITY.md](SECURITY.md) for security requirements. Phases 3A–3D added the WPF/MVVM host and viewer, authorized remote control, ASP.NET Core .NET 10 signaling and deployment tooling. Phase 4A adds release versioning, per-user installer sources, firewall guidance, Ubuntu operations material and signed-endpoint tooling; the current package remains an unsigned preview without a public service. The local .NET 10 SDK is available under `.tools/dotnet10`; earlier Phase 1 reports describe the older environment.
