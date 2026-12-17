# NovaRemote — Báo cáo Phase 4B: Sẵn sàng triển khai Internet

Ngày: 2026-10-29 · Phạm vi: kiểm toán, sửa lỗi triển khai có thể xác minh cục bộ,
ràng buộc endpoint, chuẩn bị kiểm định Internet và cổng tài nguyên.

> **Trạng thái tổng thể: CHƯA TRIỂN KHAI / CHƯA XÁC MINH INTERNET.**
> Không có VPS, DNS, certificate công cộng, coturn công cộng hay phiên TURN thật
> nào được tạo trong Phase 4B. Mọi kết quả dưới đây là kiểm tra cục bộ trên mã
> nguồn/template; chúng không thay thế checklist trên hạ tầng thật.

## 0. Kết luận điều hành

- Mã nguồn signaling, desktop, native và quy trình phát hành vẫn đạt baseline:
  Signaling **58/58**, Desktop **29/29**, Native **11/11**.
- Bộ template triển khai đã được rà soát và sửa các lỗi có thể làm hỏng triển
  khai thật: timer sức khỏe không chạy, restore gọi sai đường dẫn, firewall lệch
  dải relay, quota coturn vượt số cổng, thiếu hook reload certificate, preflight
  không kiểm tra WSS/pin/chữ ký endpoint.
- Bản phát hành hiện tại vẫn là **preview chưa ký**, `publicServiceConfigured=false`,
  `embedded-endpoint.json` rỗng. Chưa có dịch vụ Internet mặc định trong bản dựng.
- Việc còn lại **phụ thuộc hoàn toàn vào hạ tầng và quyết định của người vận
  hành**: VPS, tên miền, DNS, mở cổng, certificate, secret TURN và khóa ký
  endpoint. Kho mã không tự thực hiện các bước này.

## 1. Kiểm toán sẵn sàng triển khai Internet

### 1.1 Thành phần và trạng thái

| Thành phần | Trạng thái cục bộ | Bằng chứng / giới hạn |
| --- | --- | --- |
| ASP.NET Core signaling | Sẵn sàng về mã | 58/58 test; `/health`, `/ready`, `/desktop/endpoint`, `/ws`; Kestrel loopback + proxy tin cậy |
| Thư mục thiết bị bền vững | Sẵn sàng về mã | Ghi nguyên tử, giới hạn 4 MiB/1024 thiết bị, PBKDF2 100k, token băm; `/ready` báo degraded khi lỗi ghi |
| HTTPS/WSS công cộng | **Chưa có hạ tầng** | Chưa có domain/certificate; preflight mới chỉ là script |
| Nginx reverse proxy | Template đã kiểm tra cú pháp | `nginx -t` chỉ chạy được trên VPS thật |
| Certificate tin cậy + gia hạn | Quy trình đã có | Certbot webroot + deploy hook; chưa chạy `renew --dry-run` thật |
| coturn UDP có xác thực | Template + kiểm tra tĩnh | REST HMAC-SHA1, UDP-only, quota, denied-peer; chưa cấp phép relay thật |
| Cấp credential TURN ngắn hạn | Sẵn sàng về mã | HMAC-SHA1 `<expiry>:<identity>`, tối đa `credentialSeconds` |
| Endpoint bootstrap có chữ ký | Sẵn sàng về công cụ | P-256/SHA256, 1–4 pin, hạn ≤400 ngày, verify bằng public key |
| Cấu hình Windows lần đầu | Sẵn sàng về mã | Không hỏi URL/pin nếu endpoint nhúng đã cấu hình; hiện template còn rỗng |
| Health/logging/rollback | Quy trình đã có | Timer, journald, backup/restore, preflight/turn-check |
| Internet E2E thật | **CHƯA CHẠY** | Không có hai máy khác mạng, không có TURN công cộng |

### 1.2 Lỗi triển khai đã sửa trong Phase 4B

| Tệp | Vấn đề | Sửa |
| --- | --- | --- |
| `deploy/systemd/nova-signaling-health.timer` | `OnUnitActiveSec` không chạy lại sau một oneshot thất bại | Dùng `OnUnitInactiveSec=1min` |
| `deploy/scripts/nova-restore.sh` | Gọi `/usr/local/lib/nova/backup.sh` sai ngữ cảnh; archive có thể chứa đường dẫn tuyệt đối/`..` | Ưu tiên `backup.sh` cùng thư mục, fallback đúng; từ chối archive traversal; đặt quyền 640 cho endpoint |
| `deploy/scripts/nova-backup.sh` | Giữ archive nhưng bỏ quên `.sha256` cũ | Xóa checksum cùng archive khi pruning |
| `deploy/firewall/ufw-nova.sh` | Dải relay hard-code dễ lệch coturn; có thể tự khóa SSH | Đọc `min-port`/`max-port` từ `/etc/turnserver.conf`; kiểm tra `SSH_PORT` với phiên hiện tại; không mở TCP relay |
| `deploy/coturn/turnserver.conf.example` | Quota không khớp số cổng, dải 49152–65535 quá rộng | Dải `49160–49259` (100 cổng), `total-quota=100`, `user-quota=4`; ghi rõ 2 allocation/phiên |
| `deploy/scripts/nova-preflight.sh` | Chỉ kiểm tra health/ready và vài quyền tệp | Thêm loopback binding, TLS chain, WSS `101`, tải/giải mã endpoint, xác minh chữ ký (tùy chọn), pin hiện tại, hạn endpoint/certificate, script/timer/nginx/DNS |
| `deploy/scripts/nova-turn-check.sh` | Chưa kiểm tra quota/cổng; lệnh allocation dùng cờ sai | Kiểm tra `listening-ip`, `external-ip`, quota ≤ cổng, UFW UDP, denied-peer; bỏ `-y` khỏi `turnutils_uclient` |
| `deploy/signaling/server.json.example` | `sessionSeconds=300` cắt phiên công cộng sau 5 phút | Đặt 3600 (giới hạn cứng), tài liệu hóa hành vi hết hạn |
| `deploy/signaling/nova-signaling.service` | Tài liệu trỏ sai; thư mục state chưa đặt mode | `Documentation` đúng đường dẫn; `StateDirectoryMode=0700`; giữ `MemoryDenyWriteExecute` tắt vì JIT |
| `deploy/nginx/nova-signaling.conf.example` | `listen ... http2` khác cú pháp nginx ≥1.25.1 | Ghi chú chuyển sang `http2 on;` và chạy `nginx -t` |
| `deploy/letsencrypt/reload-nginx.sh` | `certonly --webroot` không reload Nginx sau gia hạn | Hook deploy chạy `nginx -t` rồi `systemctl reload nginx` |
| `deploy/README.vi.md` | Thiếu DNS/IPv6, tên script cài đặt, timer, hook, chi phí TURN, checklist | Bổ sung đầy đủ; cảnh báo **CHƯA XÁC MINH** |
| `scripts/signaling-retention.ps1` | Chỉ báo cáo, không chặn hồi quy | Thêm cổng: Event/kết nối lại ≤1,5; handle/kết nối lại ≤2,0; Event sau 30 giây không tăng |

### 1.3 Kiểm thử đã chạy trong Phase 4B

| Bộ kiểm thử | Kết quả |
| --- | --- |
| `dotnet test server/NovaRemote.Signaling.Tests -c Release` | **58/58 PASS** |
| `dotnet test desktop/NovaRemote.Desktop.Tests -c Release` | **29/29 PASS** |
| `ctest --test-dir build/network -C Release` | **11/11 PASS** |
| `scripts/test-deploy-templates.ps1` | **59 kiểm tra PASS** |
| `scripts/test-internet-config.ps1` (fixture cục bộ) | PASS: 6 native từ chối + 11 kiểm tra launcher + parser/template; không suy ra Internet/TURN |
| `bash -n` toàn bộ script triển khai | PASS |
| `scripts/signaling-retention.ps1` trên baseline 15 chu kỳ | PASS cổng: 1,14 Event/kết nối lại; 1,29 handle/kết nối lại; 60/60/0 WinHTTP |

Máy kiểm định: Windows 10 Pro Education 22H2 x64 (10.0.19045), .NET SDK 10.0.403,
CMake 3.31.6. Baseline máy chủ ảo/TURN công cộng vẫn trống.

## 2. Yêu cầu VPS chính xác

| Hạng mục | Yêu cầu |
| --- | --- |
| Hệ điều hành | Ubuntu 22.04 hoặc 24.04 LTS x86-64 |
| CPU/RAM | Tối thiểu 2 vCPU / 2 GB RAM cho thử nghiệm nhỏ; chưa đủ cơ sở cho tải thương mại |
| Đĩa | Tối thiểu 20 GB; state thiết bị và journal bị giới hạn, backup quay vòng 14 bản |
| Mạng | IPv4 công cộng tĩnh; IPv6 **tùy chọn** và chỉ bật sau khi kiểm định |
| Băng thông | Đủ cho video đồng thời + TURN; phải biết hạn mức/đơn giá egress trước khi mở dịch vụ |
| DNS | Bản ghi A cho tên miền signaling; AAAA chỉ khi IPv6 đã kiểm định |
| Cổng vào | 22/tcp (hoặc SSH_PORT đã chọn), 80/tcp, 443/tcp, 3478/udp, `49160–49259/udp` |
| Cổng **không** mở | 8081 (Kestrel chỉ loopback); không mở 3478/tcp hoặc dải relay TCP |
| Quyền | `sudo` để cài gói/systemd/UFW; tài khoản dịch vụ `nova-signaling` không đăng nhập |
| Thời gian | NTP hoạt động; sai giờ làm hỏng hạn credential/endpoint/TLS |
| Lưu trữ bí mật | `/etc/nova-signaling` (server.json 0640, env 0600); private key ký endpoint **ngoại tuyến**, không trên VPS |

Không có yêu cầu nào ở trên được xác minh trong Phase 4B vì chưa cấp phát VPS.

## 3. Yêu cầu tên miền và DNS chính xác

1. Một tên miền phụ do người vận hành kiểm soát, ví dụ `signal.example.com`.
2. Bản ghi **A** trỏ tới IPv4 công cộng của VPS; TTL 300–600 giây trong giai đoạn
   chuyển đổi, không dùng wildcard.
3. **Không tạo AAAA** cho tới khi coturn/nginx thực sự nghe IPv6, UFW mở IPv6 và
   một phiên IPv6 thật đã PASS. AAAA sớm làm máy khách thử IPv6 trước rồi thất bại.
4. Không đặt CAA chặn Let's Encrypt trừ khi chủ động dùng CA khác.
5. Nếu VPS sau 1:1 NAT: dùng `external-ip=<public>/<private>` trong coturn và xác
   minh bằng phiên thật; không suy đoán NAT từ địa chỉ IP.
6. Tên miền TURN có thể dùng chung `signal.example.com` hoặc tách
   `turn.example.com`; cả hai phải trỏ đúng và có certificate hợp lệ nếu dùng TLS
   cho HTTP, còn TURN media chỉ UDP.
7. Staging và production phải dùng tên miền, khóa ký và pin riêng.

## 4. Trình tự lệnh triển khai an toàn

Toàn bộ lệnh chi tiết nằm trong [deploy/README.vi.md](../deploy/README.vi.md).
Thứ tự bắt buộc và cổng kiểm tra:

```bash
# 0) Chỉ sau khi người vận hành phê duyệt VPS/DNS/cổng.
# 1) Publish signaling (máy build có .NET 10 SDK)
dotnet publish server/NovaRemote.Signaling -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=false -o out/signaling

# 2) Tạo tài khoản dịch vụ + cài payload (không chạy service bằng root)
sudo useradd --system --home /opt/nova-signaling --shell /usr/sbin/nologin nova-signaling
sudo install -d -o root -g root -m 0755 /opt/nova-signaling
sudo cp -r out/signaling/* /opt/nova-signaling/
sudo chown -R root:root /opt/nova-signaling

# 3) Cấu hình server.json + env (không chứa bí mật trong Git)
sudo install -d -o root -g nova-signaling -m 0750 /etc/nova-signaling
sudo install -d -o nova-signaling -g nova-signaling -m 0700 /var/lib/nova-signaling
sudo cp deploy/signaling/server.json.example /etc/nova-signaling/server.json
sudo chmod 640 /etc/nova-signaling/server.json
sudo chown root:nova-signaling /etc/nova-signaling/server.json
sudo cp deploy/signaling/nova-signaling.env.example /etc/nova-signaling/nova-signaling.env
sudo chmod 600 /etc/nova-signaling/nova-signaling.env

# 4) Cài unit + script vận hành (tên không tiền tố nova-)
sudo cp deploy/signaling/nova-signaling.service /etc/systemd/system/
sudo install -d -o root -g root -m 0755 /usr/local/lib/nova
sudo install -o root -g root -m 0750 deploy/scripts/nova-health-check.sh /usr/local/lib/nova/health-check.sh
sudo install -o root -g root -m 0750 deploy/scripts/nova-backup.sh      /usr/local/lib/nova/backup.sh
sudo install -o root -g root -m 0750 deploy/scripts/nova-restore.sh     /usr/local/lib/nova/restore.sh
sudo install -o root -g root -m 0750 deploy/scripts/nova-preflight.sh   /usr/local/lib/nova/preflight.sh
sudo install -o root -g root -m 0750 deploy/scripts/nova-turn-check.sh  /usr/local/lib/nova/turn-check.sh
sudo systemctl daemon-reload
sudo systemctl enable --now nova-signaling
curl -fsS http://127.0.0.1:8081/health
curl -fsS http://127.0.0.1:8081/ready

# 5) Nginx + TLS + hook gia hạn
sudo cp deploy/nginx/nova-signaling.conf.example /etc/nginx/sites-available/nova-signaling
sudo ln -s /etc/nginx/sites-available/nova-signaling /etc/nginx/sites-enabled/nova-signaling
sudo rm -f /etc/nginx/sites-enabled/default
sudo nginx -t
sudo certbot certonly --webroot -w /var/www/certbot -d signal.example.com
sudo install -d -o root -g root -m 0755 /etc/letsencrypt/renewal-hooks/deploy
sudo install -o root -g root -m 0755 deploy/letsencrypt/reload-nginx.sh \
  /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh
sudo systemctl reload nginx

# 6) coturn + firewall
sudo cp deploy/coturn/turnserver.conf.example /etc/turnserver.conf
# sửa __PUBLIC_IP__, __TURN_SECRET__ (>=32 byte), realm; secret trùng ice.turnSecret
sudo systemctl enable --now coturn
sudo bash deploy/firewall/ufw-nova.sh
```

Cổng bắt buộc trước khi mở lưu lượng:

```bash
sudo NOVA_ENDPOINT_PUBLIC_KEY=/etc/nova-signaling/endpoint-key.pem.pub \
  /usr/local/lib/nova/preflight.sh signal.example.com
sudo /usr/local/lib/nova/turn-check.sh
sudo certbot renew --dry-run
```

`preflight.sh` phải không có `FAIL`; `turn-check.sh` phải trả mã 0. Nếu chưa có
endpoint đã ký và pin, preflight sẽ báo lỗi — đó là hành vi đúng, không được bỏ qua.

## 5. Ký endpoint và ràng buộc bản phát hành

### 5.1 Tạo và ký (ngoại tuyến, không trên VPS)

```bash
# Khóa riêng P-256: tạo trên máy quản trị, sao lưu ngoại tuyến có kiểm soát
dotnet NovaRemote.Signaling.dll --generate-endpoint-key /secure/endpoint-key.pem

# Payload: URL WSS thật, 1–4 pin SHA-256, môi trường, hạn <=400 ngày, serial tăng dần
cat > payload.json <<'JSON'
{"url":"wss://signal.example.com/ws",
 "pins":["PIN_HIEN_TAI","PIN_KE_TIEP"],
 "environment":"production",
 "notBefore":"2026-10-01T00:00:00Z",
 "notAfter":"2027-10-01T00:00:00Z",
 "serial":1}
JSON
dotnet NovaRemote.Signaling.dll --sign-endpoint payload.json /secure/endpoint-key.pem signed-endpoint.json
dotnet NovaRemote.Signaling.dll --verify-endpoint signed-endpoint.json /secure/endpoint-key.pem.pub
```

Lấy pin certificate đang phục vụ:

```bash
echo | openssl s_client -connect signal.example.com:443 -servername signal.example.com 2>/dev/null \
  | openssl x509 -noout -fingerprint -sha256
```

Triển khai tài liệu:

```bash
sudo install -o root -g nova-signaling -m 0640 signed-endpoint.json /etc/nova-signaling/signed-endpoint.json
```

### 5.2 Nhúng trust anchor vào bản dựng Windows

```powershell
# Mặc định chỉ kiểm tra, in JSON đề xuất
.\scripts\prepare-release-endpoint.ps1 -SignedEndpoint .\signed-endpoint.json `
  -PublicKey C:\secure\endpoint-key.pem.pub -Environment production

# Ghi trust anchor (yêu cầu -Force nếu đã cấu hình)
.\scripts\prepare-release-endpoint.ps1 -SignedEndpoint .\signed-endpoint.json `
  -PublicKey C:\secure\endpoint-key.pem.pub -Environment production -Apply
```

Script chỉ đọc public key base64 P-256 SPKI 91 byte, từ chối private key, kiểm tra
chữ ký/hạn/URL/pin bằng thư viện endpoint của ứng dụng, rồi build lại desktop.
`scripts/build-release.ps1` ghi `publicServiceConfigured` và `endpointEnvironment`
vào manifest. Bản hiện tại vẫn là `false`/rỗng.

### 5.3 Ràng buộc và luân chuyển

- Mỗi bản desktop chỉ nhúng **một** khóa công khai; xoay khóa ký bắt buộc phát
  hành bản mới trước khi ngừng ký bằng khóa cũ.
- Thêm pin mới vào payload → tăng `serial` → ký/triển khai → chờ ≥48 giờ cho cache
  máy khách → mới đổi certificate. Tối đa 4 pin.
- Endpoint hết hạn bị từ chối dù chữ ký hợp lệ; `notAfter` tối đa 400 ngày.
- Staging/production tách tên miền, khóa, pin; không dùng chung private key hay
  `service-profile.json`.
- Không có private key, TURN secret cố định hay token thử trong bản phát hành.

## 6. Quy trình kiểm tra firewall và coturn

### 6.1 Firewall

```bash
sudo cp deploy/firewall/ufw-nova.sh /root/ufw-nova.sh
sudo SSH_PORT=22 bash /root/ufw-nova.sh   # đổi 22 nếu SSH thực tế khác
sudo ufw status verbose
```

Kỳ vọng:

- Cho phép đúng `SSH_PORT`, 80/tcp, 443/tcp, 3478/udp, dải `min:max/udp` đọc từ
  `/etc/turnserver.conf`.
- Không có 8081, không có 3478/tcp, không có dải relay TCP.
- Script từ chối bật nếu cổng SSH của phiên hiện tại khác `SSH_PORT`.
- Nếu `/etc/default/ufw` đặt `IPV6=no`, script cảnh báo; không tạo AAAA.

### 6.2 coturn

```bash
sudo systemctl status coturn --no-pager
sudo journalctl -u coturn -n 50 --no-pager
sudo /usr/local/lib/nova/turn-check.sh
```

`turn-check.sh` kiểm tra:

1. `listening-ip`/`external-ip` hợp lệ và khớp môi trường.
2. `min-port`/`max-port` là số, `total-quota <= số cổng`, `user-quota > 0`.
3. UFW mở 3478/udp và đúng dải relay; không mở TCP TURN.
4. Có `denied-peer-ip` cho các dải nội bộ/loopback/link-local.
5. Cấp phép UDP thật bằng credential REST ngắn hạn (không in secret).

Chỉ khi lệnh trả mã 0 và một phiên TURN thật từ hai mạng khác nhau hoạt động mới
được coi là TURN PASS. Kiểm tra tĩnh/localhost không đủ.

## 7. Checklist kiểm định Internet E2E

Ma trận đầy đủ 16 dòng, mẫu gói bằng chứng và tiêu chí PASS nằm trong
[deploy/QUALIFICATION-INTERNET-VI.md](../deploy/QUALIFICATION-INTERNET-VI.md).
Tóm tắt các cổng bắt buộc:

| # | Kịch bản | Tiêu chí PASS tối thiểu |
| --- | --- | --- |
| I-01 | Lần chạy đầu trên máy sạch | Không hỏi URL WSS/pin; tự tải endpoint đã ký và đăng ký |
| I-02 | Enrollment/presence | Hai máy thấy trạng thái trực tuyến; ID đúng định dạng |
| I-03 | Sai ID/mật khẩu | Bị từ chối, không lộ thiết bị tồn tại; rate limit sau 5 lần |
| I-04 | Host chấp thuận view-only | Viewer xem được, không điều khiển |
| I-05 | Host chấp thuận view-control | Chuột/phím hoạt động trong vùng letterbox |
| I-06 | Từ chối/hết hạn chờ | Hai phía nhận trạng thái rõ, không treo |
| I-07 | P2P trực tiếp | UI/log ghi nhận P2P; video thật |
| I-08 | Chặn UDP → TURN | UI "qua TURN relay", phiên vẫn chạy, log ICE hai máy |
| I-09 | Bỏ chặn → P2P | Phiên mới quay lại P2P trực tiếp |
| I-10 | Khởi động lại signaling | Máy khách tự kết nối lại trong hạn; quá hạn kết thúc rõ |
| I-11 | Xoay mật khẩu | Phiên cũ bị thu hồi; mật khẩu cũ bị từ chối |
| I-12 | Hết hạn phiên 3600 giây | Kết thúc, phải chấp thuận lại |
| I-13 | Credential TURN sai/hết hạn | Không thiết lập, lỗi rõ, không hạ cấp kênh |
| I-14 | Xoay endpoint/pin | Bản cũ vẫn kết nối trong cửa sổ chuyển tiếp |
| I-15 | Mất mạng ngắn | Tự phục hồi hoặc kết thúc rõ, không treo |
| I-16 | Bằng chứng | Ảnh/log hai máy + server, UTC, commit, không lộ secret |

Mọi kết quả phải đến từ hai máy khác mạng và VPS thật. Không được đánh PASS dựa
trên fixture cục bộ, localhost hay mạng LAN.

## 8. Băng thông và chi phí TURN

- Một phiên relay dùng **hai** allocation (mỗi phía một cổng); 100 cổng ≈ **50
  phiên relay đồng thời**, không phải 100.
- Video một chiều: xấp xỉ **R** Mbps mỗi phiên; hai chiều cùng media: gần **2R**.
- Công thức: `số_phiên × R(Mbps) × giờ/ngày × 30 × 0,45 GB`.
- Ví dụ: 40 phiên × 3 Mbps × 8 giờ/ngày × 30 ngày ≈ **13 TB/tháng**; 1 Mbps ≈
  **4,3 TB/tháng**.
- Chi phí chủ yếu là egress VPS, giới hạn NIC/CPU và IOPS; cần đơn giá thật, cảnh
  báo hạn mức, và nhớ TURN chỉ dùng khi P2P thất bại.
- `max-bps=8000000` là trần mỗi allocation, không phải cam kết chất lượng.
- Các con số trên là **ước tính lập kế hoạch, chưa đo**.

## 9. Blocker bên ngoài

1. VPS Ubuntu LTS + IPv4 công cộng + quyền mở cổng.
2. Tên miền, bản ghi A/AAAA và quyền thay đổi DNS.
3. Certificate công cộng (Let's Encrypt) và xác nhận gia hạn tự động.
4. Secret TURN ≥32 byte và khóa ký endpoint do người vận hành giữ ngoại tuyến.
5. Hai máy Windows ở hai mạng khác nhau để kiểm định thật.
6. Dịch vụ giám sát uptime bên ngoài và đơn giá băng thông egress.
7. Chứng thư Authenticode + SmartScreen cho bản phát hành thương mại.
8. Xác minh IPv6 thực tế trước khi tạo AAAA.
9. Giới hạn WebIO Event của Windows (đã có cổng phát hành, không phải lỗi mã ứng dụng).

Không có hành động nào trong danh sách này được thực hiện tự động bởi kho mã.

## 10. Hành động tiếp theo chính xác cho người vận hành

**Bước 1 — Quyết định và cấp phép (chưa thao tác hạ tầng):**

- Chọn nhà cung cấp VPS, loại Ubuntu 22.04/24.04 LTS, 2 vCPU/2 GB, IPv4 tĩnh.
- Chọn tên miền signaling (ví dụ `signal.example.com`) và xác nhận quyền sửa DNS.
- Phê duyệt danh sách cổng: SSH_PORT/tcp, 80/tcp, 443/tcp, 3478/udp,
  `49160–49259/udp`; xác nhận 8081 không mở.
- Quyết định nơi lưu private key ký endpoint (ngoại tuyến) và người giữ.

**Bước 2 — Sau khi được phê duyệt:**

1. Tạo VPS, trỏ A record, mở cổng theo mục 2–3.
2. Làm theo mục 4 của `deploy/README.vi.md` theo đúng thứ tự.
3. Tạo/ký endpoint (mục 5), nhúng trust anchor, build lại bản preview.
4. Chạy `preflight.sh`, `turn-check.sh`, `certbot renew --dry-run`.
5. Chỉ khi cả ba đạt, mới mở lưu lượng cho người dùng thử.

**Bước 3 — Kiểm định:**

- Chạy toàn bộ 16 kịch bản trong `deploy/QUALIFICATION-INTERNET-VI.md` với hai
  máy khác mạng; lưu bằng chứng hai phía + server.
- Ghi kết quả vào báo cáo Phase 4B; **không** đánh PASS cho tới khi có bằng chứng.

**Điều kiện dừng:** Không mua VPS, không mở cổng công cộng, không đổi DNS và
không cấp phát certificate cho tới khi người vận hành phê duyệt rõ ràng.

## Phụ lục A — Tệp thay đổi trong Phase 4B

- `deploy/README.vi.md` — quy trình VPS/DNS/TLS/TURN/endpoint/checklist.
- `deploy/QUALIFICATION-INTERNET-VI.md` — ma trận kiểm định 16 dòng (mới).
- `deploy/letsencrypt/reload-nginx.sh` — hook reload sau gia hạn (mới).
- `deploy/scripts/nova-preflight.sh`, `nova-turn-check.sh`, `nova-backup.sh`,
  `nova-restore.sh` — kiểm tra và an toàn vận hành.
- `deploy/firewall/ufw-nova.sh` — cổng SSH an toàn và dải relay động.
- `deploy/coturn/turnserver.conf.example` — dải 100 cổng, quota khớp.
- `deploy/nginx/nova-signaling.conf.example` — ghi chú cú pháp HTTP/2.
- `deploy/signaling/nova-signaling.service`, `nova-signaling.env.example`,
  `server.json.example` — cấu hình loopback/proxy/state/session.
- `deploy/systemd/nova-signaling-health.timer` — retry sau oneshot thất bại.
- `scripts/signaling-retention.ps1` — cổng tài nguyên phát hành.
- `scripts/test-deploy-templates.ps1` — 59 kiểm tra nhất quán template (mới).
- `artifacts/phase4a-retention-report.md` — bảng giới hạn phát hành.

## Phụ lục B — Những gì không được tuyên bố

- Không tuyên bố NovaRemote "đã chạy trên Internet".
- Không tuyên bố TURN/P2P/độ trễ/FPS/mất gói đã đạt trên hạ tầng thật.
- Không tuyên bố bản preview chưa ký là bản phát hành thương mại.
- Không tuyên bố endpoint công cộng đã cấu hình (`publicServiceConfigured=false`).
- Không tuyên bố lỗi WebIO đã được sửa; chỉ có cổng chặn hồi quy và biện pháp
  giảm thiểu trong giới hạn đã đo.

Mọi hạng mục trên chỉ chuyển sang PASS sau khi có bằng chứng từ hạ tầng thật,
theo đúng checklist đã nêu.
