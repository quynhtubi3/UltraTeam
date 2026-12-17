# NovaRemote — Báo cáo Phase 3D (2026-10-29)

Mục tiêu: chuyển NovaRemote thành sản phẩm remote desktop qua Internet cho người dùng phổ
thông, không phải cấu hình WSS/pin/IP/STUN/TURN/port/JSON thủ công; giữ nguyên kiến trúc
DXGI/D3D11/H.264/WebRTC/WPF và kênh điều khiển từ xa hiện có.

## 1. Kết quả kiểm thử thực tế (chạy trên máy hiện tại)

| Bộ kiểm thử | Lệnh | Kết quả |
|---|---|---|
| Signaling | `dotnet test server/NovaRemote.Signaling.Tests -c Release` | **55/55 pass** (19 s) |
| Desktop | `dotnet test desktop/NovaRemote.Desktop.Tests -c Release` | **25/25 pass** (16 s) |
| Native network | `ctest --test-dir build/network -C Release` | **11/11 pass** (31 s) |
| E2E cục bộ | `powershell -File scripts/desktop-local-e2e.ps1` | **PASS** (xem mục 2) |
| Publish self-contained | `scripts/publish-desktop.ps1 -Diagnostic` | **PASS**, chạy được bằng double-click |

Đây là kết quả cục bộ, không phải benchmark Internet. Không có số liệu FPS/latency/packet-loss
qua Internet nào được tạo ra trong báo cáo này.

## 2. E2E cục bộ (signaling thật, TLS thật, app thật)

Bằng chứng: `artifacts/desktop/e2e-20261029-171151` (bị .gitignore, lưu cục bộ).

- view-only: encoded=298, decoded=310, presented=310, **input_applied=0** → không có input lọt.
- view-control: encoded=308, decoded=289, presented=289, **input_applied=7, key=2, mouse=5**;
  con trỏ đích khớp chính xác (960,863); click đến sink foreground.
- Kết nối lại sau khi host `ResumeHost`: xác thực lại bằng đúng mật khẩu + phê duyệt mới.
- Xoay mật khẩu (`RegeneratePassword`): thu hồi phiên đang chạy, mật khẩu cũ bị từ chối.
- Sai mật khẩu: bị từ chối, không mở hộp phê duyệt trên host.
- Host từ chối: viewer nhận "Máy bên kia đã từ chối yêu cầu.".
- Mật khẩu hết hạn (6 s): bị từ chối, không mở hộp phê duyệt.

Ghi chú trung thực: trong hai lần chạy đầu, con trỏ vật lý của máy bị di chuyển độc lập
(đo được drift khi không có phiên). Harness được sửa để coi khẳng định vị trí con trỏ là
"không kết luận" khi phát hiện drift, còn **bộ đếm phía host (`input_applied`) vẫn là khẳng
định có thẩm quyền**. Không nới lỏng bất kỳ kiểm tra an toàn nào (view-only vẫn phải
`input_applied=0`).

## 3. Hạng mục đã hoàn thành

### 3D.1 Signaling bền vững
- `DesktopDirectory` lưu đĩa (JSON, ghi nguyên tử, quyền 0600, giới hạn 4 MiB, quarantine
  file hỏng); chỉ lưu hash SHA-256 và PBKDF2, không lưu token/mật khẩu dạng rõ.
- Khởi động lại signaling không mất danh tính thiết bị; lỗi ghi → `/ready` trả 503.
- Presence xác thực theo đúng ID thiết bị (`/desktop/presence`), không cho liệt kê ID.
- Giới hạn tần suất enroll/presence/global; khóa thử mật khẩu theo host; challenge 30 s;
  mật khẩu tạm mặc định 600 s; phê duyệt thủ công vẫn bắt buộc dù mật khẩu đúng.
- `/health`, `/ready`; log không chứa token/mật khẩu/SDP.
- `ServerConfiguration.Validate` fail-closed: proxy chỉ tin IP khai báo, buộc loopback khi
  `BehindProxy`, không cho bật enrollment chung credential legacy, kiểm tra lifetime.

### 3D.2 Gói triển khai public server
- `deploy/signaling/nova-signaling.service` (systemd hardening, user riêng, StateDirectory).
- `deploy/signaling/server.json.example`, `nova-signaling.env.example`.
- `deploy/nginx/nova-signaling.conf.example` (TLS, WSS upgrade, timeout WS dài, forwarded
  proto, ACME, proxy_pass loopback).
- `deploy/firewall/ufw-nova.sh`, `deploy/README.vi.md` (quy trình đầy đủ tiếng Việt).

### 3D.3 TURN ngắn hạn
- Signaling cấp credential coturn per-session (REST: `expiry:identity` + HMAC-SHA1), chỉ
  gửi trong thông điệp `approved`; secret chỉ nằm phía server.
- Native dùng `iceServers` từ phê duyệt khi có; vẫn từ chối TURN TCP/TLS (build UDP-only).
- `deploy/coturn/turnserver.conf.example`: `use-auth-secret`, port range, quota, giới hạn
  băng thông, chặn peer private/link-local/multicast.
- Không có credential TURN cố định nào nhúng trong ứng dụng Windows.

### 3D.4 Bootstrap client
- `embedded-endpoint.json` (template chưa cấu hình) + `EndpointResolver`: profile thủ công →
  cache đã ký (24 h) → tải tài liệu đã ký qua TLS công cộng → pin nhúng.
- Tài liệu endpoint ký ECDSA P-256/SHA256, domain separation `NovaRemote.Endpoint.v1\n`,
  có hạn dùng/serial; kiểm tra chữ ký + môi trường trước khi dùng.
- Bộ pin 1–4 cho phép xoay chứng chỉ không làm hỏng client; native và managed TLS đều chấp
  nhận cả bộ pin; Settings cho nhập nhiều pin.
- Dev/staging/production tách biệt; profile sản phẩm bắt buộc TLS công cộng, không loopback,
  không CA riêng.
- Lỗi tiếng Việt rõ ràng; preflight presence báo máy bên kia ngoại tuyến; retry 2 s khi
  signaling chập chờn; UI hiển thị "P2P trực tiếp" hoặc "qua TURN relay".

### 3D.5 Hiệu năng/telemetry
- Giữ nguyên pipeline; thêm sự kiện `connection` (direct/relay, loại candidate) tới UI.
- Không tạo số đo Internet giả; chỉ số cục bộ từ E2E được ghi lại.

### 3D.6 Kiểm thử
- `Phase3DTests` (9): lưu đĩa không lộ secret, quarantine, đếm thử sai bền vững, HMAC TURN,
  ICE trong approval không lộ secret, presence, từ chối cấu hình không an toàn, cấu hình an
  toàn, chống sửa tài liệu endpoint.
- `EndpointResolverTests` (8): manual, cache, fetch, pin rotation, cache giả, profile dev.
- `EnrollmentIntegrationTests`: presence trước/sau khi host online; enroll với bộ pin xoay.

## 4. UNVERIFIED — cần môi trường bên ngoài

- VPS Ubuntu thật, DNS công khai, chứng chỉ TLS công cộng và tự động gia hạn.
- coturn trên IP công cộng: NAT traversal, relay thực, quota/băng thông thực tế.
- P2P/TURN qua Internet: latency, FPS, packet loss, nhiều thiết bị, mạng doanh nghiệp/NAT đối xứng.
- Xoay chứng chỉ thật khi client đang chạy lâu dài; cache/bootstrap trong điều kiện mạng thật.
- Soak test dài, khôi phục sau reboot, backup/rollback trên hệ thống thật.
- Ký số executable/installer, cài đặt im lặng, cập nhật tự động.
- IME UniKey và các bộ gõ khác trên máy host thật (kiểm thử vật lý, không chạy trong phiên này).

## 5. Điểm chặn cần chủ dự án quyết định

1. Tên miền + bản ghi DNS cho signaling và TURN.
2. VPS/Ubuntu LTS (hoặc hạ tầng tương đương) và quyền mở port 443/3478/49160–49200.
3. Chứng chỉ TLS công cộng (ACME) và email/điều khoản CA.
4. Khóa ký endpoint (sinh offline, giữ bí mật) + pin chứng chỉ được nhúng vào bản phát hành.
5. Secret coturn và cách phân phối an toàn cho server.
6. Chứng chỉ ký mã (code signing) nếu muốn phân phối không bị SmartScreen cảnh báo.

Không có hành động nào trong số trên được thực hiện: không cấp phát hạ tầng trả phí, không
sửa DNS, không mở port, không tạo secret thật trong repository.

## 6. Cách chạy cục bộ

```powershell
# Kiểm thử
.\.tools\dotnet10\dotnet.exe test server/NovaRemote.Signaling.Tests -c Release
.\.tools\dotnet10\dotnet.exe test desktop/NovaRemote.Desktop.Tests -c Release
.\.tools\cmake\cmake\data\bin\ctest.exe --test-dir build/network -C Release

# E2E (cần phiên desktop tương tác)
powershell -ExecutionPolicy Bypass -File scripts/desktop-local-e2e.ps1

# Publish gói cục bộ (chưa cấu hình endpoint thật)
powershell -ExecutionPolicy Bypass -File scripts/publish-desktop.ps1 `
  -OutputDirectory artifacts/desktop/publish-phase3d -Diagnostic
```

Triển khai thật: xem `deploy/README.vi.md`. Ứng dụng **chưa** được coi là "tự động hoàn
toàn" cho tới khi endpoint dịch vụ tin cậy được cấu hình và xác minh thực tế.
