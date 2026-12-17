# 3TView — kiểm định LAN trên hai máy Windows (Phase 2B)

Các lệnh PowerShell dùng `-ExecutionPolicy Bypass` chỉ cho tiến trình chạy script
đã được người vận hành xem xét; không sửa execution policy toàn máy. Nếu chính
sách tổ chức cấm, nhờ quản trị cấp phép/ký script, không vượt chính sách đó.

**Trạng thái: kiểm định hai máy vật lý UNVERIFIED.** Công cụ không tự chứng nhận
hai tiến trình là hai máy. Chỉ đánh dấu đạt sau khi người thử xác nhận máy A/B
khác nhau, nhìn thấy màn hình thật từ A trên B và lưu đủ bằng chứng bên dưới.
Giữ checkpoint `phase2a-verified-31cc2d8`. Chưa phát triển Phase 3.

## 1. Chuẩn bị và phạm vi

A chạy signaling + Host; B chạy Viewer. Ví dụ bên dưới dùng A `192.168.30.10`,
B `192.168.30.20`, cổng TCP `8443`. **Thay bằng IPv4 RFC1918 thực tế** lấy từ
`Get-NetIPAddress -AddressFamily IPv4`. Dùng cùng LAN tin cậy, ưu tiên Ethernet;
không dùng mạng khách/AP isolation, VPN hay NAT giữa hai máy trong lần đầu.
Không chuyển tiếp cổng router, không bật UPnP, không công khai server phát triển.

Cả hai: Windows 10/11 x64, desktop tương tác không khóa, GPU/D3D11 và Media
Foundation khả dụng (Windows N cần Media Feature Pack phù hợp), đủ quyền đọc
build và cấu hình riêng. Đồng ý chia sẻ màn hình trước khi chạy; đóng dữ liệu
nhạy cảm. Mọi phiên chỉ xem, có cửa sổ chỉ báo và Esc để ngắt. Không điều khiển
chuột/phím từ xa. Không cần quyền admin để chạy media; chỉ firewall cần admin.

Ghi phiên bản Windows đầy đủ, CPU/GPU/driver, màn hình/DPI, nguồn điện, phiên bản
source, cáp/Wi-Fi, tốc độ link, switch/AP và tải nền. Tốc độ link không phải thông
lượng thực tế. Không quét hay kết nối thử các máy khác chưa được cho phép.

## 2. Build và phụ thuộc trên mỗi máy

Checkout cùng source, không sao chép `.tools` chứa bí mật từ A sang B. Cần MSVC
C++ x64, Windows SDK, Git, CMake >=3.24 và .NET 10 SDK. Xem
[NETWORK_WINDOWS.md](NETWORK_WINDOWS.md) về phiên bản, giấy phép libdatachannel,
Mbed TLS, libSRTP và cấu hình DTLS-SRTP đồng nhất. Không thay stack media.

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -FetchDependencies -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/validate-video-engine.ps1 -StabilitySeconds 120 -ProfileSeconds 3 -OutputDirectory artifacts/engine/lan-preflight
```

Dùng `-Generator 'Visual Studio 17 2022'` nếu phù hợp, với build cache mới. Viewer
native dùng thư viện liên kết tĩnh; nếu phân phối binary thay source phải kèm các
thông báo giấy phép và ghi hash/version của binary. Quy trình hướng dẫn này ưu
tiên build cả repository trên B để chạy hồi quy. Không coi build thành công là
bằng chứng hardware encode hoạt động.

## 3. Chứng chỉ LAN an toàn — chỉ thực hiện trên A

Chạy từ thư mục repository. Ví dụ SDK cục bộ; thay bằng `dotnet` nếu cài vào PATH.
Thư mục đích phải trống. Provisioner khóa ACL trước khi ghi bí mật; tạo CA thử
nghiệm ngắn hạn, leaf server có SAN IP A và SAN DNS tùy chọn; không lưu private
key của CA, không cài vào certificate store.

```powershell
.\.tools\dotnet10\dotnet.exe server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll --provision-lan .tools/lan-A 192.168.30.10 192.168.30.20 8443
# Hoặc dùng DNS do quản trị LAN cấu hình, trỏ CHÍNH XÁC tới A:
# ... --provision-lan .tools/lan-A 192.168.30.10 192.168.30.20 8443 3tview-test.lan
```

`server.json` chứa password PFX, token hash và `listenAddress` A; `server.pfx`
chứa private key server; `host.json` chứa token host. **Tất cả chỉ ở A**.
`viewer-package` chỉ có `viewer.json` (token viewer), `root.cer`, `server.cer`
(hai certificate public). Không sao chép toàn bộ `.tools/lan-A` sang B.

Gửi riêng **viewer-package** qua kênh được xác thực và bảo mật, ví dụ USB mã hóa
được hai chủ máy cho phép. Token viewer cũng là bí mật. Truyền fingerprint SHA256
root và leaf được provisioner in ra qua kênh độc lập đáng tin (đối chiếu trực
tiếp giữa hai người). Không chỉ tin fingerprint nằm trên cùng gói chưa xác thực.

## 4. Nhập gói trên B, không cài CA vào OS

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/import-lan-viewer.ps1 `
  -Source E:\ThreeTView-viewer-package -Destination .tools/lan-B `
  -ExpectedRootSha256 <64_HEX_DA_DOI_CHIEU> -ExpectedServerPin <64_HEX_DA_DOI_CHIEU>
```

Script kiểm tra hash certificate, chỉ chép allowlist, khóa ACL thư mục B và sửa
`trustedRootFile` thành đường dẫn tuyệt đối trên B. Không dùng dấu `<...>` thật;
thay bằng hash 64 ký tự đã xác minh. Kiểm tra `viewer.json`: role viewer, hostId
host-a, URL `wss://A:8443/ws`, bindAddress B, ICE UDP 50000–50009, iceServers rỗng.
Host có bindAddress A. Khi thay IP/hostname/port phải provision lại và phân phối
pin/CA đúng; không sửa URL thành địa chỉ không có SAN tương ứng.
Helper hiện hỗ trợ IPv4 RFC1918; tất cả kết quả DNS phải là IPv4 private. IPv6
LAN và DNS trả cả địa chỉ public/IPv6 chưa được qualification bởi workflow này.

Native WinHTTP vẫn xác minh chuỗi CA riêng, thời hạn, EKU serverAuth, hostname/IP
SAN và leaf pin **trước khi gửi token**. File CA được tin chỉ cho kết nối này.
Không cần `Import-Certificate`. Hướng dẫn không cấp phép cài CA hệ thống. Nếu tổ
chức chọn trust-store thay thế, phải xin chấp thuận rõ ràng và quy trình quản trị
riêng; không bật ignore-certificate, bỏ pin hoặc tắt hostname check để thử nhanh.

## 5. Firewall tối thiểu, có phê duyệt

Chỉ cho mạng **Private**, LocalAddress chính xác, RemoteAddress máy đối tác,
program chính xác. A: TCP signaling 8443 cho dotnet, UDP 50000–50009 cho native.
B: UDP 50000–50009 cho native. ICE/RTCP/data dùng cùng stack UDP, không cần STUN/TURN
trên LAN trực tiếp. Không mở toàn bộ dải UDP hay rule Any/Public. Các cổng có
thể đổi khi provision signaling; dải ICE thử nghiệm hiện cố định 50000–50009.

Xem kế hoạch trước (không thay đổi máy):

```powershell
# A
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/lan-firewall.ps1 -Computer A -LocalAddress 192.168.30.10 -PeerAddress 192.168.30.20 -Port 8443
# B
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/lan-firewall.ps1 -Computer B -LocalAddress 192.168.30.20 -PeerAddress 192.168.30.10
```

**Chủ máy phải duyệt rule và đường dẫn program**, sau đó chạy PowerShell admin,
thêm `-Apply`. Script hỏi xác nhận từng rule. Có thể dùng `-Apply -WhatIf` để xem
trước. Agent không tự chạy Apply. Xem `Get-NetConnectionProfile`; nếu mạng đang
Public thì rule không hoạt động. Không tự đổi profile hay tắt Windows Firewall;
nhờ quản trị duyệt cấu hình Private cho LAN này. Chính sách outbound doanh nghiệp
có thể cần rule bổ sung được quản trị duyệt, đúng IP/cổng/program ở trên.

Dọn đúng các rule thử nghiệm sau khi chủ máy đồng ý:

```powershell
# Trên từng máy, dùng lại các tham số tương ứng:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/lan-firewall.ps1 -Computer A -LocalAddress 192.168.30.10 -PeerAddress 192.168.30.20 -Apply -Remove
```

Tên rule cố định `ThreeTView-LAN-A-Signal`, `ThreeTView-LAN-A-Media`,
`ThreeTView-LAN-B-Media`; không sửa/xóa các rule khác. Rule gắn đường dẫn binary,
nên phải duyệt lại sau khi chuyển thư mục/SDK.

## 6. Server và Host trên A

Terminal 1, foreground (không cài service):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-lan.ps1 -Role Server -Config .tools/lan-A/server.json
```

Kestrel chỉ bind IP được chỉ định; cấu hình localhost cũ giờ chỉ bind loopback
IPv4/IPv6, không ListenAnyIP. Kiểm tra `Get-NetTCPConnection -LocalPort 8443
-State Listen`. Host terminal 2 (bắt đầu trước Viewer):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-lan.ps1 -Role Host -Config .tools/lan-A/host.json `
  -Height 720 -Seconds 90 -AllowSoftware -TestId p720-static-01 `
  -Notes 'Ethernet; switch X; DPI 100%; idle LAN' -OutputDirectory artifacts/network/lan/p720-static-01-host
```

90 giây là ngân sách Host; Viewer bên dưới 60 giây, chừa thời gian kết nối/duyệt.
Server grant mặc định hết hạn sau 300 giây; mỗi lượt <=240 giây và không tăng
expiry khi resume. Chạy đúng một Host/Viewer cho mỗi cặp token.

## 7. Viewer trên B và duyệt thủ công

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-lan.ps1 -Role Viewer -Config .tools/lan-B/viewer.json `
  -Height 720 -Seconds 60 -AllowSoftware -TestId p720-static-01 `
  -Notes 'Ethernet; switch X; DPI 100%; idle LAN' -OutputDirectory artifacts/network/lan/p720-static-01-viewer
```

A phải hiện yêu cầu từ viewer-a; trước khi người A nhấn nút chấp thuận không có
capture/encoder hoặc media. Chủ A xác nhận đúng người B qua kênh độc lập rồi
nhấn **Approve view-only** trong cửa sổ Host. Không dùng auto-approval. B phải thấy
nội dung thật đang thay đổi trên desktop A. Dùng một cửa sổ văn bản đánh dấu lượt
thử ở A để xác nhận nguồn; không thay nguồn video bằng fixture tạo frame.
Đối chiếu log `SESSION_APPROVED`, `PEER_AUTHENTICATED`, `ICE_SELECTED ... host`,
`HOST_MEDIA_FORMAT`, `NETWORK_RESULT decoded/presented`. Cả URL/bindAddress phải
là LAN; đừng thay thành localhost. Không suy ra hai máy vật lý chỉ từ ICE host.
Candidate `prflx` cũng có thể xuất hiện sau ICE connectivity checks; kiểm tra IP/
port peer được chọn, không nhầm nó với TURN relay. LAN không cần external STUN
server; ICE vẫn dùng các thông điệp STUN giữa hai peer theo stack chuẩn.

## 8. Workload và ma trận 720p/1080p

Mỗi lượt dùng thư mục và TestId mới trên cả hai máy. Lặp 720 rồi 1080 (`-Height
1080`), mỗi độ phân giải Static, WindowDrag, DocumentScroll. Lặp >=3 lượt theo
cùng thời lượng và điều kiện. Chỉ chạy build/tests khác khi không benchmark.
Trên A, sau khi stream ổn định, chạy fixture địa phương, không có remote input:

```powershell
powershell -NoProfile -STA -ExecutionPolicy Bypass -File scripts/lan-workload.ps1 -Workload Static -Seconds 60
powershell -NoProfile -STA -ExecutionPolicy Bypass -File scripts/lan-workload.ps1 -Workload WindowDrag -Seconds 60
powershell -NoProfile -STA -ExecutionPolicy Bypass -File scripts/lan-workload.ps1 -Workload DocumentScroll -Seconds 60
```

Chọn **một** workload cho mỗi lượt; đồng bộ người vận hành để loại thời gian
startup/chuyển workload khỏi phân tích steady-state. Static trên A thật sự không
có viewer tự phản chiếu như thử hai tiến trình một máy. Fixture văn bản chỉ là
workload kiểm soát, không đại diện mọi ứng dụng. Không dùng DPI/resolution khác
mà không ghi vào Notes. Không tuyên bố 30/60 FPS nếu kết quả không đạt.

## 9. Ngắt, thu hồi và gián đoạn

Thử B kết nối nhưng A chưa duyệt; từ chối một lượt, kiểm tra không capture. Lượt
đã duyệt: nhấn Esc/đóng Host, xác nhận B dừng nhận **frame mới** (ảnh cuối có thể
còn trên cửa sổ), cả hai log kết thúc và token phiên cũ không resume. Phiên mới
luôn phải xin duyệt mới. Tắt foreground server bằng Ctrl+C: media phải dừng khi
lease mất, không gửi tiếp khi không xác nhận được quyền; server khởi động lại
không giữ grant và phải có phiên mới.

Để thử signaling reconnect có kiểm soát, sao chép **cấu hình viewer riêng trên B**
trong thư mục ACL đã bảo vệ, thêm `testSignalingCuts: 3` và chạy lượt 60 giây mới.
Đây là hook chẩn đoán đã tồn tại, chỉ ngắt signaling của chính tiến trình; không
là mất mạng thật. Giữ `diagnosticOwnership: true`, không tự sửa nonce/fingerprint.
Ngắt cable/Wi-Fi hoặc disable adapter chỉ do người vận hành tại chỗ cho phép,
không thực hiện qua kênh điều khiển từ xa. Kiểm tra phục hồi an toàn hoặc lỗi rõ
ràng, không quay lại sau revoke/expiry. Không xem synthetic loss là Internet.

Lặp ít nhất 10 lượt tiến trình mới connect/approve/disconnect và >=5 reconnect
trong cùng tiến trình (hook tối đa budget hiện tại: 5 cuts). Ghi counts lúc
startup, sau warmup, từng cleanup và full cleanup. So sánh Windows cũ/mới bằng
cùng binary/điều kiện. Không đóng handle nội bộ Windows. Event tăng không giới hạn
là **commercial release blocker**, không tự coi là cache vô hại.

## 10. Thu thập và diễn giải

Mỗi Role tự lưu inventory phần cứng/OS/NIC/link/source/Notes (không chứa token),
stdout/stderr, CSV capture/encode, transport, presentations, resources, threads,
ownership và delay. Mang **chỉ thư mục artifacts lượt thử** về máy phân tích qua
kênh cho phép; không gửi config, PFX hay desktop snapshot.

```powershell
python scripts/profile-network.py artifacts/network/lan/p720-static-01-host artifacts/network/lan/p720-static-01-viewer
```

FPS: dùng chênh bộ đếm capture_attempts/captured_frames/encoder_inputs/encoded_frames
trên host.csv trong khoảng steady-state; decoded/presented ở viewer.csv. Tính
delta count / delta elapsed_s, không gán FPS từ tham số target. `NETWORK_RESULT`
cho active FPS. `profile-summary.json` có mean/p50/p95/p99 stage/gap; bỏ startup
gap đầu và ghi số frame/capture miss/drop reasons/queue depth riêng. host resources
cột presented_frames thực tế theo counter encoder trong Role host, không phải
host đang hiển thị remote video.
Mục `counter_rates_per_second` tính rate từ các cặp sample liên tiếp, tách từng
file attempt khi reconnect; RTP là packet/giây, không phải frame/giây. Rate trung
bình theo interval không thay thế phép tổng frame/tổng thời gian cho toàn lượt.

RTT là probe chẩn đoán, jitter/loss từ receiving/RTCP, bitrate thực từ byte delta
chứ không phải target. Receiver hiện yêu cầu trần 6 Mbit/s; Balanced target ban
đầu 8 Mbit/s không đảm bảo output 8 Mbit/s. CPU chuẩn hóa toàn máy, RAM private
bytes và working set, threads/GDI/USER/handle types cần xem cả active và cleanup.
UI vẫn tồn tại khi worker báo full cleanup; object UI lúc đó không tự là leak.

Hai máy dùng QPC khác nhau: không trừ trực tiếp timestamp hai máy, không chỉ tin
NTP. Dùng delay.csv estimate có clock_uncertainty_ms theo từng sample, báo cả
phân bố uncertainty; RTT/2 không bảo đảm đường truyền đối xứng. Present return
không là scanout/photon; muốn capture-to-visible cần thiết bị/phương pháp optical
riêng. Không cộng các interval chồng lấp như sendFrame và send callbacks.

## 11. Hardware qualification, nếu có máy phù hợp

Chạy trước trên desktop được đồng ý tại từng máy:

```powershell
build/network/bin/Release/3TView.MediaProbe.exe --allow-software --seconds 10 --csv artifacts/engine/lan-codec-software.csv
# Strict hardware encoder: KHÔNG --allow-software; thiếu hardware MFT là BLOCKED, không phải pass:
build/network/bin/Release/3TView.MediaProbe.exe --seconds 10 --csv artifacts/engine/lan-codec-hardware.csv
```

Trong network, bỏ `-AllowSoftware` trên Host để thử strict hardware. Cần log MFT
đã chọn, input D3D11/CPU, real H.264 output và decoder/present hoạt động; so sánh
FPS/CPU/Map-readback/latency cùng workload. Không kết luận từ tên GPU hay attribute.
DXGI decoded surfaces chỉ chứng minh output GPU-backed, chưa chứng minh silicon
decode; decoder đang dùng Microsoft H.264 và không có tùy chọn chọn vendor decoder.
Qualification silicon decode/encode cần ETW/GPU engine evidence phù hợp. Nếu
counter/driver không hỗ trợ, đánh dấu UNVERIFIED. Không thêm surface pool lớn hoặc
rewrite core để ép máy cũ hỗ trợ. Xem giới hạn sample ownership trong report cũ.

## 12. Xử lý sự cố và security regression

Không connect: kiểm tra assigned IP/DNS, server bind, port, Private profile,
đường dẫn program firewall, AP isolation/VPN. Có signaling nhưng không video:
kiểm tra host duyệt, UDP 50000–50009, ICE_SELECTED host candidate, codec init,
desktop unlock. Dùng `Test-NetConnection A -Port 8443` chỉ xác nhận TCP, không
xác nhận TLS/identity/video. Không dùng bypass certificate trong troubleshooting.

TLS lỗi: đồng hồ, SAN, file CA, leaf pin, chứng chỉ 7 ngày hết hạn, gói đúng lượt,
PFX/password đúng ở A. Provision lại nếu cần; không sửa flags xác minh. Token lỗi:
đúng role/device, không trùng tiến trình đăng ký, không copy host token qua B.
Timeout/grant expired: ghi log, dừng, tạo phiên mới và duyệt lại.

Hồi quy trên A và B, không chạy đồng thời benchmark:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-network.ps1 -Test
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-security-smoke.ps1 -OutputDirectory artifacts/network/lan-security
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/network-reliability.ps1 -Seconds 8 -SkipBaseline -OutputDirectory artifacts/network/lan-regression
```

Giữ các test sai pin/CA/hostname/token, preapproval, expiry, nonce/fingerprint
immutability, revoke khi reconnect và cancellation. Những test này là hồi quy
địa phương; phải kiểm tra thêm revoke/cleanup trên cặp máy thật.

## 13. Biên bản chấp nhận và giới hạn

Ghi PASS/FAIL/UNVERIFIED cho từng mục: hai máy vật lý khác nhau; IP LAN thực;
TLS/CA/pin hợp lệ; trước duyệt không capture; chấp thuận thủ công; B thấy desktop
thật A; 720/1080 × ba workload đủ thông số; revoke dừng frame mới; gián đoạn an
toàn; queues <=3; hồi quy pass; counts sau nhiều lượt. Lưu operator, ngày/giờ,
TestId, source/hash binaries, cả hai inventories/logs/CSVs, lỗi và uncertainty.
Không có bằng chứng thì giữ UNVERIFIED, không tự chuyển phase gate.

Kiểm tra riêng các helper trên một máy (không phải chứng nhận LAN):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-lan-tools.ps1
# Dùng IP thật được gán cho máy hiện tại; harness cố ý đặt cả hai role trên máy này:
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/lan-launcher-smoke.ps1 -LocalAddress 192.168.30.10 -OutputDirectory artifacts/network/lan-launcher-local
```

Harness thứ hai provision credential riêng, kiểm tra TLS/ICE/launcher/inventory,
chỉ nhấn nút duyệt đang hiển thị trong test, không thêm auto-approval vào sản phẩm.
Không dùng kết quả này thay chấp thuận thủ công giữa A/B thật.

WinHTTP/WebIO giữ khoảng một Event/reconnect sau warmup trên máy cũ vẫn là vấn đề
mở; heap attribution và soak dài còn thiếu. Giữ đây là release gate nếu tiếp tục
tăng. Không gọi an toàn/vô hại chỉ vì 60 giây hoặc ba phút không crash. Tin vào
signaling để bind danh tính peer là giả định an ninh; mã hóa DTLS không tự chứng
minh đúng người. Chưa có enrollment/rotation/update/signing/commercial hardening.
