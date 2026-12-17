# Ký endpoint và ràng buộc bản phát hành Windows

> Trạng thái: **CHUẨN BỊ XONG / CHƯA CÓ ENDPOINT CÔNG CỘNG THẬT**.
> `desktop/ThreeTView.Desktop/embedded-endpoint.json` vẫn là template rỗng, bản
> Preview hiện tại có `publicServiceConfigured=false`. Tài liệu này mô tả quy
> trình đã có trong mã nguồn để tạo, ký, xác minh và gắn endpoint vào bản cài.
> Không có tên miền, certificate, khóa ký hay endpoint công cộng nào được tạo bởi
> kho mã này.
>
> **Không dùng endpoint giả, `signal.invalid`, chứng chỉ tự ký hay khóa thử nghiệm
> để đóng bản phát hành như thể đó là dịch vụ thật.** Nếu chưa có DNS/TLS thật,
> giữ template rỗng và ghi `publicServiceConfigured=false`.

## 1. Thành phần đang có

| Thành phần | Vai trò |
| --- | --- |
| `server/ThreeTView.Signaling/EndpointTool.cs` | Sinh khóa P-256, ký và xác minh tài liệu endpoint, xác minh trust anchor nhúng |
| `shared/ThreeTView.Endpoint/EndpointBootstrap.cs` | Định dạng tài liệu, domain separation, kiểm tra URL/pin/thời hạn/serial |
| `desktop/ThreeTView.Desktop/embedded-endpoint.json` | Trust anchor công khai được nhúng vào bản cài |
| `scripts/prepare-release-endpoint.ps1` | Chỉ đọc public key, xác minh tài liệu rồi ghi trust anchor |
| `desktop/ThreeTView.Desktop/Services/EndpointResolver.cs` | Tự động tải endpoint đã ký khi chạy lần đầu và cache 24 giờ |
| `deploy/scripts/3tview-preflight.sh` | Xác minh chữ ký, hạn, pin và WSS công khai trên VPS |

Payload đầu vào (chưa ký):

```json
{
  "url": "wss://signal.example.com/ws",
  "pins": ["<64 hex>"],
  "environment": "production",
  "notBefore": "2026-11-01T00:00:00Z",
  "notAfter": "2027-10-01T00:00:00Z",
  "serial": 1
}
```

Tài liệu đã ký là wrapper chứa payload base64 và chữ ký base64:

```json
{"payload":"<base64 JSON payload>","signature":"<base64 P1363 64 byte>"}
```

Chữ ký dùng ECDSA P-256/SHA-256, domain separation
`NovaRemote.Endpoint.v1\n`, tối đa 4 pin, thời hạn tối đa 400 ngày.

## 2. Nguyên tắc khóa và môi trường

- Private key ký endpoint chỉ tồn tại **ngoại tuyến** trên máy quản trị hoặc thiết
  bị lưu trữ mã hóa; không nằm trên VPS, repo, CI, chat, email hay ảnh chụp.
- Chỉ public key base64 (91 byte P-256 SubjectPublicKeyInfo) và tài liệu đã ký
  được đưa lên máy chủ. Public key có thể công khai.
- Mỗi bản cài nhúng **một** khóa công khai. Xoay khóa ký bắt buộc phát hành bản
  cài mới; không thể vừa xoay vừa tương thích với bản cũ.
- Staging và production dùng tên miền, khóa ký, pin và endpoint riêng. Không dùng
  chung private key hoặc `service-profile.json` giữa hai môi trường.
- `service-profile.json` chỉ dành cho dev/cấu hình thủ công. Bản phát hành cho
  người dùng phải dựa vào endpoint nhúng đã ký.

## 3. Điều kiện tiên quyết trước khi ký bản thật

Chỉ bắt đầu khi tất cả đã có:

- [ ] Tên miền thật đã trỏ đúng VPS và đã hội tụ DNS.
- [ ] Certificate công khai còn hạn, chuỗi TLS hợp lệ trên máy khách sạch.
- [ ] `https://<domain>/health` và `/desktop/endpoint` trả lời qua Internet.
- [ ] Pin SHA-256 của certificate đang phục vụ (64 hex).
- [ ] Nơi lưu private key ngoại tuyến, người chịu trách nhiệm và bản sao lưu.
- [ ] Phê duyệt của người vận hành cho việc phát hành endpoint và bản cài.

Lấy pin hiện tại (trên VPS, không in private key):

```bash
PIN="$(sudo openssl x509 -in "/etc/letsencrypt/live/$NOVA_DOMAIN/cert.pem" \
  -noout -fingerprint -sha256 | cut -d= -f2 | tr -d ':' | tr 'A-F' 'a-f')"
printf '%s\n' "$PIN"
```

## 4. Tạo khóa ký ngoại tuyến

Dùng bản publish self-contained đã tạo ở mục 1 của
[RUNBOOK-UBUNTU-24.04-VI.md](RUNBOOK-UBUNTU-24.04-VI.md), hoặc bản build
`server/ThreeTView.Signaling/bin/Release/net10.0/ThreeTView.Signaling.dll` với
.NET 10 runtime:

```bash
export NOVA_TOOL=/path/to/out/signaling/ThreeTView.Signaling
"$NOVA_TOOL" --generate-endpoint-key /secure/nova/endpoint-key.pem
stat -c '%a %n' /secure/nova/endpoint-key.pem /secure/nova/endpoint-key.pem.pub
```

Kỳ vọng:

- `endpoint-key.pem` mode `600`; `.pub` chứa base64 91 byte khi giải mã.
- Công cụ in public key base64; chỉ giá trị này được nhúng vào bản cài.
- Sao lưu private key vào nơi mã hóa/offline có kiểm soát. Không chép lên VPS.

Nếu khóa đã tồn tại, **không ghi đè**. Tạo khóa mới chỉ khi chủ động xoay khóa.

## 5. Tạo payload, ký và xác minh

Trên máy quản trị ngoại tuyến:

```bash
NOT_BEFORE="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
NOT_AFTER="$(date -u -d '+365 days' +%Y-%m-%dT%H:%M:%SZ)"
PIN="<pin-lay-o-muc-3>"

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

`--verify-endpoint` phải in payload đã xác minh và trả mã 0. Kiểm tra thủ công:

- [ ] `url` đúng `wss://<domain>/ws`, không query/fragment/userinfo/loopback.
- [ ] `environment=production` (hoặc `staging` cho môi trường thử).
- [ ] `pins` chứa đúng pin hiện tại; nếu sắp gia hạn, thêm pin kế tiếp (tối đa 4).
- [ ] `notBefore` không ở tương lai quá 5 phút; `notAfter` còn hạn.
- [ ] Khoảng `notBefore` → `notAfter` không quá 400 ngày.
- [ ] `serial` tăng so với tài liệu trước.
- [ ] Chữ ký xác minh bằng đúng public key sẽ nhúng.

Không dùng giá trị ví dụ trong tài liệu này cho dịch vụ thật.

## 6. Triển khai tài liệu đã ký lên VPS

Chỉ upload tài liệu đã ký và public key:

```bash
scp signed-endpoint.json endpoint-key.pem.pub root@"$NOVA_PUBLIC_IP":/tmp/

# Trên VPS
sudo install -o root -g 3tview-signaling -m 0640 /tmp/signed-endpoint.json \
  /etc/3tview-signaling/signed-endpoint.json
sudo install -o root -g root -m 0644 /tmp/endpoint-key.pem.pub \
  /etc/3tview-signaling/endpoint-key.pem.pub
sudo rm -f /tmp/signed-endpoint.json /tmp/endpoint-key.pem.pub
```

Không chép private key lên VPS. Kiểm tra công khai và chữ ký:

```bash
curl -fsS "https://$NOVA_DOMAIN/desktop/endpoint" >/dev/null
sudo NOVA_ENDPOINT_PUBLIC_KEY=/etc/3tview-signaling/endpoint-key.pem.pub \
  /usr/local/lib/nova/preflight.sh "$NOVA_DOMAIN"
```

`preflight.sh` phải không có `FAIL`, gồm kiểm tra chữ ký, hạn, pin hiện tại nằm
trong tài liệu, TLS chain và WSS `101`. Không đánh PASS nếu chưa chạy thật.

## 7. Gắn endpoint vào bản phát hành Windows

Chạy trên máy build Windows với .NET 10 SDK. Script chỉ đọc public key và từ chối
private key.

Kiểm tra trước, chưa ghi:

```powershell
.\scripts\prepare-release-endpoint.ps1 -SignedEndpoint .\signed-endpoint.json `
  -PublicKey C:\secure\endpoint-key.pem.pub -Environment production
```

Ghi trust anchor (chỉ sau khi endpoint thật đã hoạt động):

```powershell
.\scripts\prepare-release-endpoint.ps1 -SignedEndpoint .\signed-endpoint.json `
  -PublicKey C:\secure\endpoint-key.pem.pub -Environment production -Apply
```

Script:

- Từ chối tệp chứa `PRIVATE KEY`.
- Yêu cầu public key base64 đúng 91 byte.
- Xác minh chữ ký/thời hạn/URL/pin bằng chính thư viện endpoint của ứng dụng.
- Xác minh tài liệu khớp trust anchor đề xuất trước khi ghi (dùng `--verify-embedded`
  nội bộ).
- Khi ghi đè trust anchor đã cấu hình (`-Apply -Force`), bắt buộc tài liệu mới
  còn ít nhất **một pin** của trust anchor hiện tại; nếu không, máy khách đã cài
  sẽ không kết nối được khi phải dùng pin nhúng. Giữ pin cũ trong cửa sổ chuyển
  tiếp theo mục 10 (`pin-continuity`).
- Sao lưu `embedded-endpoint.json.bak` nếu đã có cấu hình; **không commit** `.bak`.

Sau đó chạy lại test và đóng gói:

```powershell
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/build-release.ps1 -AllowDirty
```

Trong phát hành chính thức, commit cây làm việc sạch và bỏ `-AllowDirty` để
manifest ghi `sourceDirty=false`. `-AllowDirty` chỉ dùng cho bản dựng cục bộ.

### 7.1 Khi chưa có hạ tầng thật

Giữ `embedded-endpoint.json` rỗng và đóng bản Preview bình thường. Manifest và
báo cáo phải ghi:

```text
publicServiceConfigured=false
endpointEnvironment=""
```

Bản Preview đó:

- Không có dịch vụ Internet mặc định.
- Lần chạy đầu hiển thị "Chưa cấu hình máy chủ sản phẩm" và yêu cầu cấu hình thủ
  công/dev.
- Không được mô tả là đã kết nối dịch vụ công cộng.

Đây là trạng thái đúng cho đến khi mục 3 hoàn tất.

## 8. Xác minh bản cài không chứa bí mật

Sau khi `scripts/build-release.ps1` chạy xong, kiểm tra thư mục phát hành:

```powershell
$dir = 'artifacts/release/3TView-1.0.0-preview.1'
Get-Content "$dir/release-manifest.json" -Raw | ConvertFrom-Json |
  Select-Object signed, publicServiceConfigured, endpointEnvironment, sourceDirty

# Không có tên tệp bí mật trong payload
Get-ChildItem "$dir/portable" -Recurse -File |
  Where-Object { $_.Name -match '\.(pfx|p12|pem|key|snk)$' -or
                 $_.Name -match '^(server\.json|secrets?\.json|\.env.*)$' }

# Không có dấu hiệu private key / TURN secret trong tệp văn bản
Get-ChildItem "$dir/portable" -Recurse -File |
  Where-Object { $_.Length -lt 1MB -and $_.Extension -match '^\.(json|txt|config|xml|md|ini)$' } |
  Select-String -Pattern '-----BEGIN [A-Z ]*PRIVATE KEY-----','"turnSecret"\s*:','"signingPrivateKey"\s*:'
```

Kỳ vọng: không có kết quả. `scripts/build-release.ps1` đã tự chặn các mẫu này
trước khi đóng gói; lệnh trên là kiểm tra độc lập trên payload đã publish.

Kiểm tra trust anchor nhúng:

```powershell
Get-Content desktop/ThreeTView.Desktop/embedded-endpoint.json -Raw | ConvertFrom-Json |
  Select-Object environment, url, @{n='pins';e={@($_.pins).Count}},
                @{n='publicKeyBytes';e={[Convert]::FromBase64String($_.signingPublicKey).Length}}
```

- Bản Preview chưa có hạ tầng: `url` rỗng, `pins=0`, không có public key.
- Bản đã gắn endpoint thật: `url` đúng domain, `pins` 1–4, `publicKeyBytes=91`.

`3TView-Setup.exe` được biên dịch từ đúng thư mục `portable` ở trên
(`installer/3TView.iss` chỉ có một mục `[Files]` trỏ `{#StageDir}\*`). Vì
vậy kiểm tra payload là kiểm tra nội dung bản cài. Không cần và không nên mở
private key để đối chiếu.

Đối chiếu hash:

```powershell
Get-Content "$dir/SHA256SUMS.txt"
Get-FileHash "$dir/3TView-Setup.exe" -Algorithm SHA256
```

## 9. Xác nhận ứng dụng tự tìm dịch vụ

Khi `embedded-endpoint.json` đã có cấu hình thật, `EndpointResolver` thực hiện:

1. `service-profile.json` thủ công (nếu có) — chỉ dev/cấu hình tay.
2. Cache endpoint đã xác minh còn hạn 24 giờ.
3. Tải `https://<domain>/desktop/endpoint` bằng TLS công cộng tiêu chuẩn (chuỗi hệ
   thống + hostname + thu hồi), xác minh chữ ký bằng public key nhúng.
4. Cache cũ đã xác minh nếu mạng lỗi.
5. Pin nhúng ban đầu làm phương án cuối.

Vì vậy người dùng thường không nhập URL, pin, IP hay TURN. UI chỉ hỏi cấu hình
khi không có profile nào phân giải được.

Bằng chứng cục bộ đã có trong `desktop/ThreeTView.Desktop.Tests/EndpointResolverTests.cs`:
tải và xác minh tài liệu, cache, từ chối tài liệu bị sửa/khóa lạ, từ chối tài
liệu hết hạn, chặn staging lẫn production, bỏ cache giả. Đây là test đơn vị với
fixture; **không phải** bằng chứng endpoint công cộng hoạt động.

Xác nhận thật chỉ sau khi cài bản Preview trên máy Windows sạch, ngoài mạng build:
lần chạy đầu không hỏi URL/pin, kết nối được `/ws`, và log cho thấy nguồn
`signed-fetched` hoặc `signed-cache`.

## 10. Gia hạn certificate và xoay pin

Thứ tự bắt buộc:

1. Lấy pin của certificate kế tiếp (hoặc pin certificate hiện tại nếu CA dùng cùng
   khóa trong thời gian đầu).
2. Thêm pin mới vào payload, giữ pin cũ, tăng `serial`.
3. Ký, xác minh, triển khai `/desktop/endpoint` mới.
4. Chờ tối thiểu 48 giờ để máy khách làm mới cache.
5. Gia hạn/đổi certificate và reload Nginx.
6. Sau khi hết thời gian chuyển tiếp, phát hành payload chỉ còn pin mới.

Không bao giờ để certificate đổi trước khi endpoint mới được phân phối; máy khách
đã cài sẽ từ chối pin lạ.

Xoay khóa ký endpoint:

1. Tạo khóa mới ngoại tuyến, giữ khóa cũ để xác minh tài liệu cũ.
2. Ký tài liệu bằng khóa mới.
3. Gắn public key mới vào bản cài mới và phát hành.
4. Chỉ sau khi người dùng cập nhật, mới ngừng ký bằng khóa cũ.

Bản cài cũ không thể xác minh tài liệu ký bằng khóa mới; đây là giới hạn đã biết.

## 11. Bằng chứng cần lưu

| Mục | Bằng chứng |
| --- | --- |
| Khóa | Đường dẫn, mode tệp, SHA256 public key; không lưu private key |
| Payload | `payload.json`, `signed-endpoint.json`, serial, thời hạn |
| Xác minh | Output `--verify-endpoint` trả 0 |
| Triển khai | Quyền/tên tệp trên VPS; output `/desktop/endpoint` |
| Preflight | Output đầy đủ, không `FAIL`, thời điểm UTC |
| Bản cài | `release-manifest.json`, `SHA256SUMS.txt`, kết quả quét bí mật |
| Tự động phân giải | Ảnh/log lần chạy đầu trên máy sạch, nguồn phân giải |
| Gia hạn | Ngày hết hạn, pin kế tiếp, lịch sử serial |

Không đánh PASS cho mục chưa chạy. Không đưa private key, TURN secret hay mật khẩu
vào bằng chứng.

## 12. Checklist ngắn

- [ ] DNS/TLS thật đã hoạt động; pin đã lấy đúng.
- [ ] Khóa ký được tạo và lưu ngoại tuyến an toàn.
- [ ] Payload đúng host, environment, pin, hạn, serial.
- [ ] `--verify-endpoint` trả 0.
- [ ] Tài liệu đã triển khai; preflight không `FAIL`.
- [ ] `prepare-release-endpoint.ps1` đã ghi trust anchor từ public key.
- [ ] Test desktop/server pass; installer được build lại.
- [ ] Manifest `publicServiceConfigured=true`, `endpointEnvironment=production`.
- [ ] Quét payload không thấy private key/TURN secret/server credential.
- [ ] Máy Windows sạch tự kết nối mà không nhập URL/pin.

Nếu bất kỳ mục nào chưa đạt, giữ bản Preview ở trạng thái
`publicServiceConfigured=false` và không tuyên bố dịch vụ công cộng đã sẵn sàng.
