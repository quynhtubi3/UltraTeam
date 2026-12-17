# Runbook triển khai công khai đầu tiên — Ubuntu 24.04 LTS

> Trạng thái: **CHUẨN BỊ XONG / CHƯA CHẠY**. Tài liệu này là quy trình vận hành
> chính xác để người vận hành thực thi sau khi phê duyệt hạ tầng. Không có VPS,
> DNS, cổng công cộng, certificate hay TURN nào được tạo bởi kho mã này.
>
> Chỉ dùng runbook này khi đã có: tên miền thật, IPv4 công cộng, quyền mở cổng,
> quyền cấp certificate và phê duyệt triển khai. Nếu thiếu một mục, dừng lại và
> bổ sung theo checklist ở mục 0.

## 0. Đầu vào bắt buộc và điều kiện dừng

Người vận hành phải cung cấp:

| Biến | Ví dụ | Ghi chú |
| --- | --- | --- |
| `NOVA_DOMAIN` | `signal.example.com` | Tên miền thật do người vận hành kiểm soát |
| `NOVA_PUBLIC_IP` | `203.0.113.10` | IPv4 công cộng của VPS |
| `NOVA_PRIVATE_IP` | `10.0.0.5` | Chỉ khi VPS sau 1:1 NAT |
| `ACME_EMAIL` | `ops@example.com` | Email đăng ký Let's Encrypt |
| `SSH_PORT` | `22` | Cổng SSH thực tế đang dùng |
| `NOVA_STAGE` | `/root/3tview-stage` | Thư mục tạm chứa bản publish + `deploy/` |

Điều kiện dừng tuyệt đối:

- Chưa có phê duyệt mua/tạo VPS.
- Chưa có quyền sửa bản ghi DNS.
- Chưa xác nhận cổng nào được mở trên provider firewall.
- Chưa có nơi lưu private key ký endpoint ngoài VPS.
- Chưa có hai máy Windows ở hai mạng khác nhau để kiểm định.

Không chạy `ufw --force enable`, không đổi DNS, không cấp certificate và không mở
cổng công cộng trước khi người vận hành phê duyệt từng mục.

Đặt biến trong shell (thay giá trị thật):

```bash
export NOVA_DOMAIN=signal.example.com
export NOVA_PUBLIC_IP=203.0.113.10
export NOVA_PRIVATE_IP=          # để trống nếu không dùng 1:1 NAT
export ACME_EMAIL=ops@example.com
export SSH_PORT=22
export NOVA_STAGE=/root/3tview-stage
```

Không dùng các giá trị ví dụ ở trên cho dịch vụ thật.

## 1. Chuẩn bị bản publish trên máy build

Máy build cần .NET 10 SDK và mã nguồn sạch:

```bash
cd /path/to/UltraTeam
git status --short          # phải rỗng
dotnet publish server/ThreeTView.Signaling -c Release -r linux-x64 \
  --self-contained true -p:PublishSingleFile=false -o out/signaling
test -x out/signaling/ThreeTView.Signaling
```

Tạo bundle để đưa lên VPS (chỉ bản publish + thư mục `deploy/`; không đưa
`server.json`, secret, private key hay `.git`):

```bash
mkdir -p /tmp/3tview-bundle/signaling
cp -a out/signaling/. /tmp/3tview-bundle/signaling/
cp -a deploy /tmp/3tview-bundle/deploy
tar -C /tmp/3tview-bundle -czf /tmp/3tview-bundle.tar.gz signaling deploy
sha256sum /tmp/3tview-bundle.tar.gz
```

Trên VPS, sau khi upload:

```bash
sudo install -d -o root -g root -m 0700 "$NOVA_STAGE"
sudo tar -C "$NOVA_STAGE" -xzf /root/3tview-bundle.tar.gz
sudo chown -R root:root "$NOVA_STAGE"
test -x "$NOVA_STAGE/signaling/ThreeTView.Signaling"
test -f "$NOVA_STAGE/deploy/README.vi.md"
```

Không giải nén bundle vào `/opt` trực tiếp; `/opt/3tview-signaling` chỉ chứa payload
đã publish.

## 2. Kiểm tra VPS trước khi cài

```bash
cat /etc/os-release
uname -m
free -h
df -h /
timedatectl
ip -4 addr show scope global
ss -ltnup
```

Kỳ vọng:

- `Ubuntu 24.04` (hoặc 22.04 LTS), `x86_64`.
- Tối thiểu 2 GB RAM, còn trống ≥ 15 GB.
- `System clock synchronized: yes`.
- Có IPv4 công cộng trên interface (hoặc biết rõ 1:1 NAT).
- Không có tiến trình lạ đang nghe 80/443/3478/8081.

Kiểm tra provider firewall (trong bảng điều khiển của nhà cung cấp, không phải
trên VPS) phải cho phép tạm thời:

- `SSH_PORT/tcp`
- `80/tcp` cho ACME HTTP-01
- `443/tcp`
- `3478/udp`
- `49160-49259/udp`

Không mở `8081`, không mở `3478/tcp`, không mở dải relay TCP.

## 3. DNS

Tại nhà cung cấp DNS, tạo bản ghi:

```text
signal.example.com.  A  203.0.113.10
```

Dùng TTL 300–600 giây trong giai đoạn chuyển đổi. Không tạo wildcard.

Chỉ tạo AAAA sau khi IPv6 đã được kiểm định thực tế (coturn/nginx nghe IPv6, UFW
mở IPv6 và một phiên IPv6 thành công). AAAA sớm sẽ làm một số máy khách thử IPv6
trước rồi thất bại.

Kiểm tra từ VPS và từ máy ngoài:

```bash
getent ahosts "$NOVA_DOMAIN"
```

Trên Windows (máy vận hành):

```powershell
Resolve-DnsName signal.example.com -Type A
```

Kết quả phải trỏ đúng `NOVA_PUBLIC_IP`. Nếu chưa đúng, dừng lại; không cấp
certificate khi DNS chưa hội tụ.

## 4. Cài gói tối thiểu

```bash
sudo apt update
sudo apt install -y nginx certbot coturn ufw curl openssl ca-certificates python3 age
```

Không cài .NET runtime trên VPS: bản publish đã self-contained. Kiểm tra:

```bash
nginx -v
certbot --version
turnserver --version
```

Ubuntu 24.04 dùng nginx 1.24; cú pháp `listen 443 ssl http2;` trong template hợp
lệ. Nếu nâng lên nginx ≥ 1.25.1, đổi sang `listen 443 ssl;` + `http2 on;` và chạy
`nginx -t` trước khi reload.

## 5. Tài khoản dịch vụ và thư mục

```bash
id -u 3tview-signaling >/dev/null 2>&1 || \
  sudo useradd --system --home /opt/3tview-signaling --shell /usr/sbin/nologin 3tview-signaling

sudo install -d -o root -g root -m 0755 /opt/3tview-signaling
sudo install -d -o root -g 3tview-signaling -m 0750 /etc/3tview-signaling
sudo install -d -o 3tview-signaling -g 3tview-signaling -m 0700 /var/lib/3tview-signaling
```

`3tview-signaling` không có shell đăng nhập, không sở hữu `/opt`, chỉ ghi được
`/var/lib/3tview-signaling`. Gói `coturn` tự tạo user `turnserver`; không chạy
coturn bằng root.

## 6. Triển khai signaling

```bash
sudo cp -a "$NOVA_STAGE/signaling/." /opt/3tview-signaling/
sudo chown -R root:root /opt/3tview-signaling
test -x /opt/3tview-signaling/ThreeTView.Signaling
```

Tạo cấu hình từ template (không chép `server.json` vào `/opt`):

```bash
sudo cp "$NOVA_STAGE/deploy/signaling/server.json.example" /etc/3tview-signaling/server.json
sudo chown root:3tview-signaling /etc/3tview-signaling/server.json
sudo chmod 640 /etc/3tview-signaling/server.json
```

Thay tên miền mẫu trong `stunUrls`, `turnUrls`, `turnRealm`:

```bash
sudo sed -i "s|turn\.example\.com|$NOVA_DOMAIN|g; s|nova\.example\.com|$NOVA_DOMAIN|g" \
  /etc/3tview-signaling/server.json
```

Tạo TURN secret ngẫu nhiên và ghi vào JSON mà không in ra màn hình:

```bash
TURN_SECRET="$(openssl rand -hex 32)"

sudo env TURN_SECRET="$TURN_SECRET" python3 - <<'PY'
import json, os
path = "/etc/3tview-signaling/server.json"
with open(path, encoding="utf-8") as handle:
    data = json.load(handle)
data["ice"]["turnSecret"] = os.environ["TURN_SECRET"]
with open(path, "w", encoding="utf-8") as handle:
    json.dump(data, handle, indent=2)
    handle.write("\n")
PY
```

Kiểm tra cấu hình không in secret:

```bash
sudo python3 - <<'PY'
import json
with open("/etc/3tview-signaling/server.json", encoding="utf-8") as handle:
    data = json.load(handle)
ice = data["ice"]
print("listenAddress:", data["listenAddress"])
print("behindProxy:", data["behindProxy"])
print("trustedProxies:", data["trustedProxies"])
print("enableDesktopEnrollment:", data["enableDesktopEnrollment"])
print("allowLegacyCredentials:", data["allowLegacyCredentials"])
print("stateDirectory:", data["stateDirectory"])
print("sessionSeconds:", data["sessionSeconds"])
print("credentialSeconds:", ice["credentialSeconds"])
print("stunUrls:", ice["stunUrls"])
print("turnUrls:", ice["turnUrls"])
print("turnRealm:", ice["turnRealm"])
print("turnSecret length:", len(ice["turnSecret"]))
PY
```

Kỳ vọng: `listenAddress=127.0.0.1`, `behindProxy=true`, `trustedProxies=["127.0.0.1"]`,
`enableDesktopEnrollment=true`, `allowLegacyCredentials=false`,
`stateDirectory=/var/lib/3tview-signaling`, `sessionSeconds=3600`,
`credentialSeconds=3600`, `turnSecret length=64`. Credential phải có hạn bằng
phiên (`credentialSeconds >= sessionSeconds`); signaling từ chối khởi động nếu
credential ngắn hơn phiên vì allocation TURN sẽ không làm mới được giữa phiên.

Tệp môi trường và unit:

```bash
sudo cp "$NOVA_STAGE/deploy/signaling/3tview-signaling.env.example" /etc/3tview-signaling/3tview-signaling.env
sudo chown root:3tview-signaling /etc/3tview-signaling/3tview-signaling.env
sudo chmod 600 /etc/3tview-signaling/3tview-signaling.env

sudo cp "$NOVA_STAGE/deploy/signaling/3tview-signaling.service" /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now 3tview-signaling
sudo systemctl --no-pager --full status 3tview-signaling
curl -fsS http://127.0.0.1:8081/health
curl -fsS http://127.0.0.1:8081/ready
```

`/desktop/endpoint` sẽ trả 503 cho tới khi endpoint đã ký được triển khai ở mục
11. Đó là hành vi đúng, không phải lỗi signaling.

Nếu khởi động thất bại:

```bash
sudo journalctl -u 3tview-signaling -n 100 --no-pager
```

## 7. Nginx và TLS công cộng

### 7.1 Cấp certificate lần đầu bằng site HTTP-only

Không bật cấu hình `3tview-signaling` trước khi certificate tồn tại: template tham
chiếu `/etc/letsencrypt/live/.../fullchain.pem` nên `nginx -t` sẽ thất bại.

```bash
sudo install -d -o www-data -g www-data -m 0755 /var/www/certbot
sudo cp "$NOVA_STAGE/deploy/nginx/3tview-acme-bootstrap.conf.example" \
  /etc/nginx/sites-available/3tview-acme
sudo sed -i "s/signal\.example\.com/$NOVA_DOMAIN/g" /etc/nginx/sites-available/3tview-acme
sudo ln -sf /etc/nginx/sites-available/3tview-acme /etc/nginx/sites-enabled/3tview-acme
sudo rm -f /etc/nginx/sites-enabled/default
sudo nginx -t
sudo systemctl reload nginx
```

Nếu VPS tắt hoàn toàn IPv6, xóa các dòng `listen [::]...` trong tệp vừa copy
trước khi `nginx -t`.

Cấp certificate (cổng 80 phải mở ở provider firewall):

```bash
sudo certbot certonly --webroot -w /var/www/certbot \
  -d "$NOVA_DOMAIN" -m "$ACME_EMAIL" --agree-tos --non-interactive
sudo test -s "/etc/letsencrypt/live/$NOVA_DOMAIN/fullchain.pem"
```

### 7.2 Bật site signaling thật

Cài zone giới hạn biên **trước** site signaling: site tham chiếu `nova_ws`,
`nova_api`, `nova_conn` nên `nginx -t` sẽ thất bại nếu thiếu tệp zone.

```bash
sudo install -o root -g root -m 0644 "$NOVA_STAGE/deploy/nginx/3tview-limits.conf.example" \
  /etc/nginx/conf.d/3tview-limits.conf
sudo rm -f /etc/nginx/sites-enabled/3tview-acme
sudo cp "$NOVA_STAGE/deploy/nginx/3tview-signaling.conf.example" \
  /etc/nginx/sites-available/3tview-signaling
sudo sed -i "s/signal\.example\.com/$NOVA_DOMAIN/g" \
  /etc/nginx/sites-available/3tview-signaling
sudo ln -sf /etc/nginx/sites-available/3tview-signaling /etc/nginx/sites-enabled/3tview-signaling
sudo nginx -t
sudo systemctl reload nginx
curl -fsS "https://$NOVA_DOMAIN/health"
```

Giới hạn biên: `/ws` 6 request/giây/IP (burst 12, tối đa 32 kết nối đồng thời/IP);
`/desktop/` 10 request/giây/IP (burst 20). Đây là lớp chống lạm dụng thô trước
rate limit của Kestrel (120/phút toàn cục, 12/phút enrollment, 30/phút presence).
Mọi thiết bị sau cùng một IP công cộng (NAT) chia sẻ bucket; nếu có nhiều thiết bị
sau một IP, nâng rate trong `/etc/nginx/conf.d/3tview-limits.conf` rồi `nginx -t`
và reload. Không bỏ limit mà không có lớp thay thế.

Nếu `curl` từ VPS bị hairpin/NAT, kiểm tra từ máy ngoài. Không bỏ qua lỗi TLS.

### 7.3 Hook gia hạn

`certbot certonly --webroot` không tự reload Nginx sau khi gia hạn:

```bash
sudo install -d -o root -g root -m 0755 /etc/letsencrypt/renewal-hooks/deploy
sudo install -o root -g root -m 0755 "$NOVA_STAGE/deploy/letsencrypt/reload-nginx.sh" \
  /etc/letsencrypt/renewal-hooks/deploy/reload-nginx.sh
sudo certbot renew --dry-run
systemctl list-timers | grep certbot
```

Trước khi certificate thực sự đổi, phải phát hành endpoint mới có pin kế tiếp
(mục 11). Không để việc gia hạn tự động làm máy khách đã cài mất kết nối.

## 8. coturn UDP có xác thực

```bash
sudo sed -i 's/^#TURNSERVER_ENABLED=1/TURNSERVER_ENABLED=1/' /etc/default/coturn
sudo cp "$NOVA_STAGE/deploy/coturn/turnserver.conf.example" /etc/turnserver.conf
sudo chown root:turnserver /etc/turnserver.conf
sudo chmod 640 /etc/turnserver.conf
```

Chọn `EXTERNAL_IP`:

```bash
if [ -n "$NOVA_PRIVATE_IP" ]; then
  export EXTERNAL_IP="$NOVA_PUBLIC_IP/$NOVA_PRIVATE_IP"
else
  export EXTERNAL_IP="$NOVA_PUBLIC_IP"
fi
```

Thay placeholder, realm và secret (secret lấy từ biến `TURN_SECRET` ở mục 6; nếu
shell đã mất biến, đọc lại từ `server.json` bằng Python, không in ra):

```bash
TURN_SECRET="$(sudo python3 - <<'PY'
import json
with open("/etc/3tview-signaling/server.json", encoding="utf-8") as handle:
    print(json.load(handle)["ice"]["turnSecret"])
PY
)"

sudo env EXTERNAL_IP="$EXTERNAL_IP" TURN_SECRET="$TURN_SECRET" NOVA_DOMAIN="$NOVA_DOMAIN" python3 - <<'PY'
import os
path = "/etc/turnserver.conf"
with open(path, encoding="utf-8") as handle:
    text = handle.read()
text = text.replace("__PUBLIC_IP__", os.environ["EXTERNAL_IP"])
text = text.replace("__TURN_SECRET__", os.environ["TURN_SECRET"])
text = text.replace("realm=nova.example.com", "realm=" + os.environ["NOVA_DOMAIN"])
with open(path, "w", encoding="utf-8") as handle:
    handle.write(text)
PY
sudo chown root:turnserver /etc/turnserver.conf
sudo chmod 640 /etc/turnserver.conf
```

Khởi động và kiểm tra không in secret:

```bash
sudo systemctl enable --now coturn
sudo systemctl --no-pager --full status coturn
sudo journalctl -u coturn -n 50 --no-pager
sudo awk -F= '/^static-auth-secret=/{print "TURN secret length:", length($2)}' /etc/turnserver.conf
sudo grep -E '^(listening-ip|external-ip|realm|min-port|max-port|total-quota|user-quota|max-bps|use-auth-secret|no-tcp|no-tcp-relay)=' /etc/turnserver.conf
```

Kỳ vọng: secret dài 64 ký tự; `external-ip` đúng public (hoặc `public/private`);
`min-port=49160`, `max-port=49259`, `total-quota=100`, `user-quota=4`,
`max-bps=8000000`; có `no-tcp`, `no-tcp-relay`.

## 9. Tường lửa

Xác nhận cổng SSH thực tế trước khi bật UFW:

```bash
sudo sshd -T | grep -E '^port '
```

Nếu cổng khác 22, đặt `SSH_PORT` tương ứng. Chạy script với biến `SSH_CONNECTION`
được giữ lại để guard chống tự khóa hoạt động:

```bash
sudo --preserve-env=SSH_CONNECTION SSH_PORT="$SSH_PORT" \
  bash "$NOVA_STAGE/deploy/firewall/ufw-nova.sh"
```

Nếu đang kết nối qua console/provider, guard có thể không thấy `SSH_CONNECTION`;
vẫn phải kiểm tra `sshd -T` và mở đúng cổng SSH trước khi xác nhận.

Kiểm tra:

```bash
sudo ufw status verbose
sudo ss -ltnp | grep -E ':(22|80|443|8081)\b' || true
sudo ss -lunp | grep -E ':(3478|49160)\b' || true
```

Kỳ vọng: cho phép SSH_PORT/tcp, 80/tcp, 443/tcp, 3478/udp, 49160:49259/udp;
không có 8081 public; 8081 chỉ `127.0.0.1`; không có TCP cho TURN.

## 10. Script vận hành, health timer, journald

```bash
sudo install -d -o root -g root -m 0755 /usr/local/lib/nova
sudo install -o root -g root -m 0750 "$NOVA_STAGE/deploy/scripts/3tview-health-check.sh" /usr/local/lib/nova/health-check.sh
sudo install -o root -g root -m 0750 "$NOVA_STAGE/deploy/scripts/3tview-backup.sh"      /usr/local/lib/nova/backup.sh
sudo install -o root -g root -m 0750 "$NOVA_STAGE/deploy/scripts/3tview-restore.sh"     /usr/local/lib/nova/restore.sh
sudo install -o root -g root -m 0750 "$NOVA_STAGE/deploy/scripts/3tview-backup-crypto.sh" /usr/local/lib/nova/3tview-backup-crypto.sh
sudo install -o root -g root -m 0750 "$NOVA_STAGE/deploy/scripts/3tview-preflight.sh"   /usr/local/lib/nova/preflight.sh
sudo install -o root -g root -m 0750 "$NOVA_STAGE/deploy/scripts/3tview-turn-check.sh"  /usr/local/lib/nova/turn-check.sh

sudo install -d -o root -g root -m 0755 /opt/3tview-signaling/deploy
sudo install -o root -g root -m 0644 "$NOVA_STAGE/deploy/README.vi.md" \
  "$NOVA_STAGE/deploy/QUALIFICATION-INTERNET-VI.md" \
  "$NOVA_STAGE/deploy/RUNBOOK-UBUNTU-24.04-VI.md" \
  /opt/3tview-signaling/deploy/
```

Tên cài đặt **không** có tiền tố `3tview-`; unit health tìm
`/usr/local/lib/nova/health-check.sh`, còn `restore.sh` gọi `backup.sh` cùng thư mục.

```bash
sudo cp "$NOVA_STAGE/deploy/systemd/3tview-signaling-health.service" \
  "$NOVA_STAGE/deploy/systemd/3tview-signaling-health.timer" /etc/systemd/system/
sudo systemctl daemon-reload
sudo systemctl enable --now 3tview-signaling-health.timer
systemctl list-timers 3tview-signaling-health.timer
journalctl -t 3tview-health -n 20 --no-pager
```

Timer dùng `OnUnitInactiveSec=1min`; lần đầu sau 2 phút từ boot. Trạng thái đếm
lỗi nằm ở `/var/lib/3tview-health/failures`.

Giới hạn journal:

```bash
sudo install -d -o root -g root -m 0755 /etc/systemd/journald.conf.d
sudo cp "$NOVA_STAGE/deploy/journald/99-3tview-signaling.conf" /etc/systemd/journald.conf.d/
sudo systemctl restart systemd-journald
journalctl --disk-usage
```

## 11. Endpoint đã ký và triển khai

Quy trình đầy đủ, gồm ràng buộc bản cài Windows và kiểm tra bí mật:
[ENDPOINT-SIGNING-RELEASE-VI.md](ENDPOINT-SIGNING-RELEASE-VI.md).

Thực hiện phần tạo khóa/ký trên **máy quản trị ngoại tuyến**, không phải VPS.

### 11.1 Lấy pin certificate hiện tại

```bash
PIN="$(sudo openssl x509 -in "/etc/letsencrypt/live/$NOVA_DOMAIN/cert.pem" \
  -noout -fingerprint -sha256 | cut -d= -f2 | tr -d ':' | tr 'A-F' 'a-f')"
printf '%s\n' "$PIN"
```

Pin phải dài 64 ký tự hex.

### 11.2 Tạo khóa ký ngoại tuyến

Trên máy quản trị có bản publish Linux và .NET runtime phù hợp:

```bash
export NOVA_TOOL=/path/to/out/signaling/ThreeTView.Signaling
"$NOVA_TOOL" --generate-endpoint-key /secure/nova/endpoint-key.pem
stat -c '%a %n' /secure/nova/endpoint-key.pem /secure/nova/endpoint-key.pem.pub
```

Kỳ vọng: private key mode 600; public key là base64 SubjectPublicKeyInfo P-256
(91 byte khi giải mã). Sao lưu private key ngoại tuyến có kiểm soát; không đưa
lên VPS, không commit, không gửi qua chat/email.

### 11.3 Tạo payload, ký và xác minh

```bash
NOT_BEFORE="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
NOT_AFTER="$(date -u -d '+365 days' +%Y-%m-%dT%H:%M:%SZ)"

cat > payload.json <<JSON
{"url":"wss://$NOVA_DOMAIN/ws",
 "pins":["$PIN"],
 "environment":"production",
 "notBefore":"$NOT_BEFORE",
 "notAfter":"$NOT_AFTER",
 "serial":1}
JSON

"$NOVA_TOOL" --sign-endpoint payload.json /secure/nova/endpoint-key.pem signed-endpoint.json
"$NOVA_TOOL" --verify-endpoint signed-endpoint.json /secure/nova/endpoint-key.pem.pub
```

`--verify-endpoint` phải in payload đã xác minh. Kiểm tra thủ công:

- `url` đúng `wss://<domain>/ws`.
- `environment=production`.
- `pins` chứa đúng pin hiện tại.
- `notAfter` còn hạn, tối đa 400 ngày kể từ `notBefore`.
- `serial` tăng mỗi lần phát hành.

Không dùng `signal.invalid`, domain giả hay chứng chỉ tự ký cho bản phát hành.

### 11.4 Triển khai endpoint và public key

```bash
# Từ máy quản trị, chỉ upload tài liệu đã ký và public key
scp signed-endpoint.json endpoint-key.pem.pub root@"$NOVA_PUBLIC_IP":/tmp/

# Trên VPS
sudo install -o root -g 3tview-signaling -m 0640 /tmp/signed-endpoint.json \
  /etc/3tview-signaling/signed-endpoint.json
sudo install -o root -g root -m 0644 /tmp/endpoint-key.pem.pub \
  /etc/3tview-signaling/endpoint-key.pem.pub
sudo rm -f /tmp/signed-endpoint.json /tmp/endpoint-key.pem.pub

curl -fsS "https://$NOVA_DOMAIN/desktop/endpoint" | head -c 120; echo
```

Không chép private key lên VPS. Public key chỉ dùng cho preflight/verify.

## 12. Xác minh công khai bắt buộc

```bash
sudo NOVA_ENDPOINT_PUBLIC_KEY=/etc/3tview-signaling/endpoint-key.pem.pub \
  /usr/local/lib/nova/preflight.sh "$NOVA_DOMAIN"

sudo /usr/local/lib/nova/turn-check.sh
sudo NOVA_TURN_HOST="$NOVA_PUBLIC_IP" /usr/local/lib/nova/turn-check.sh

curl -fsS "https://$NOVA_DOMAIN/health"
curl -fsS "https://$NOVA_DOMAIN/ready"
curl -fsS "https://$NOVA_DOMAIN/desktop/endpoint" >/dev/null
sudo certbot renew --dry-run
```

`preflight.sh` phải không có `FAIL`. Nó kiểm tra: service active, `/health`,
`/ready`, 8081 chỉ loopback, endpoint tải được, URL/env/hạn, chữ ký (khi có public
key), TLS chain, pin hiện tại nằm trong endpoint, hạn certificate, WSS `101`,
quyền tệp, script/timer (gồm helper mã hóa backup), mode của `backup-recipient`,
zone giới hạn Nginx, `nginx -t`, DNS. Cảnh báo `WARN` nghĩa là chưa đủ điều kiện
go-live dù không phải `FAIL`: không có `backup-recipient` thì backup là plaintext.

`turn-check.sh` phải trả mã 0. Kiểm tra bằng `NOVA_TURN_HOST=$NOVA_PUBLIC_IP`
chỉ chứng minh allocation từ chính VPS; **không** thay thế phiên TURN thật từ mạng
khác. Ghi lại cả hai kết quả.

Nếu `preflight` báo endpoint hết hạn sớm (<14 ngày) hoặc certificate <7 ngày,
không mở lưu lượng; gia hạn/cập nhật endpoint trước.

## 13. Sao lưu, khôi phục, nâng cấp, quay lui

Archive chứa TURN secret, endpoint và bản ghi thiết bị; phải mã hóa trước khi ghi
đĩa. Cấu hình **khóa công khai** (age hoặc gpg) để VPS chỉ mã hóa được, không giải
mã được; khóa riêng giữ ngoại tuyến. Chọn **một** cách:

```bash
# age (khuyến nghị): tạo cặp khóa trên máy quản trị ngoại tuyến
age-keygen -o /secure/nova/backup-age-identity.txt
# in public key age1... rồi nhập vào VPS
echo "age <age1...>" | sudo tee /etc/3tview-signaling/backup-recipient
sudo chown root:root /etc/3tview-signaling/backup-recipient
sudo chmod 600 /etc/3tview-signaling/backup-recipient
```

```bash
# gpg: nhập public key của bạn trên VPS, không đặt khóa riêng ở đó
echo "gpg <key-id-hoặc-email>" | sudo tee /etc/3tview-signaling/backup-recipient
sudo chown root:root /etc/3tview-signaling/backup-recipient
sudo chmod 600 /etc/3tview-signaling/backup-recipient
```

Cài gói mã hóa tương ứng trên VPS (`sudo apt install -y age` hoặc `gnupg`). Tệp
`backup-recipient` phải đúng một dòng `<age|gpg> <recipient>`; cấu hình sai làm
`backup.sh` dừng, không âm thầm ghi plaintext.

Sau khi endpoint đã triển khai:

```bash
sudo /usr/local/lib/nova/backup.sh
sudo ls -l /var/backups/3tview-signaling
sudo stat -c '%a %n' /var/backups/3tview-signaling/*
```

Kỳ vọng: archive tên `3tview-signaling-<stamp>.tar.gz.age` (hoặc `.gpg`) cùng
`.sha256`; mode 600; giữ 14 bản gần nhất; nếu chưa cấu hình recipient, script vẫn
ghi `.tar.gz` plaintext nhưng in cảnh báo — chỉ chấp nhận khi không có lựa chọn
khác và phải mã hóa lại ngay. Không commit, không upload dịch vụ lạ.

Khôi phục (chỉ khi cần; thử trên staging trước). Với archive mã hóa, đặt khóa
riêng ngoại tuyến vào chỗ root đọc được, giải mã xong thì gỡ ngay:

```bash
# age
sudo NOVA_BACKUP_AGE_IDENTITY=/root/backup-age-identity.txt \
  /usr/local/lib/nova/restore.sh /var/backups/3tview-signaling/<archive>.tar.gz.age
# gpg (keyring có khóa riêng; không dùng keyring của service)
sudo NOVA_BACKUP_GPG_HOME=/root/.gnupg-backup \
  /usr/local/lib/nova/restore.sh /var/backups/3tview-signaling/<archive>.tar.gz.gpg
```

Script xác minh SHA256 trên **ciphertext**, giải mã vào thư mục tạm mode 700 (xóa
khi thoát), từ chối đường dẫn tuyệt đối/`..`, tự sao lưu bản hiện tại, dừng
service, khôi phục quyền/owner rồi kiểm tra `/ready`. Không giải mã archive ra
`/tmp` dùng chung hay để plaintext tồn tại sau khi restore.

Nâng cấp:

1. Publish bản mới, kiểm tra test.
2. `sudo systemctl stop 3tview-signaling`.
3. `sudo mv /opt/3tview-signaling /opt/3tview-signaling.previous`.
4. Giải nén bản mới vào `/opt/3tview-signaling`, giữ `server.json`/env/endpoint.
5. `sudo systemctl start 3tview-signaling`; kiểm tra `/health`, `/ready`, preflight.
6. Nếu lỗi, đổi lại `/opt/3tview-signaling.previous` và khởi động.

## 14. Cổng go-live và bằng chứng

Chỉ coi là "đã triển khai công khai" khi:

1. `preflight.sh` không `FAIL`, `turn-check.sh` trả 0, `certbot renew --dry-run` đạt.
2. `https://<domain>/health` trả `ok`, `/ready` trả 200 với `persistence=persistent`.
3. `/desktop/endpoint` trả tài liệu đã ký, chữ ký khớp public key, pin khớp cert.
4. Bản cài Windows lấy từ release manifest có `publicServiceConfigured=true`,
   `endpointEnvironment=production`; lần chạy đầu không hỏi URL/pin.
5. Hai máy Windows ở hai mạng khác nhau hoàn tất tối thiểu I-01…I-17 trong
   `deploy/QUALIFICATION-INTERNET-VI.md` với bằng chứng hai phía + server.
6. Không có secret/token/mật khẩu trong log, ảnh, báo cáo hay issue.
7. TURN thật: có `ICE_SELECTED local=relay` và lưu lượng qua relay; P2P thật:
   `ICE_SELECTED` không phải relay. Không suy đoán từ độ trễ.

Lưu bằng chứng vào `artifacts/network/internet-<UTC>-<testId>/` theo mục 2 của
QUALIFICATION. Không đánh PASS cho bất kỳ mục chưa chạy.

## 15. Checklist đầu vào còn thiếu (nếu chưa thể chạy)

- [ ] Tên miền thật + quyền sửa DNS.
- [ ] IPv4 công cộng tĩnh; xác nhận có 1:1 NAT hay không.
- [ ] Phê duyệt danh sách cổng và provider firewall.
- [ ] Email ACME.
- [ ] Nơi lưu private key ký endpoint ngoại tuyến + người chịu trách nhiệm.
- [ ] Hai máy Windows ở hai mạng khác nhau.
- [ ] Người vận hành phê duyệt từng bước mở cổng/cấp certificate.
- [ ] Kế hoạch dung lượng/chi phí egress (xem
  [báo cáo bảo mật và chi phí](../artifacts/phase4b2-security-cost.md)).

Khi tất cả đã có, thực hiện tuần tự mục 1 → 14. Không bỏ qua mục 12 và 14.
