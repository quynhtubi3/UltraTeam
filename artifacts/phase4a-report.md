# NovaRemote — Báo cáo Phase 4A (2026-10-29)

Mục tiêu: đưa NovaRemote thành sản phẩm người dùng Windows thông thường có thể cài
và dùng, không viết lại kiến trúc DirectX/H.264/WebRTC/WPF/định danh/xác thực/
signaling. Báo cáo chỉ ghi nhận những gì đã chạy thực tế; hạng mục cần hạ tầng hoặc
phê duyệt của người vận hành được liệt kê là **CHƯA XÁC MINH**.

## 1. Kết quả kiểm thử thực tế

| Bộ kiểm thử | Lệnh | Kết quả |
|---|---|---|
| Signaling | `dotnet test server/NovaRemote.Signaling.Tests -c Release` | **58/58 PASS** |
| Desktop | `dotnet test desktop/NovaRemote.Desktop.Tests -c Release` | **29/29 PASS** |
| Native network | `ctest --test-dir build/network -C Release` | **11/11 PASS** |
| Pipeline phát hành | `scripts/build-release.ps1` | **PASS** (native, test, publish, portable, Inno Setup, manifest) |
| Cài đặt im lặng | `NovaRemote-Setup.exe /VERYSILENT` | **PASS**, exit 0, 413 tệp, 155.644.302 byte |
| Cài đè cùng phiên bản | Chạy lại bộ cài trên bản đã cài | **PASS**, exit 0, không nhân đôi shortcut |
| Gỡ cài đặt | `unins000.exe /VERYSILENT` | **PASS**, exit 0, xóa sạch thư mục app/shortcut/registry |
| Cài lại từ trạng thái sạch | Setup + `/TASKS=desktopicon` | **PASS**, shortcut Desktop đúng đích, gỡ xóa sạch |
| Khởi chạy app đã cài | `NovaRemote.exe --diagnostic-profile <tạm>` | **PASS**: cửa sổ `NovaRemote`, đóng êm, exit 0 |
| Kiểm tra TLS/token tiêu cực | `scripts/network-security-smoke.ps1` | **5/5 PASS**: sai pin/chuỗi/hostname/root/token đều bị từ chối |
| Đo lưu giữ signaling | `scripts/signaling-retention.ps1` | 15 chu kỳ; WinHTTP 60 mở/60 đóng/0 lỗi |

Máy kiểm định: Windows 10 Pro Education 22H2 x64 (10.0.19045), tài khoản hiện tại
chạy **không nâng quyền** (không UAC), dù tài khoản thuộc nhóm Administrators.
Log cài/gỡ: `artifacts/phase4a-installer-qualification/` (bị `.gitignore`).

## 2. Gói phát hành cuối

- Thư mục: `artifacts/release/NovaRemote-1.0.0-preview.1/`
- Commit nguồn: `94959a7bd000f1c8d312c16be280d09610cb6330` (cây sạch khi đóng gói)
- Thời điểm đóng gói (UTC): `2026-10-29T13:18:34Z`
- Phiên bản hiển thị: `1.0.0-preview.1`; FileVersion/AssemblyVersion `1.0.0.0`
- Bộ cài: `NovaRemote-Setup.exe`
  - 47.162.918 byte (45,0 MiB), SHA256 `43db479f35c269df05a79553a4b3758791260da127bec3479123cef61f4a8cfd`
  - Inno Setup 6.7.3; `VersionInfoProductVersion` phải là số bốn phần nên metadata
    nhị phân dùng `1.0.0.0`, còn tên phiên bản hiển thị vẫn là `1.0.0-preview.1`.
- Portable: `NovaRemote-Portable-1.0.0-preview.1.zip`
  - 64.886.312 byte (61,9 MiB), SHA256 `1264859de5f591dcc6c9e25f6fd22e5eda96915a31dc25aaf8b77f997c73d203`
- Manifest: `release-manifest.json` (411 tệp payload), SHA256 `a3407c9dbf85923da75730a09bef9032b48d877a9bc3744317ff46a3ec4d74fd`
- `version.json`, SHA256 `9b3197c13efca03c9a9f704c44fadac880e5a1f6f659755dca6c1f08b1b97efd`
- `NovaRemote.exe` và `engine/NovaRemote.Network.exe`: FileVersion `1.0.0.0`,
  ProductVersion `1.0.0-preview.1`.
- Chữ ký Authenticode: **NotSigned**.
- Quét bí mật của pipeline: không phát hiện khóa riêng, TURN secret, token hay tệp
  cấu hình bí mật trong payload.
- Endpoint công cộng: **CHƯA CẤU HÌNH** (`publicServiceConfigured=false`).

## 3. Hạng mục đã hoàn thành

### 4A.1 Phiên bản và định danh
- `version.props` là nguồn duy nhất; app, engine, installer và manifest dùng cùng
  `1.0.0-preview.1`. Commit được nhúng vào metadata; build từ chối cây bẩn nếu
  không có `-AllowDirty`.

### 4A.2 Bộ cài per-user
- `installer/NovaRemote.iss`: Inno Setup 6, `PrivilegesRequired=lowest`, cài vào
  `%LOCALAPPDATA%\Programs\NovaRemote`, Start Menu + shortcut Desktop tùy chọn,
  không service/task/autostart/firewall rule.
- Gỡ cài đặt giữ `%LOCALAPPDATA%\NovaRemote` mặc định; chỉ xóa khi người dùng
  chọn rõ ràng, chế độ silent luôn giữ.
- Giao diện tiếng Việt (`Vietnamese.isl`) mặc định, kèm tiếng Anh.
- Icon gốc `assets/NovaRemote.ico`; tài liệu cài đặt tiếng Việt
  `installer/README-VI.md`; đã xem giấy phép Inno Setup và giữ ghi công.

### 4A.3 An toàn tường lửa
- Không thêm quy tắc tự động, không tắt tường lửa, không nâng quyền im lặng.
- Script chỉ lập kế hoạch mặc định; quy tắc (nếu có) giới hạn theo chương trình và
  profile Private/LocalSubnet, cần người vận hành xác nhận.

### 4A.4 Hạ tầng Ubuntu LTS
- `deploy/` gồm systemd unit đã siết quyền, Nginx HTTPS/WSS mẫu, gia hạn TLS,
  coturn REST secret, UFW, backup/rollback, health timer, journald retention.
- `deploy/scripts/nova-preflight.sh` và `nova-turn-check.sh` kiểm tra cấu hình
  thật nhưng **không tự mở cổng, không mua VPS, không đổi DNS**.

### 4A.5 Endpoint phát hành có chữ ký
- `--sign-endpoint`, `--verify-endpoint`, `--verify-embedded`; pin 1–4, P-256,
  domain separation, hạn dùng/serial.
- `scripts/prepare-release-endpoint.ps1` chỉ áp dụng cấu hình sau khi xác minh chữ
  ký và từ chối khóa riêng; bản dựng hiện tại vẫn là template chưa cấu hình.

### 4A.6 Cứng hóa phát hành
- Mỗi lần kết nối lại để lại một Event không tên do `webio.dll` tạo trong pha TLS
  response; handle WinHTTP của ứng dụng vẫn cân bằng. Xem
  [báo cáo retention](phase4a-retention-report.md).
- Không đóng handle mờ, không thay bằng cache phiên, không nới TLS để che lỗi.
- Công cụ tái lập: `scripts/signaling-retention.ps1`.

## 4. Kiểm định bộ cài trên máy thật

Thực hiện sau khi người vận hành phê duyệt cài Inno Setup và chạy thử cài/gỡ:

1. **Cài lần đầu**: exit 0; 413 tệp; `%LOCALAPPDATA%\Programs\NovaRemote` có
   `NovaRemote.exe`, `engine\NovaRemote.Network.exe`, `unins000.exe`, `version.json`.
   Khóa HKCU hiển thị `NovaRemote 1.0.0-preview.1`. Shortcut Start Menu trỏ đúng
   `NovaRemote.exe`; shortcut Desktop không tạo mặc định.
2. **Không thay đổi hệ thống**: 0 service, 0 scheduled task, 0 mục Run, 0 quy tắc
   tường lửa tên NovaRemote.
3. **Dữ liệu người dùng**: `%LOCALAPPDATA%\NovaRemote\identity.dpapi` giữ nguyên
   SHA256 `3E0119A42A026D677D595C79E128CEFEFAC6932F5629CEDA23E20182CA2F04A2`
   qua cài, cài đè và gỡ.
4. **Chạy app đã cài**: cửa sổ `NovaRemote` mở với profile chẩn đoán tạm, đóng êm
   exit 0; không dùng danh tính thật trong lúc kiểm thử.
5. **Cài đè cùng phiên bản**: exit 0; vẫn 413 tệp, 2 mục Start Menu, không nhân
   đôi shortcut, dữ liệu không đổi.
6. **Gỡ cài đặt**: exit 0; xóa thư mục app, shortcut Start Menu và khóa HKCU;
   `identity.dpapi` vẫn còn. Log có hai dòng "Failed to delete directory (145),
   will retry later" do uninstaller đang tự xóa thư mục chứa chính nó; Inno retry
   thành công và thư mục đã biến mất.
7. **Cài lại từ trạng thái sạch** với `/TASKS=desktopicon`: exit 0; shortcut
   Desktop trỏ đúng đích; gỡ lần hai xóa cả shortcut Desktop, Start Menu và
   registry; dữ liệu vẫn giữ nguyên.

Lỗi thật đã phát hiện và sửa trong quá trình kiểm định:

- Inno từ chối `VersionInfoProductVersion=1.0.0-preview.1` → dùng FileVersion số.
- Inno đệm khoảng trắng vào trường version → chuẩn hóa trước khi so sánh.
- Định danh `x64` bị cảnh báo lỗi thời → đổi sang `x64os`.
- `ISCC.exe` không có FileVersion → đọc `DisplayVersion` từ registry để báo đúng
  Inno Setup 6.7.3 trong manifest/tool inventory.

## 5. Điểm chặn còn lại và việc cần người vận hành cung cấp

1. **Chưa ký Authenticode**: cần chứng chỉ ký của tổ chức và quy trình bảo vệ khóa
   riêng; SmartScreen chưa được kiểm định.
2. **Chưa có dịch vụ công cộng**: VPS Ubuntu, DNS, chứng chỉ TLS công cộng,
   coturn thật và endpoint đã ký do người vận hành cung cấp.
3. **Lưu giữ Event của Windows WebIO**: chưa có cách sửa ở tầng ứng dụng nếu không
   thay WinHTTP; là hạn chế bên ngoài, không phải rò rỉ handle của NovaRemote.
4. **Chưa kiểm định trên tài khoản Windows chuẩn không thuộc nhóm Administrators**,
   Windows 11 thật, hoặc nâng cấp từ bản cũ hơn (chưa có bản cũ).
5. **Chưa kiểm định giao diện wizard tương tác và SmartScreen**; các lần cài đều
   dùng `/VERYSILENT`.

## 6. CHƯA XÁC MINH

- Hai máy vật lý qua LAN/Internet, NAT đối xứng, TURN relay thật, chất lượng
  FPS/latency/mất gói.
- Endpoint bootstrap và chữ ký trên hạ tầng thật; xoay chứng chỉ khi client chạy dài.
- Soak test dài, khôi phục sau reboot, backup/rollback trên hệ thống thật.
- Bộ gõ tiếng Việt/IME trên máy host vật lý.
- Cài đặt trên Windows 11 và tài khoản người dùng chuẩn.

Không có tuyên bố sẵn sàng thương mại cho tới khi các mục trên được cấp quyền và
kiểm chứng.
