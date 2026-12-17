# Triển khai 3TView trên VPS Ubuntu LTS

Tài liệu này mô tả cách dựng máy chủ signaling công cộng, TURN UDP và cấu hình
máy khách Windows để người dùng thông thường chỉ cần nhập ID + mật khẩu tạm.

> Trạng thái: các template trong thư mục này đã được kiểm tra cú pháp cục bộ,
> nhưng **chưa được xác minh trên VPS/DNS/TLS công cộng thật**. Không tuyên bố
> "dùng được trên Internet" cho tới khi hoàn tất checklist ở mục 11 trên hạ tầng
> thật. Mọi thay đổi DNS, mở cổng hay cấp phát VPS cần sự đồng ý của người vận hành.
>
> Runbook thực thi đầy đủ cho lần triển khai công khai đầu tiên (Ubuntu 24.04,
> theo đúng thứ tự, kèm điều kiện dừng và bằng chứng go-live):
> [RUNBOOK-UBUNTU-24.04-VI.md](RUNBOOK-UBUNTU-24.04-VI.md). Tài liệu này giữ vai
> trò tham chiếu cấu hình chi tiết; runbook là bản vận hành chính.

## 1. Thành phần

| Thành phần | Vai trò | Cổng |
| --- | --- | --- |
| Nginx | TLS công cộng + WSS reverse proxy | 80, 443 |
| ThreeTView.Signaling | Đăng ký thiết bị, presence, định tuyến phiên | 127.0.0.1:8081 (nội bộ) |
| coturn | TURN relay UDP cho mạng hạn chế | 3478/udp + 49160–49259/udp |

Không mở cổng 8081 ra ngoài. Kestrel chỉ nghe loopback và chỉ tin
`X-Forwarded-*` từ địa chỉ proxy khai báo trong `trustedProxies`.

## 2. Yêu cầu hạ tầng (cần người vận hành cung cấp)

- VPS Ubuntu 22.04/24.04 LTS, IPv4 công cộng (IPv6 tùy chọn), tối thiểu 2 vCPU/2 GB RAM.
- Tên miền, ví dụ `signal.example.com`, trỏ A/AAAA về VPS.
- Quyền cấp certificate công cộng (Let's Encrypt) cho tên miền trên.
- Tên miền TURN (có thể dùng chung `signal.example.com` hoặc `turn.example.com`).
- Quyết định của người vận hành về việc mở các cổng ở mục 1.
- Kênh lưu giữ private key ký endpoint ngoại tuyến (không nằm trên VPS).

### 2.1 DNS và IPv6

- Chỉ tạo bản ghi **A** khi coturn chỉ nghe IPv4 (mặc định trong template).
  Nếu muốn IPv6, phải cấu hình `listening-ip=::`, mở UFW cho IPv6, kiểm tra
  `curl -6` và một phiên TURN thật **trước khi** tạo AAAA. AAAA trỏ tới dịch vụ
  chưa sẵn sàng IPv6 sẽ làm một số máy khách thử IPv6 trước rồi thất bại.
- Dùng TTL ngắn (300–600 giây) trong lúc chuyển đổi; không dùng wildcard.
- Không đặt CAA chặn Let's Encrypt trừ khi bạn chủ động dùng CA khác.
- Nếu VPS nằm sau 1:1 NAT, đặt `external-ip=<public>/<private>` trong coturn và
  xác minh bằng phiên thật; không suy đoán hành vi NAT từ địa chỉ IP.

## 3. Build và publish

Trên máy build có .NET 10 SDK:

```bash
dotnet publish server/ThreeTView.Signaling -c Release -r linux-x64 --self-contained true \
  -p:PublishSingleFile=false -o out/signaling
```

Sao chép `out/signaling/` lên VPS:

```bash
sudo useradd --system --home /opt/3tview-signaling --shell /usr/sbin/nologin 3tview-signaling
sudo install -d -o root -g root -m 0755 /opt/3tview-signaling
sudo cp -r out/signaling/* /opt/3tview-signaling/
sudo chown -R root:root /opt/3tview-signaling
```

## 4. Cấu hình dịch vụ (không chứa bí mật trong Git)

```bash
sudo install -d -o root -g 3tview-signaling -m 0750 /etc/3tview-signaling
sudo install -d -o 3tview-signaling -g 3tview-signaling -m 0700 /var/lib/3tview-signaling
sudo cp deploy/signaling/server.json.example /etc/3tview-signaling/server.json
sudo chmod 640 /etc/3tview-signaling/server.json
sudo chown root:3tview-signaling /etc/3tview-signaling/server.json
```

Sửa `/etc/3tview-signaling/server.json`:

- `port`: 8081 (khớp `proxy_pass` của Nginx).
- `behindProxy`: `true`; `trustedProxies`: đúng địa chỉ Nginx (`127.0.0.1`).
- `listenAddress`: `127.0.0.1`.
- `enableDesktopEnrollment`: `true`; `allowLegacyCredentials`: **false**
  (dịch vụ từ chối khởi động nếu bật đăng ký desktop mà vẫn cho token dev).
- `stateDirectory`: `/var/lib/3tview-signaling` — nơi lưu bản ghi thiết bị đã băm
  để đăng ký sống qua lần khởi động lại.
- `ice`: STUN/TURN công khai và `turnSecret` **trùng** mật khẩu chia sẻ của coturn.
- `pendingSeconds`: 30 — thời hạn chủ máy phải chấp thuận.
- `sessionSeconds`: 3600 — thời hạn tối đa của một phiên đã được chấp thuận
  (giới hạn cứng 1..3600). Hết hạn thì phiên kết thúc và phải yêu cầu lại;
  không có gia hạn tự động. Đặt thấp hơn nếu chính sách của bạn yêu cầu.
- `desktopPasswordSeconds`: 600 — mật khẩu tạm hết hạn sau 10 phút.

Không đặt mật khẩu chứng chỉ, khóa riêng hay secret TURN trong repository.
`/etc/3tview-signaling/server.json` chỉ tồn tại trên máy chủ, quyền 0640.

Sau **mọi** thay đổi `server.json` hoặc tệp env, khởi động lại dịch vụ rồi kiểm
tra lại readiness:

```bash
sudo systemctl restart 3tview-signaling
curl -fsS http://127.0.0.1:8081/health
curl -fsS http://127.0.0.1:8081/ready
```

Biến môi trường, quyền 0600:

```bash
sudo cp deploy/signaling/3tview-signaling.env.example /etc/3tview-signaling/3tview-signaling.env
sudo chmod 600 /etc/3tview-signaling/3tview-signaling.env
```

Cài service:

```bash
sudo cp deploy/signaling/3tview-signaling.service /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now 3tview-signaling
sudo systemctl status 3tview-signaling
curl -fsS http://127.0.0.1:8081/health
curl -fsS http://127.0.0.1:8081/ready
```

`/ready` trả 503 khi kho thiết bị không đọc/ghi được — kiểm tra quyền thư mục
`stateDirectory` trước khi mở lưu lượng.

### 4.1 Cài script vận hành

Các script chỉ đọc/ghi trong phạm vi 3TView; không cài dịch vụ hay cron lạ:

```bash
sudo install -d -o root -g root -m 0755 /usr/local/lib/nova
sudo install -o root -g root -m 0750 deploy/scripts/3tview-health-check.sh /usr/local/lib/nova/health-check.sh
sudo install -o root -g root -m 0750 deploy/scripts/3tview-backup.sh      /usr/local/lib/nova/backup.sh
sudo install -o root -g root -m 0750 deploy/scripts/3tview-restore.sh     /usr/local/lib/nova/restore.sh
sudo install -o root -g root -m 0750 deploy/scripts/3tview-backup-crypto.sh /usr/local/lib/nova/3tview-backup-crypto.sh
sudo install -o root -g root -m 0750 deploy/scripts/3tview-preflight.sh   /usr/local/lib/nova/preflight.sh
sudo install -o root -g root -m 0750 deploy/scripts/3tview-turn-check.sh  /usr/local/lib/nova/turn-check.sh
sudo install -d -o root -g root -m 0755 /opt/3tview-signaling/deploy
sudo install -o root -g root -m 0644 deploy/README.vi.md \
  deploy/QUALIFICATION-INTERNET-VI.md /opt/3tview-signaling/deploy/
```

Tên cài đặt **không** có tiền tố `3tview-`: unit systemd tìm
`/usr/local/lib/nova/health-check.sh`, còn `restore.sh` gọi `backup.sh` cùng
thư mục. Cài sai tên sẽ làm timer sức khỏe bị bỏ qua mà không báo lỗi.

- `health-check.sh` — gọi `/health` và `/ready`, chỉ `systemctl restart
  3tview-signaling` sau 3 lần thất bại liên tiếp để tránh cắt phiên do một lần timeout.
- `backup.sh` / `restore.sh` — sao lưu (mã hóa khóa công khai) và khôi phục cấu
  hình + trạng thái thiết bị.
- `3tview-backup-crypto.sh` — helper mã hóa dùng chung cho `backup.sh`/`restore.sh`;
  phải cài cùng chỗ hoặc nằm cạnh script.
- `preflight.sh` — checklist tự động trước khi mở lưu lượng công cộng (gồm helper
  mã hóa backup, mode `backup-recipient` và zone giới hạn Nginx).
- `turn-check.sh` — kiểm tra coturn, secret khớp và cấp phép UDP thật.

### 4.2 Timer sức khỏe và giới hạn nhật ký

```bash
sudo cp deploy/systemd/3tview-signaling-health.service \
  deploy/systemd/3tview-signaling-health.timer /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now 3tview-signaling-health.timer
systemctl list-timers 3tview-signaling-health.timer
journalctl -t 3tview-health -n 20 --no-pager
```

Timer chạy mỗi phút (lần đầu sau 2 phút từ boot); trạng thái đếm lỗi nằm trong
`/var/lib/3tview-health/failures`. Timer dùng `OnUnitInactiveSec` để vẫn chạy lại
sau một lần probe thất bại (một oneshot exit khác 0). Đây là tự phục hồi cục bộ,
không thay thế cảnh báo từ bên ngoài (mục 9). Nếu timer không hoạt động, kiểm tra
`systemctl status 3tview-signaling-health.service` và sự tồn tại của
`/usr/local/lib/nova/health-check.sh`.

Giới hạn dung lượng journal (áp dụng toàn hệ thống — journald không có giới hạn
theo từng unit; chỉnh số theo dung lượng đĩa):

```bash
sudo install -d -o root -g root -m 0755 /etc/systemd/journald.conf.d
sudo cp deploy/journald/99-3tview-signaling.conf /etc/systemd/journald.conf.d/
sudo systemctl restart systemd-journald
journalctl --disk-usage
```

`MemoryDenyWriteExecute=true` **không** được bật trong unit: .NET JIT cần ghi
trang mã rồi chuyển sang thực thi, và systemd ghi rõ tùy chọn này không tương
thích với JIT. Các lớp hardening còn lại vẫn giữ nguyên.

## 5. Nginx + TLS công cộng

```bash
sudo apt update && sudo apt install -y nginx certbot
sudo install -d -o www-data -g www-data -m 0755 /var/www/certbot
```

Trên VPS mới, cấu hình `3tview-signaling` tham chiếu certificate chưa tồn tại nên
`nginx -t` sẽ thất bại nếu bật trước khi cấp certificate. Hãy dùng site HTTP-only
tạm thời để làm ACME HTTP-01, sau đó mới bật site thật:

```bash
sudo cp deploy/nginx/3tview-acme-bootstrap.conf.example /etc/nginx/sites-available/3tview-acme
sudo sed -i 's/signal\.example\.com/<tên-miền-thật>/' /etc/nginx/sites-available/3tview-acme
sudo ln -s /etc/nginx/sites-available/3tview-acme /etc/nginx/sites-enabled/3tview-acme
sudo rm -f /etc/nginx/sites-enabled/default
sudo nginx -t
sudo systemctl reload nginx
```

Cấp certificate lần đầu (cần DNS đã trỏ đúng và cổng 80 mở):

```bash
sudo certbot certonly --webroot -w /var/www/certbot -d signal.example.com
```

Sau khi certificate tồn tại, tắt site tạm và bật site signaling. Site tham chiếu
zone giới hạn biên, nên cài `3tview-limits.conf` **trước** rồi mới `nginx -t`:

```bash
sudo install -o root -g root -m 0644 deploy/nginx/3tview-limits.conf.example /etc/nginx/conf.d/3tview-limits.conf
sudo rm -f /etc/nginx/sites-enabled/3tview-acme
sudo cp deploy/nginx/3tview-signaling.conf.example /etc/nginx/sites-available/3tview-signaling
sudo sed -i 's/signal\.example\.com/<tên-miền-thật>/' /etc/nginx/sites-available/3tview-signaling
sudo ln -s /etc/nginx/sites-available/3tview-signaling /etc/nginx/sites-enabled/3tview-signaling
sudo nginx -t
sudo systemctl reload nginx
```

`3tview-limits.conf` đặt `limit_req`/`limit_conn` theo IP ở tầng biên: `/ws`
6 request/giây (burst 12) và tối đa 32 kết nối đồng thời; `/desktop/`
10 request/giây (burst 20). Đây là lớp bổ sung cho rate limit Kestrel
(120/phút toàn cục, 12/phút enrollment, 30/phút presence), không thay thế. Thiết
bị sau cùng một IP công cộng chia sẻ bucket — nâng rate trong tệp zone nếu cần,
rồi `nginx -t` và reload.

Nếu VPS tắt hoàn toàn IPv6, xóa các dòng `listen [::]...` trong cả hai tệp trước
khi `nginx -t`; chỉ bật lại sau khi IPv6 đã được kiểm định.

`certonly --webroot` **không tự reload Nginx** sau khi gia hạn. Cài deploy hook
để certificate mới thực sự được phục vụ (hook chạy `nginx -t` trước khi reload):

```bash
sudo install -d -o root -g root -m 0755 /etc/letsencrypt/renewal-hooks/deploy
sudo install -o root -g root -m 0755 deploy/letsencrypt/reload-nginx.sh \
  /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh
```

Gia hạn tự động: gói `certbot` của Ubuntu cài timer sẵn. Kiểm tra:

```bash
systemctl list-timers | grep certbot
sudo certbot renew --dry-run
```

Lưu ý thứ tự pin (mục 6): **thêm pin mới vào tài liệu endpoint và triển khai
trước khi** certificate đổi; nếu không, máy khách đã cài sẽ từ chối kết nối.

Sau khi gia hạn, Nginx tự nạp certificate mới ở lần reload của timer; **nhưng
pin của ứng dụng Windows chỉ đổi khi bạn phát hành tài liệu endpoint mới**
(mục 6). Hãy thêm pin mới trước khi certificate đổi, giữ pin cũ trong thời gian
chuyển tiếp — tối đa 4 pin.

## 6. Endpoint tin cậy, pin và luân chuyển

> Quy trình đầy đủ để tạo khóa, ký, xác minh, triển khai và gắn endpoint vào bản
> cài Windows (kèm kiểm tra bản cài không chứa bí mật):
> [ENDPOINT-SIGNING-RELEASE-VI.md](ENDPOINT-SIGNING-RELEASE-VI.md).

Ứng dụng Windows nhúng sẵn URL WSS, bộ pin ban đầu và **khóa công khai ký
endpoint** trong `desktop/ThreeTView.Desktop/embedded-endpoint.json`. Tệp này
không chứa bí mật và được nhúng vào build.

Tạo khóa ký ngoại tuyến (trên máy quản trị, không phải VPS):

```bash
dotnet ThreeTView.Signaling.dll --generate-endpoint-key /secure/endpoint-key.pem
# In ra khóa công khai base64 (an toàn để nhúng). Giữ endpoint-key.pem ngoại tuyến.
```

Tạo payload rồi ký:

```bash
cat > payload.json <<'JSON'
{"url":"wss://signal.example.com/ws",
 "pins":["PIN_HIEN_TAI","PIN_KE_TIEP"],
 "environment":"production",
 "notBefore":"2026-10-01T00:00:00Z",
 "notAfter":"2027-10-01T00:00:00Z",
 "serial":1}
JSON
dotnet ThreeTView.Signaling.dll --sign-endpoint payload.json /secure/endpoint-key.pem signed-endpoint.json
```

Lấy pin của certificate đang phục vụ:

```bash
echo | openssl s_client -connect signal.example.com:443 -servername signal.example.com 2>/dev/null \
  | openssl x509 -noout -fingerprint -sha256
```

Triển khai tài liệu đã ký:

```bash
sudo install -o root -g 3tview-signaling -m 0640 signed-endpoint.json /etc/3tview-signaling/signed-endpoint.json
```

Xác minh tài liệu trước khi triển khai (không cần private key):

```bash
dotnet ThreeTView.Signaling.dll --verify-endpoint signed-endpoint.json /secure/endpoint-key.pem.pub
```

Preflight trên VPS có thể xác minh chữ ký của tài liệu đang phục vụ nếu bạn đặt
đường dẫn **khóa công khai** (không phải private key) trên máy chủ:

```bash
sudo NOVA_ENDPOINT_PUBLIC_KEY=/etc/3tview-signaling/endpoint-key.pem.pub \
  /usr/local/lib/nova/preflight.sh signal.example.com
```

Có thể đặt biến này trong shell của người vận hành; không cần ghi vào unit.
Preflight còn kiểm tra pin hiện tại của certificate có nằm trong tài liệu đã ký,
hạn của tài liệu, hạn certificate và upgrade WSS `101`.

`notBefore`/`notAfter` bị giới hạn tối đa 400 ngày; `serial` phải tăng mỗi lần
phát hành. Tài liệu hết hạn sẽ bị máy khách từ chối, kể cả khi chữ ký hợp lệ.

Trên máy build Windows, cấu hình trust anchor an toàn bằng script (mặc định chỉ
kiểm tra, không ghi):

```powershell
# Kiểm tra và in JSON đề xuất
.\scripts\prepare-release-endpoint.ps1 -SignedEndpoint .\signed-endpoint.json `
  -PublicKey C:\secure\endpoint-key.pem.pub -Environment production

# Ghi vào desktop/ThreeTView.Desktop/embedded-endpoint.json (yêu cầu -Force nếu đã cấu hình)
.\scripts\prepare-release-endpoint.ps1 -SignedEndpoint .\signed-endpoint.json `
  -PublicKey C:\secure\endpoint-key.pem.pub -Environment production -Apply
```

Script chỉ đọc khóa công khai base64 (91 byte P-256 SPKI), từ chối private key,
kiểm tra chữ ký/thời hạn/URL/pin bằng chính thư viện endpoint của ứng dụng, và
xác minh tài liệu khớp trust anchor trước khi ghi. Tệp cũ được sao thành `.bak`
(nhớ xóa, không commit). Sau đó build lại desktop; `scripts/build-release.ps1`
sẽ ghi trạng thái `publicServiceConfigured` vào manifest và báo cáo.

Cơ chế phía máy khách:

1. Nếu có `service-profile.json` do người vận hành đặt (chế độ thử nghiệm/cấu
   hình thủ công) thì dùng ngay — đây là đường duy nhất dành cho môi trường dev.
2. Ngược lại tải `/desktop/endpoint` bằng **TLS công cộng tiêu chuẩn** (chuỗi hệ
   thống + hostname + thu hồi), xác minh chữ ký bằng khóa công khai nhúng, rồi
   lưu cache 24 giờ trong thư mục dữ liệu người dùng.
3. Nếu mạng lỗi, dùng cache đã xác minh; cuối cùng mới dùng pin nhúng ban đầu.

Nhờ vậy có thể đổi pin/URL mà không phát hành lại ứng dụng. Quy trình gia hạn
an toàn: thêm pin mới vào payload → tăng `serial` → ký và triển khai → chờ ít
nhất 48 giờ để máy khách làm mới cache → mới đổi certificate. Khi xoay khóa ký
phải phát hành ứng dụng mới có khóa công khai mới.

**Tách staging và production:** dùng tên miền, khóa ký và pin riêng; build
staging với `environment: "staging"`. Không dùng chung private key, pin hoặc
`service-profile.json` giữa hai môi trường. `service-profile.json` chỉ dành cho
dev/cấu hình thủ công; bản phát hành cho người dùng phải dựa vào endpoint nhúng
đã ký để lần chạy đầu không phải nhập URL/pin.

**Xoay khóa ký endpoint** (không thể vừa xoay vừa giữ tương thích với bản cũ vì
mỗi bản chỉ nhúng một khóa công khai):

1. Tạo khóa mới ngoại tuyến; giữ khóa cũ để xác minh tài liệu cũ.
2. Phát hành bản desktop mới nhúng khóa công khai mới **trước** khi ngừng ký
   bằng khóa cũ; theo dõi tỷ lệ cập nhật.
3. Khi đã đủ người dùng cập nhật, chuyển server sang tài liệu ký bằng khóa mới.
4. Giữ khóa cũ ở nơi lưu trữ ngoại tuyến theo chính sách của bạn; không đưa
   private key lên VPS hay repository.

Tài liệu endpoint không chứa bí mật, nhưng private key ký là tài sản quan trọng:
sao lưu ngoại tuyến có kiểm soát và không đặt trong `/etc/3tview-signaling`.

## 7. coturn (TURN UDP, credential ngắn hạn)

```bash
sudo apt install -y coturn
sudo sed -i 's/^#TURNSERVER_ENABLED=1/TURNSERVER_ENABLED=1/' /etc/default/coturn
sudo cp deploy/coturn/turnserver.conf.example /etc/turnserver.conf
sudo chown root:turnserver /etc/turnserver.conf
sudo chmod 640 /etc/turnserver.conf
```

Thay `__PUBLIC_IP__`, `__TURN_SECRET__` (chuỗi ngẫu nhiên ≥32 byte) và `realm`.
Mật khẩu này phải trùng `ice.turnSecret` trong `server.json`; không có mật khẩu
TURN cố định nào được nhúng trong ứng dụng Windows. Nếu VPS dùng 1:1 NAT, dùng
`external-ip=<public>/<private>` và xác minh bằng phiên thật.

```bash
sudo systemctl enable --now coturn
sudo systemctl status coturn
sudo journalctl -u coturn -n 50 --no-pager
```

Template mở dải `49160–49259/udp` (100 cổng) và đặt `total-quota=100` để quota
không vượt quá số cổng. Mỗi người tham gia được cấp một allocation; một phiên
relay hai chiều chiếm **hai** cổng, nên 100 cổng tương đương khoảng **50 phiên
relay đồng thời** (không phải 100). Siết `user-quota`/`total-quota` theo năng lực
thực tế; đừng đặt quota lớn hơn số cổng.

Sau khi đổi `static-auth-secret`, `external-ip` hoặc dải cổng: khởi động lại
coturn, cập nhật `ice.turnSecret`, khởi động lại signaling rồi chạy lại
`turn-check.sh` và một phiên relay thật.

### 7.1 Dung lượng và chi phí TURN (ước tính)

- Một phiên relay tiêu tốn băng thông server xấp xỉ bitrate video mỗi chiều đã
  relay (cộng thêm RTCP/nhịp gói). Với video một chiều, tính gần đúng **R**
  Mbps cho mỗi phiên; nếu hai chiều cùng có media thì gần **2R**.
- Công thức: dung lượng/tháng ≈ `số_phiên_đồng_thời × R(Mbps) × giờ/ngày × 30 × 0,45 GB`
  (vì 1 Mbps trong 1 giờ ≈ 450 MB).
- Ví dụ: 40 phiên relay đồng thời ở trung bình 3 Mbps, 8 giờ/ngày, 30 ngày ≈
  **13 TB/tháng**. Với màn hình ít thay đổi (trung bình 1 Mbps) ≈ **4,3 TB/tháng**.
  Đây là phép tính lập kế hoạch, **chưa đo** trên hạ tầng thật.
- Chi phí chủ yếu là **băng thông ra** của nhà cung cấp VPS và giới hạn NIC/CPU.
  Hãy lấy đơn giá egress thực tế, đặt cảnh báo hạn mức, và nhớ TURN chỉ dùng khi
  P2P thất bại. 2 vCPU/2 GB chỉ phù hợp cho thử nghiệm tải nhỏ cho tới khi đo
  thực tế; số phiên/CPU và FPS phải được kiểm định, không suy đoán.
- `max-bps=8000000` là trần cho một allocation, không phải cam kết chất lượng.
  Đo bitrate thực của profile trước khi tính công suất.

Signaling cấp credential HMAC-SHA1 dạng `thời_điểm_hết_hạn:phiên` cho từng
người tham gia trong thông điệp `approved`. Hạn credential **bằng hạn phiên**
(tối đa 3600 giây) nên allocation TURN vẫn làm mới được trong suốt phiên; cấu
hình bắt buộc `credentialSeconds >= sessionSeconds` và signaling từ chối khởi
động nếu vi phạm (credential 600 giây trong phiên 3600 giây sẽ làm relay chết
giữa phiên). Khi resume, credential được cấp lại cho lần ICE kết nối lại; không
có credential vĩnh viễn. Các giới hạn `user-quota`, `total-quota`, `max-bps` và
`denied-peer-ip` hạn chế lạm dụng. Relay chỉ UDP; ứng dụng từ chối cấu hình
`turn:` có `transport=tcp` thay vì âm thầm hạ cấp.

Kiểm tra tự động (STUN, khớp secret, một lần cấp phép UDP bằng credential REST):

```bash
sudo /usr/local/lib/nova/turn-check.sh
```

Script không in secret; chạy lại sau mỗi lần đổi `static-auth-secret` hoặc
`external-ip`.

## 8. Tường lửa

```bash
sudo cp deploy/firewall/ufw-nova.sh /root/ufw-nova.sh
sudo bash /root/ufw-nova.sh
```

Script đọc `min-port`/`max-port` từ `/etc/turnserver.conf` để mở **đúng** dải
relay, và từ chối bật UFW nếu cổng SSH của phiên hiện tại khác `SSH_PORT`
(mặc định 22). Nếu SSH không dùng 22:

```bash
sudo SSH_PORT=2222 bash /root/ufw-nova.sh
```

Không mở 3478/tcp hay dải relay TCP. Nếu `/etc/default/ufw` đặt `IPV6=no`,
script cảnh báo; chỉ tạo AAAA khi IPv6 thực sự được kiểm định (mục 2.1).

## 9. Vận hành, giám sát

- Sức khỏe: `curl -fsS https://signal.example.com/health`, `/ready`.
- Tự phục hồi: timer `3tview-signaling-health.timer` (mục 4.2) kiểm tra mỗi phút;
  xem `journalctl -t 3tview-health` để biết số lần lỗi liên tiếp.
- Nhật ký: `journalctl -u 3tview-signaling -f` — chỉ ghi loại lỗi, không ghi token,
  mật khẩu tạm, SDP hay secret. Giới hạn dung lượng ở mục 4.2.
- `ready` gồm số peer đang kết nối và trạng thái lưu bền; đặt cảnh báo 503.
- coturn: `journalctl -u coturn`, theo dõi dung lượng cổng relay.
- Cần **cảnh báo từ bên ngoài** (dịch vụ uptime hoặc máy giám sát khác) cho
  `https://signal.example.com/health` và `/ready`; timer nội bộ không phát hiện
  được mất mạng/DNS/TLS từ phía người dùng.
- Chỉ số người dùng: không cần thu thập nội dung màn hình; lịch sử trên máy
  khách chỉ lưu thời gian, vai trò và mã máy đã băm.
- Phiên tối đa 3600 giây; hết hạn phải chấp thuận lại. Đây là hành vi bảo mật
  hiện có, không phải sự cố kết nối; ghi rõ trong hướng dẫn người dùng.

## 10. Sao lưu, nâng cấp, quay lui

Archive chứa TURN secret, endpoint và bản ghi thiết bị nên phải được mã hóa bằng
khóa **công khai**: VPS chỉ mã hóa, khóa riêng giữ ngoại tuyến. Chọn một cách và
ghi vào `/etc/3tview-signaling/backup-recipient` (root:root, 0600, đúng một dòng
`<age|gpg> <recipient>`):

```bash
# age: tạo cặp khóa trên máy quản trị ngoại tuyến
age-keygen -o /secure/nova/backup-age-identity.txt
echo "age age1..." | sudo tee /etc/3tview-signaling/backup-recipient
sudo chown root:root /etc/3tview-signaling/backup-recipient
sudo chmod 600 /etc/3tview-signaling/backup-recipient

# hoặc gpg: chỉ nhập public key lên VPS
echo "gpg <key-id>" | sudo tee /etc/3tview-signaling/backup-recipient
```

Cài `age` (hoặc `gnupg`) trên VPS. Cấu hình recipient sai làm `backup.sh` dừng;
**không** âm thầm ghi plaintext. Khi chưa cấu hình recipient, script vẫn chạy
nhưng ghi `.tar.gz` plaintext kèm cảnh báo — chỉ dùng tạm và phải mã hóa lại.

- Sao lưu thủ công (không tự đặt lịch; thêm cron/systemd timer nếu muốn):

```bash
sudo /usr/local/lib/nova/backup.sh
sudo ls -l /var/backups/3tview-signaling
```

  Tên archive `3tview-signaling-<stamp>.tar.gz.age` (hoặc `.gpg`) cùng `.sha256`,
  mode 0600; script giữ 14 bản gần nhất (xóa cả checksum đi kèm) và không đẩy dữ
  liệu lên dịch vụ ngoài. Sao lưu không tự đặt lịch; hãy thêm cron/systemd timer
  nếu cần và kiểm tra dung lượng đĩa.
- Khôi phục: `sudo NOVA_BACKUP_AGE_IDENTITY=/root/.../identity.txt
  /usr/local/lib/nova/restore.sh
  /var/backups/3tview-signaling/<tệp>.tar.gz.age` (gpg dùng
  `NOVA_BACKUP_GPG_HOME=<keyring>`). Script xác minh SHA256 trên ciphertext, giải
  mã vào thư mục tạm 0700 (xóa khi thoát), từ chối đường dẫn tuyệt đối/`..`, tự
  sao lưu bản hiện tại, dừng service, khôi phục quyền/owner rồi kiểm tra `/ready`.
  Thêm `--yes` chỉ khi chạy không tương tác.
- Nâng cấp: publish bản mới → dừng service → thay thư mục `/opt/3tview-signaling`
  → `systemctl start` → kiểm tra `/health`, `/ready`, một phiên thật.
- Quay lui: giữ bản publish trước trong `/opt/3tview-signaling.previous`; đổi lại
  thư mục và khởi động. Dữ liệu thiết bị tương thích ngược trong cùng phiên bản
  state; nếu định dạng đổi, giữ bản sao lưu trước khi nâng cấp.
- Certificate: quy trình pin ở mục 6 và deploy hook ở mục 5 là điều kiện để gia
  hạn không làm hỏng máy khách đã cài.
- Sau khi khôi phục/nâng cấp, chạy lại `preflight.sh` và `turn-check.sh`; không
  coi việc service khởi động là đủ.

## 11. Checklist xác minh trên hạ tầng thật

Checklist này chỉ được đánh **PASS** khi chạy trên VPS/DNS/TLS thật với hai máy
khác mạng. Kết quả từ fixture cục bộ hoặc mạng LAN không thay thế được. Ma trận
chi tiết, mẫu gói bằng chứng và tiêu chí PASS nằm trong
[deploy/QUALIFICATION-INTERNET-VI.md](QUALIFICATION-INTERNET-VI.md).

1. `sudo NOVA_ENDPOINT_PUBLIC_KEY=/etc/3tview-signaling/endpoint-key.pem.pub
   /usr/local/lib/nova/preflight.sh signal.example.com` không báo `FAIL` (bao
   gồm loopback binding, TLS, WSS `101`, chữ ký endpoint, pin hiện tại, hạn,
   quyền tệp, script, timer, DNS).
2. `sudo /usr/local/lib/nova/turn-check.sh` trả mã 0 (secret khớp, quota ≤ số
   cổng, UFW đúng dải, allocation UDP bằng credential REST).
3. `curl https://signal.example.com/health` trả `ok`, `/ready` trả 200 và
   `persistence` là `persistent`.
4. `curl https://signal.example.com/desktop/endpoint` trả tài liệu đã ký; chữ ký
   xác minh bằng khóa công khai và pin chứa certificate đang phục vụ.
5. Gia hạn thử: `sudo certbot renew --dry-run` chạy deploy hook và Nginx vẫn
   phục vụ certificate hợp lệ; không đổi pin khi chưa phát hành endpoint mới.
6. Tạo tài khoản/đăng ký trên hai máy Windows khác mạng; lần chạy đầu **không**
   hỏi URL WSS hay pin, tự tải endpoint và đăng ký.
7. Nhập đúng ID + mật khẩu tạm: chủ máy thấy yêu cầu, chấp thuận, video hiển thị;
   nếu cấp quyền thì chuột/phím hoạt động.
8. Nhập sai ID hoặc sai mật khẩu: bị từ chối, không lộ thiết bị có tồn tại hay
   không; sau hơn 5 lần sai, thiết bị tạm khóa theo cửa sổ 1 phút.
9. Chủ máy từ chối và để yêu cầu hết hạn sau `pendingSeconds`: hai phía nhận
   trạng thái rõ ràng, không treo.
10. Chặn UDP để kiểm tra nhánh TURN: UI phải hiển thị "qua TURN relay" và phiên
    vẫn hoạt động; gỡ chặn phải quay lại "P2P trực tiếp" ở phiên mới. Ghi lại
    log `ICE_SELECTED` từ cả hai máy.
11. Khởi động lại signaling giữa phiên: máy khách tự kết nối lại trong thời hạn;
    nếu quá hạn, phiên kết thúc rõ ràng chứ không treo.
12. Đổi mật khẩu trên máy chủ: phiên cũ bị thu hồi, mật khẩu cũ/thiết bị cũ bị
    từ chối; đăng ký lại hoạt động.
13. Để phiên chạy qua `sessionSeconds` (mặc định 3600): phiên kết thúc và phải
    chấp thuận lại; không có gia hạn tự động.
14. TURN với credential hết hạn/sai hoặc secret sai: phiên không thiết lập, lỗi
    rõ ràng, không âm thầm chuyển sang kênh không xác thực.
15. Lưu bằng chứng: ảnh/log hai máy, `preflight.sh`, `turn-check.sh`,
    `journalctl`, thời điểm UTC, commit đã cài; đính kèm vào báo cáo Phase 4B.

Cho tới khi hoàn tất checklist này trên VPS thật, mọi tuyên bố về độ trễ, FPS,
mất gói hay "sẵn sàng sản xuất" phải giữ ở trạng thái **CHƯA XÁC MINH**.

## 12. Những gì còn phụ thuộc bên ngoài

- VPS + IPv4/IPv6 công cộng và quyền mở cổng.
- Tên miền và bản ghi DNS.
- Certificate công cộng (Let's Encrypt) và tự động gia hạn.
- Secret TURN và khóa ký endpoint (người vận hành giữ).
- Kiểm thử đa thiết bị qua Internet thật, mạng hạn chế và đo hiệu năng thực.
- Cảnh báo uptime từ bên ngoài, đơn giá băng thông egress và hạn mức VPS.
- Chứng thư Authenticode và SmartScreen cho bản phát hành thương mại (không có
  trong bản preview chưa ký này).

Không có hành động nào trong các mục trên được thực hiện tự động bởi kho mã này.
