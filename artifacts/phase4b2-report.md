# Phase 4B.2 — Báo cáo chuẩn bị triển khai công khai đầu tiên

> Trạng thái tổng: **CHUẨN BỊ CỤC BỘ XONG / CHƯA TRIỂN KHAI / CHƯA XÁC MINH
> INTERNET**. Không có VPS, bản ghi DNS, certificate công cộng, cổng công cộng
> hay allocation TURN nào được tạo. Không có tuyên bố PASS cho bất kỳ mục bên
> ngoài nào chưa chạy.

## 1. Kết quả theo nhiệm vụ

| Nhiệm vụ | Kết quả | Bằng chứng |
| --- | --- | --- |
| 1. Runbook Ubuntu 24.04 | Hoàn tất quy trình 0–15, điều kiện dừng, go-live gate | `deploy/RUNBOOK-UBUNTU-24.04-VI.md` |
| 1. Sửa lỗi thứ tự Nginx | Site ACME HTTP-only trước khi cấp cert; site TLS bật sau | `deploy/nginx/nova-acme-bootstrap.conf.example`, `deploy/README.vi.md` §5 |
| 2. Ký endpoint và ràng buộc Preview | Quy trình khóa ngoại tuyến → ký → xác minh → gắn trust anchor → build → kiểm tra bí mật | `deploy/ENDPOINT-SIGNING-RELEASE-VI.md` |
| 3. Ma trận kiểm định | 17 kịch bản, thêm I-17 lưu giữ tài nguyên | `deploy/QUALIFICATION-INTERNET-VI.md` |
| 4. Bảo mật và chi phí | Bề mặt API, TURN, backup, xoay khóa, dung lượng/chi phí có giả định | `artifacts/phase4b2-security-cost.md` |
| 5. Kiểm tra cục bộ | Template 122/122; build mới 58/29/11; manifest và quét bí mật | mục 2–3 dưới đây |

## 2. Kiểm tra cục bộ đã chạy

### 2.1 Kiểm tra template triển khai

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-deploy-templates.ps1
```

Kết quả: **122 PASS, 0 FAIL**. Phạm vi: service/unit/timer, server.json, env,
Nginx + ACME bootstrap, coturn/quota/port, UFW + SSH guard, preflight, turn-check,
backup/restore, hook gia hạn, runbook, quy trình endpoint, ma trận I-17, báo cáo
bảo mật. Đây là kiểm tra tĩnh; **không** chứng minh VPS/DNS/TLS/TURN hoạt động.

### 2.2 Build Preview mới

Lệnh đã chạy (cây làm việc bẩn, chỉ để kiểm định cục bộ):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 `
  -AllowDirty -SkipNativeBuild -ReleaseRoot artifacts/release-phase4b2
```

Kết quả từ `release-manifest.json`:

| Trường | Giá trị |
| --- | --- |
| Application version | `1.0.0-preview.1` |
| Channel | `Preview` |
| Git commit | `5c774e2c5c3bb0fd14497749406f328eb5f574b4` |
| `sourceDirty` | `true` |
| `signed` | `false` |
| `publicServiceConfigured` | `false` |
| `endpointEnvironment` | rỗng |
| Tests | Signaling 58/58, Desktop 29/29, Native 11/11 |
| Payload files | 411 |

Artifact:

| Tệp | Kích thước | SHA256 |
| --- | ---: | --- |
| `NovaRemote-Setup.exe` | 47.163.083 bytes | `1d80ccf0895c4a719a59650a4518b48679638642c87f9c941415bb49257b5b99` |
| `NovaRemote-Portable-1.0.0-preview.1.zip` | 64.886.310 bytes | `44653077b78821e34466131cba56ff80b41b55b59a8ce3cf83b6dd438a4d6b8a` |

Bản này:

- Chưa ký Authenticode; SmartScreen có thể cảnh báo.
- Không có endpoint công cộng; lần chạy đầu không tự kết nối dịch vụ nào.
- Không phải bản phát hành chính thức vì `sourceDirty=true`.

### 2.3 Kiểm tra bí mật trong gói

Đã quét `artifacts/release-phase4b2/NovaRemote-1.0.0-preview.1/portable`:

- Không có tệp tên `*.pfx`, `*.p12`, `*.pem`, `*.key`, `*.snk`, `server.json`,
  `secret*.json`, `.env*`.
- Không có marker `-----BEGIN ... PRIVATE KEY-----`, `"turnSecret":`,
  `"signingPrivateKey":` trong tệp văn bản.
- Tài nguyên nhúng trong `NovaRemote.dll` đọc ra là template rỗng:
  `url=""`, `pins=[]`, `signingPublicKey=""`.
- Quét chuỗi ASCII trong `NovaRemote-Setup.exe`: không thấy `BEGIN PRIVATE KEY`,
  `turnSecret`, `signingPrivateKey`, `server.json`.

`NovaRemote-Setup.exe` được biên dịch từ đúng thư mục payload trên; installer
không có mục `[Files]` nào ngoài `{#StageDir}\*`. Đây là kiểm tra nội dung đóng
gói, không phải kiểm tra mã độc hay chữ ký số.

### 2.4 Phân giải endpoint tự động

Các test đơn vị desktop đã chạy trong build:

- Tải tài liệu đã ký qua `/desktop/endpoint`, xác minh chữ ký, cache 24 giờ.
- Từ chối tài liệu bị sửa, khóa lạ, tài liệu hết hạn, staging lẫn production,
  cache giả.
- Template rỗng phân giải thành `null` (không có dịch vụ mặc định).

Đây là bằng chứng **mã nguồn/test**, chưa phải bằng chứng endpoint công cộng.

## 3. Việc chưa thể xác minh tại máy cục bộ

Tất cả mục sau giữ **CHƯA XÁC MINH**:

- DNS công cộng, certificate Let's Encrypt, WSS `101` qua Internet.
- `preflight.sh` và `turn-check.sh` trên VPS thật.
- TURN allocation và relay UDP thật giữa hai mạng.
- P2P thật giữa hai máy ở hai mạng.
- I-01…I-17 trong ma trận Internet.
- Phân giải endpoint đã ký trong bản cài trên máy sạch ngoài mạng build.
- Soak tài nguyên 120 phút và probe công cộng.
- Authenticode, SmartScreen, Windows 11 và tài khoản người dùng chuẩn.

## 4. Đầu vào người vận hành cần cung cấp

- [ ] Tên miền thật và quyền sửa bản ghi DNS (A; AAAA chỉ sau khi kiểm định IPv6).
- [ ] IPv4 công cộng tĩnh; xác nhận VPS có 1:1 NAT hay không.
- [ ] Phê duyệt danh sách cổng: SSH_PORT/tcp, 80/tcp, 443/tcp, 3478/udp,
      49160–49259/udp; cam kết không mở 8081 và không mở TURN TCP/TLS.
- [ ] Email ACME và phê duyệt cấp certificate.
- [ ] Nơi lưu private key ký endpoint ngoại tuyến, người chịu trách nhiệm và
      quy trình sao lưu.
- [ ] Hai máy Windows ở hai mạng khác nhau (không VPN làm phẳng mạng).
- [ ] Người vận hành phê duyệt từng bước mở cổng/cấp certificate.
- [ ] Ngân sách VPS/egress và hạn mức băng thông.
- [ ] Token thiết bị kiểm định riêng cho I-17 (không dùng thiết bị người dùng thật).

Nếu thiếu bất kỳ mục nào, dừng ở bước chuẩn bị; không mở cổng, không đổi DNS,
không cấp certificate.

## 5. Hành động tiếp theo chính xác

1. Người vận hành điền checklist mục 4 và phê duyệt hạ tầng.
2. Làm theo `deploy/RUNBOOK-UBUNTU-24.04-VI.md` tuần tự mục 1 → 10 (publish,
   DNS, gói, service, Nginx/TLS bootstrap, coturn, UFW, health/backup).
3. Lấy pin certificate, tạo khóa ký ngoại tuyến, ký và triển khai endpoint theo
   mục 11 runbook và `deploy/ENDPOINT-SIGNING-RELEASE-VI.md`.
4. Gắn trust anchor, commit cây sạch, build lại **không** `-AllowDirty`; kiểm tra
   manifest `publicServiceConfigured=true` và quét bí mật.
5. Chạy mục 12 (preflight, turn-check, renew dry-run) và mục 14 (go-live gate).
6. Chạy I-01…I-17 với bằng chứng hai phía + máy chủ; không đánh PASS trước khi
   chạy. I-17 gồm cổng cục bộ và soak công cộng 120 phút.
7. Chỉ sau bước 6 mới cập nhật trạng thái dịch vụ công cộng trong báo cáo.

## 6. Kết luận

Phần chuẩn bị cục bộ có thể làm đã hoàn tất: runbook, quy trình ký/ràng buộc,
ma trận 17 mục, báo cáo bảo mật–chi phí, bản Preview mới và kiểm tra bí mật.
Phần còn lại phụ thuộc hạ tầng thật và phê duyệt của người vận hành. Không có
tuyên bố "dùng được trên Internet" cho tới khi I-01…I-17 được chạy và lưu bằng
chứng.
