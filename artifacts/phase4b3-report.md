# Phase 4B.3 — Báo cáo kiểm toán bảo mật và phát hành trước triển khai công khai

> Trạng thái: **CỤC BỘ PASS / HẠ TẦNG CÔNG CỘNG CHƯA XÁC MINH / GO CÔNG KHAI = NO-GO**.
> Không có VPS, DNS, cổng công cộng, certificate hay TURN nào được tạo trong phase
> này. Mọi mục phụ thuộc Internet giữ nguyên **CHƯA XÁC MINH** cho tới khi chạy
> trên hạ tầng thật và lưu bằng chứng.

## 1. Checkpoint và bản phát hành

| Hạng mục | Giá trị |
| --- | --- |
| Commit nguồn | `986cadff7dc67a9586c436c4506e4de9203e2bb1` |
| Cây làm việc khi build | sạch (`sourceDirty=false`) |
| Phiên bản | `1.0.0-preview.1`, kênh `Preview` |
| `signed` | `false` (không Authenticode) |
| `publicServiceConfigured` | `false` (endpoint nhúng rỗng, đúng chủ đích) |
| Bộ test | Signaling 65/65, Desktop 29/29, Native 11/11 |
| Template triển khai | 165 PASS / 0 FAIL |
| Self-test mã hóa backup | 6 PASS (gpg; `age` chưa có trên máy test) |
| Payload | 411 tệp; mọi SHA256 trong manifest khớp |

| Tệp | Kích thước | SHA256 |
| --- | ---: | --- |
| `NovaRemote-Setup.exe` | 47.161.537 bytes | `a2525f0f909e9fa6be98870ffc6dd6a1f5c94d599b20b6af2b404f4ebf014aa7` |
| `NovaRemote-Portable-1.0.0-preview.1.zip` | 64.886.304 bytes | `f16c0004b00a2db229e161b27ec8c2f468bf68bdb6c42653812a9b40cdb9ad32` |
| `portable/version.json` | — | `c602ec599dd0d83b30276e02eda4030cc9100d5ccaf6d5164175104eacf968b7` |

Thư mục: `artifacts/release-phase4b3/NovaRemote-1.0.0-preview.1/`.
Manifest ghi công cụ: .NET SDK 10.0.403, CMake 3.31.6, Inno Setup 6.7.3.

## 2. TURN credential hết hạn trong phiên dài (đã sửa)

**Nguyên nhân:** `credentialSeconds=600` trong khi `sessionSeconds=3600`. coturn
kiểm tra hạn trong username REST ở mọi request; libjuice làm mới allocation bằng
đúng credential nhận lúc tạo và không thể xác thực lại giữa phiên. Sau 600 giây,
relay chết dù phiên vẫn hợp lệ.

**Sửa (fail-closed, không cấp credential vĩnh viễn):**

- `credentialSeconds` mặc định 3600 trong template.
- `ServerConfiguration.Validate` từ chối khởi động nếu
  `credentialSeconds < sessionSeconds`.
- Credential vẫn bị chặn trên bởi hạn phiên (`TurnCredentials.Issue` lấy
  `min(now+credentialSeconds, session.Expires)`).
- Resume cấp lại credential cho lần ICE kết nối lại.

**Test mới (Signaling):** credential phủ toàn phiên dài; hạn credential bằng hạn
phiên; cấu hình vi phạm bị từ chối; resume cấp credential mới; không cấp
`iceServers`/secret trước khi host chấp thuận và chỉ cho người tham gia hợp lệ.
Đây là bằng chứng logic/protocol cục bộ; **chưa** phải bằng chứng relay thật.

## 3. Enrollment, lạm dụng, rate limit, quyền lưu trữ

- Đăng ký công khai là opt-in; `allowLegacyCredentials=false` bắt buộc khi bật
  enrollment; P-256 challenge dùng một lần, hết hạn 30 giây.
- Thiết bị hết hạn sau 30 phút kể từ kích hoạt (giới hạn thời gian của tấn công
  làm đầy 1024 slot); mật khẩu tạm 600 giây; PBKDF2 100.000 vòng; token lưu
  SHA-256; sai 5 lần/phút bị khóa đến hết phút.
- Kestrel: 120 request/phút/IP toàn cục, 12/phút enrollment, 30/phút presence.
- **Mới:** Nginx `limit_req`/`limit_conn` theo IP — `/ws` 6 r/s (burst 12), tối đa
  32 kết nối/IP; `/desktop/` 10 r/s (burst 20). Đây là ngưỡng khởi đầu chưa đo;
  thiết bị sau cùng IP NAT chia sẻ bucket.
- Quyền: `server.json` 0640, env 0600, state dir 0700, file state 0600 trên Unix;
  preflight kiểm tra các mode này.

Rủi ro còn lại: tấn công phân tán vẫn có thể làm đầy 1024 slot trong cửa sổ 30
phút; chưa có CAPTCHA/allowlist. Giảm thiểu bằng giám sát số thiết bị và giới hạn
biên; chưa có bằng chứng chịu tải thật.

## 4. Backup mã hóa khóa công khai

- `nova-backup-crypto.sh` (mới) hỗ trợ `age` và `gpg`, recipient đọc từ
  `NOVA_BACKUP_CRYPTO`/`NOVA_BACKUP_RECIPIENT` hoặc
  `/etc/nova-signaling/backup-recipient` (root:root, 0600, đúng một dòng).
- `backup.sh` mã hóa trước khi ghi đĩa qua pipe, ghi `.partial` rồi đổi tên; nếu
  chưa cấu hình recipient thì ghi plaintext kèm cảnh báo rõ ràng.
- `restore.sh` xác minh SHA256 trên ciphertext, giải mã vào `mktemp -d /var/tmp`
  mode 700, dọn khi thoát, rồi mới kiểm tra traversal và giải nén.
- `scripts/test-backup-crypto.sh`: round-trip gpg, từ chối recipient sai, ciphertext
  không chứa plaintext, phát hiện sửa 16 byte, parse tệp recipient chặt. Test còn
  phát hiện một lỗi thật: lệnh `chmod` cuối hàm từng che exit code của gpg khi
  giải mã hỏng — đã sửa bằng `|| return 1`.
- `age` chưa được cài trên máy test nên nhánh age chưa chạy; coi là **CHƯA XÁC
  MINH** cho tới khi chạy trên VPS.

## 5. Endpoint đã ký, khóa công khai, pin, serial và hạn

- `EndpointBootstrap.TryValidate`: URL `wss://host/ws` không query/fragment/
  loopback; 1–4 pin 64 hex không trùng; `serial >= 1`; `NotAfter >= now`;
  `NotBefore <= now+5 phút`; thời hạn tối đa 400 ngày.
- `EndpointTool` từ chối private key, yêu cầu public key P-256 SPKI; `--verify-embedded`
  kiểm tra chữ ký, môi trường và giao pin giữa trust anchor và tài liệu.
- **Mới:** `prepare-release-endpoint.ps1` khi ghi đè trust anchor đã cấu hình
  (`-Apply -Force`) bắt buộc tài liệu mới còn ít nhất một pin của trust anchor
  hiện tại (`pin-continuity`); nếu không, máy khách chỉ còn pin nhúng cũ sẽ mất
  kết nối.
- Test mới: `Sign` từ chối serial 0, tài liệu hết hạn, `NotBefore` quá xa, thời
  hạn >400 ngày, pin sai độ dài/trùng; `TryVerify` từ chối các payload tương ứng
  kể cả khi chữ ký hợp lệ.
- Hạn chế đã ghi nhận: máy khách không so sánh `serial` giữa các lần tải, nên
  không có chống rollback cục bộ; `serial` chỉ ràng buộc quy trình vận hành.

## 6. Quét bí mật trong gói phát hành

Đã quét toàn bộ `artifacts/release-phase4b3/`:

- Không có tệp `*.pfx`, `*.p12`, `*.pem`, `*.key`, `*.snk`, `server.json`,
  `secret*.json`, `.env*`.
- Không có khối PEM private key thực (header + base64 + footer), không có
  `AGE-SECRET-KEY-1`, không có `static-auth-secret=`.
- `NovaRemote.Network.exe` có các **nhãn chuỗi** `BEGIN ... PRIVATE KEY` do thư
  viện mật mã đóng gói (không phải khóa); quét khối PEM xác nhận không có khóa.
- `embedded-endpoint.json` vẫn rỗng: `url=""`, `pins=[]`, `signingPublicKey=""`;
  bản dựng nhúng nó vào `NovaRemote.Endpoint.dll` và DLL phát hành không chứa
  chuỗi `wss://`.

Quét tĩnh này không thay thế kiểm tra mã độc/chữ ký số.

## 7. Bảng GO/NO-GO

| # | Hạng mục | Trạng thái | Bằng chứng |
| --- | --- | --- | --- |
| 1 | Checkpoint Git sạch, build `sourceDirty=false` | **PASS cục bộ** | commit `986cadf`, manifest |
| 2 | Signaling 65/65, Desktop 29/29, Native 11/11 | **PASS cục bộ** | manifest, test logs |
| 3 | Template triển khai 165/165 | **PASS cục bộ** | `scripts/test-deploy-templates.ps1` |
| 4 | TURN credential phủ toàn phiên + fail-closed + resume | **PASS cục bộ** | unit/protocol tests |
| 5 | Nginx limit_req/limit_conn | **PASS cấu hình** | template + preflight |
| 6 | Backup gpg mã hóa/giải mã, chống sửa | **PASS cục bộ** | 6 PASS self-test |
| 7 | Backup `age` trên VPS | **CHƯA XÁC MINH** | chưa có `age` trên máy test |
| 8 | Enrollment/abuse controls | **PASS thiết kế; CHƯA XÁC MINH tải thật** | code + docs |
| 9 | Endpoint/pin/serial/hạn + pin-continuity | **PASS cục bộ** | tests, script guard |
| 10 | Gói phát hành không chứa khóa/secret | **PASS cục bộ** | quét hash + marker |
| 11 | DNS, TLS công cộng, WSS 101 | **CHƯA XÁC MINH** | cần VPS/tên miền |
| 12 | TURN relay thật giữa hai mạng | **CHƯA XÁC MINH** | cần VPS + 2 máy |
| 13 | I-01…I-18 với bằng chứng hai phía | **CHƯA XÁC MINH** | `QUALIFICATION-INTERNET-VI.md` |
| 14 | Endpoint production đã ký trong bản cài | **CHƯA XÁC MINH** | hiện `publicServiceConfigured=false` |
| 15 | Authenticode/SmartScreen | **NO-GO** | bản Preview chưa ký |
| 16 | Soak tài nguyên 120 phút trên dịch vụ công cộng | **CHƯA XÁC MINH** | cần VPS |

**Kết luận:** phần cục bộ đã đạt điều kiện để chuẩn bị triển khai có kiểm soát.
**GO cho triển khai công khai = NO-GO** cho tới khi hoàn tất mục 11–16 trên hạ
tầng thật, endpoint production được ký và gắn vào bản cài, và có bằng chứng
hai máy ở hai mạng.

## 8. Bước tiếp theo chính xác cho người vận hành chưa có VPS/tên miền

Trước khi mua:

1. Chọn tên miền và xác nhận ngân sách egress (xem
   [báo cáo bảo mật và chi phí](phase4b2-security-cost.md)); dự kiến 2–5 TB/tháng
   cho 20–30 phiên relay.
2. Chuẩn bị nơi lưu **ngoại tuyến** cho: private key ký endpoint, identity age
   (hoặc khóa riêng gpg), và bản sao backup; chỉ public key/recipient lên VPS.
3. Chuẩn bị hai máy Windows ở hai mạng khác nhau (không VPN làm phẳng mạng).

Sau khi có VPS + tên miền + quyền mở cổng:

1. Làm tuần tự `deploy/RUNBOOK-UBUNTU-24.04-VI.md` mục 1 → 10. Ở mục 7.2 cài
   `nova-limits.conf` trước site TLS; ở mục 13 tạo `/etc/nova-signaling/backup-recipient`.
2. Ký endpoint ngoại tuyến theo mục 11; triển khai `signed-endpoint.json` và
   public key; chạy `preflight.sh` (mục 12) không có `FAIL` và không có `WARN`
   về backup/limits.
3. Chạy `turn-check.sh`, `certbot renew --dry-run`, kiểm tra backup thật bằng
   `backup.sh` + `restore.sh` trên staging.
4. Gắn trust anchor (`prepare-release-endpoint.ps1 -Apply`), commit cây sạch,
   build lại không `-AllowDirty`; xác nhận `publicServiceConfigured=true` và
   `sourceDirty=false`.
5. Chạy I-01…I-18 với hai máy thật, gồm I-18 relay qua mốc 10/20/30 phút; lưu
   bằng chứng vào `artifacts/network/internet-<UTC>-<testId>/`.
6. Chỉ khi tất cả PASS mới đổi trạng thái dịch vụ công cộng trong báo cáo.

Không mua hạ tầng, không đổi DNS, không mở cổng và không cấp certificate nếu
người vận hành chưa phê duyệt từng bước.

## 9. Phạm vi được giữ nguyên

Windows installer (Inno Setup per-user), engine DXGI → MF H.264 → libdatachannel/
libjuice → MF decode → D3D, ứng dụng WPF host/viewer và mô hình cấp quyền
(host chấp thuận, token thiết bị, phiên tối đa 3600 giây) **không bị thay đổi**
trong phase này. Không có tính năng ngoài phạm vi được thêm.
