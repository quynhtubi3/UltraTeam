# Bảo mật, chi phí và năng lực VPS/TURN — Phase 4B.2

> Trạng thái: **ĐÁNH GIÁ CỤC BỘ / CHƯA ĐO TRÊN HẠ TẦNG THẬT**. Các con số năng
> lực dưới đây dựa trên giới hạn trong mã và giả định được ghi rõ, không phải kết
> quả benchmark Internet. Không có VPS, DNS, certificate hay TURN nào được tạo.

## 1. Bề mặt dịch vụ công cộng

| Đường dẫn | Xác thực | Giới hạn chính |
| --- | --- | --- |
| `GET /health` | Không | Không lộ trạng thái nhạy cảm |
| `GET /ready` | Không | Trả 503 khi chưa sẵn sàng; có `persistence`/`peers` |
| `GET /desktop/endpoint` | Không | Tài liệu công khai đã ký, tối đa 16 KiB |
| `POST /desktop/challenge` | Chứng minh P-256 | 12 request/phút/IP; 512 challenge chờ |
| `POST /desktop/register` | Chứng minh P-256 | 12 request/phút/IP; tối đa 1024 thiết bị |
| `POST /desktop/presence` | Token thiết bị | 30 request/phút/IP; chỉ tra đúng ID |
| `GET /ws` | Token sau WSS | 5 giây để đăng ký; 80 message/giây/peer |

- Kestrel chỉ nghe `127.0.0.1:8081` khi `behindProxy=true`; chỉ tin
  `X-Forwarded-*` từ `trustedProxies` khai báo. Nginx công khai 80/443.
- Rate limit toàn cục 120 request/phút/IP; body tối đa 64 KiB; không có cookie,
  redirect hay token trong header trước khi WSS được xác thực.
- `AllowLegacyCredentials=false` bắt buộc khi bật desktop enrollment; token dev
  không thể xác thực thiết bị sản phẩm.
- Không có endpoint tìm kiếm thiết bị, không có chat/file transfer, không có API
  quản trị công khai.

### Rủi ro còn lại

1. **Enrollment không cần lời mời.** Bất kỳ ai cũng có thể tạo thiết bị mới cho
   tới khi đầy 1024 slot. Rate limit 12/phút/IP chỉ chặn một IP; tấn công phân
   tán có thể làm đầy directory. Chưa có CAPTCHA, allowlist hay xác thực người
   dùng. Giảm thiểu vận hành: theo dõi số thiết bị, đặt giới hạn ở Nginx/WAF, có
   quy trình xóa thiết bị hết hạn; không mở rộng 1024 khi chưa có kiểm soát.
2. **Rate limit tầng ứng dụng, không phải tầng biên.** Kestrel giới hạn theo
   client IP nhận từ proxy tin cậy. Template Nginx có thêm lớp biên
   `deploy/nginx/nova-limits.conf.example` (`limit_req` 6 r/s `/ws`, 10 r/s
   `/desktop/`; `limit_conn` 32/IP) nhưng đây là ngưỡng **khởi đầu chưa đo**;
   thiết bị sau cùng một IP công cộng chia sẻ bucket. Phải đo tải và chỉnh theo
   thực tế trước khi mở rộng.
3. **Một tiến trình signaling.** Session nằm trong bộ nhớ; không có backplane.
   Khởi động lại làm mất phiên (có cơ chế resume trong thời hạn). Không thể chạy
   nhiều instance signaling song song phía sau load balancer.
4. **WSS chưa xác thực vẫn chiếm socket 5 giây.** Kết hợp rate limit 120/phút/IP;
   cần theo dõi số kết nối và thêm giới hạn biên nếu bị lạm dụng.

## 2. TURN: xác thực, hết hạn, lạm dụng

- coturn dùng REST HMAC-SHA1 (`use-auth-secret`), không có `user=` tĩnh.
- Username dạng `<unix-expiry>:<identity>`; password HMAC-SHA1 trên secret.
- Credential có hạn **bằng hạn phiên đã được chấp thuận** (tối đa 3600 giây) và
  không bao giờ dài hơn phiên. `credentialSeconds` phải ≥ `sessionSeconds`;
  signaling từ chối khởi động nếu cấu hình vi phạm. Lý do: libjuice dùng
  credential lúc tạo allocation và chỉ làm mới allocation bằng chính credential
  đó — credential 600 giây trong phiên 3600 giây sẽ làm relay chết giữa phiên dù
  phiên vẫn hợp lệ.
- Làm mới allocation của TURN nằm trong credential còn hạn của phiên; khi phiên
  được resume, signaling cấp lại credential cùng hạn phiên cho lần ICE kết nối
  lại. Không cấp credential vĩnh viễn và không cấp ngoài phiên.
- Chỉ UDP: `no-tls`, `no-dtls`, `no-tcp`, `no-tcp-relay`; chỉ
  `turn:...?transport=udp`. Không hạ cấp TLS.
- Hạn mức: `total-quota=100`, `user-quota=4`, `max-bps=8000000` (8 Mbps mỗi
  allocation), `bps-capacity=0` (không đặt trần băng thông toàn cục).
- `denied-peer-ip` chặn dải private/loopback/link-local/metadata; không multicast.
- Secret tối thiểu 32 byte; template dùng placeholder, không có secret thật.

### Rủi ro còn lại

1. **Static secret dài hạn.** Xoay secret phải sửa đồng thời `server.json` và
   `/etc/turnserver.conf`, rồi restart cả hai. Không có cơ chế hai secret song
   song trong cấu hình hiện tại; cần cửa sổ bảo trì ngắn.
2. **Backup chứa secret.** Archive backup gồm `/etc/nova-signaling` (TURN secret,
   endpoint, public key) và state thiết bị. Script đặt mode 600 và hỗ trợ mã hóa
   bằng khóa công khai age/gpg (`/etc/nova-signaling/backup-recipient`); VPS chỉ
   mã hóa, khóa riêng giữ ngoại tuyến. Nếu chưa cấu hình recipient, script vẫn
   ghi plaintext kèm cảnh báo — trạng thái đó chỉ chấp nhận tạm và phải được theo
   dõi trong checklist go-live.
3. **Không có trần băng thông toàn cục.** `bps-capacity=0` nghĩa là coturn không
   tự giới hạn tổng; 100 allocation × 8 Mbps là trần lý thuyết rất lớn. Trần
   thực tế phải đặt ở port VPS hoặc hạ `max-bps`/`total-quota`.
4. **Credential bị lộ trong thời hạn còn lại của phiên** (tối đa 3600 giây) có
   thể dùng để relay tới peer đã được phép; `denied-peer-ip` và quota giảm thiểu
   nhưng không loại bỏ. Credential không thể thu hồi trước hạn: kết thúc phiên chỉ
   ngắt signaling, allocation coturn tự hết hạn theo thời gian còn lại.

## 3. Năng lực TURN và băng thông

### 3.1 Giới hạn cứng

- Dải relay `49160–49259` = **100 cổng UDP**.
- Mỗi phía dùng TURN cần một allocation. Trường hợp xấu nhất cả hai phía đều
  relay: **2 allocation/phiên** → **tối đa 50 phiên relay đồng thời**.
- Signaling giới hạn **128 phiên đồng thời** trong một tiến trình.
- Vì vậy TURN là nút thắt nếu tỷ lệ relay cao; không thể đạt 128 phiên relay
  đồng thời với cấu hình hiện tại.

### 3.2 Giả định băng thông

- Bitrate mục tiêu tối đa 6 Mbps; thực tế phụ thuộc nội dung và mạng.
- Giả định trung bình cho desktop văn phòng: **1.5 Mbps** (thấp), **3 Mbps**
  (dự kiến), **6 Mbps** (cao).
- Một phiên relay chỉ tính lưu lượng host → viewer qua relay; input/viewer → host
  không đáng kể.
- Quy đổi: `1 Mbps × 1 giờ = 0.45 GB`.
- Công thức egress tháng:
  `GB/tháng ≈ S × R × 0.45 × H × 30`
  trong đó `S` = phiên relay đồng thời, `R` = Mbps trung bình, `H` = giờ/ngày.

| Phiên relay đồng thời | 1.5 Mbps, 2h/ngày | 3 Mbps, 2h/ngày | 3 Mbps, 4h/ngày | 6 Mbps, 4h/ngày |
| ---: | ---: | ---: | ---: | ---: |
| 10 | 0.41 TB/tháng | 0.81 TB/tháng | 1.62 TB/tháng | 3.24 TB/tháng |
| 20 | 0.81 TB/tháng | 1.62 TB/tháng | 3.24 TB/tháng | 6.48 TB/tháng |
| 30 | 1.22 TB/tháng | 2.43 TB/tháng | 4.86 TB/tháng | 9.72 TB/tháng |
| 50 | 2.03 TB/tháng | 4.05 TB/tháng | 8.10 TB/tháng | 16.20 TB/tháng |

Nếu chạy 24/7, nhân thêm 12 so với cột 2h/ngày. Đây là **ước tính**, chưa đo.

### 3.3 Khuyến nghị cho lần triển khai đầu

- VPS tối thiểu: **2 vCPU, 4 GB RAM, 40 GB SSD, IPv4 công cộng, port 1 Gbps**.
  Mức 2 GB trong tài liệu là tối thiểu kỹ thuật, không phải khuyến nghị dung lượng.
- Đặt trần mềm ban đầu: **30 phiên relay đồng thời** (60 allocation) và theo dõi
  CPU/RAM/băng thông; chỉ tăng sau khi đo.
- Egress dự kiến: 2–5 TB/tháng nếu 20–30 phiên relay, 3 Mbps, 2–4 giờ/ngày.
  Chọn gói có egress ít nhất 5 TB hoặc cảnh báo vượt.
- Khi vượt ~50 phiên relay: thêm TURN server/IP riêng; không tăng quá 100 cổng
  trên cùng một IP. Signaling vẫn là một instance cho tới khi có thiết kế scale-out.

### 3.4 Chi phí gần đúng (chỉ để lập kế hoạch)

Giả định nhà cung cấp VPS phổ thông, chưa gồm thuế:

| Hạng mục | Giả định | Chi phí gần đúng |
| --- | --- | --- |
| VPS 2 vCPU/4 GB | Trả theo tháng | 10–40 USD/tháng |
| IPv4 công cộng | 1 địa chỉ | 0–5 USD/tháng |
| Egress 5 TB | 0.01–0.09 USD/GB vượt/hoặc trong gói | 0–450 USD/tháng |
| Lưu trữ backup | Vài trăm MB, mã hóa | 0–5 USD/tháng |
| Chứng chỉ | Let's Encrypt | 0 USD |
| Tên miền | 1 năm | 10–20 USD/năm |

Chi phí thực tế phụ thuộc nhà cung cấp, vị trí, cam kết và mức egress. **Không
mua hạ tầng** cho tới khi người vận hành phê duyệt.

## 4. Dữ liệu, sao lưu, khôi phục

- State signaling: `/var/lib/nova-signaling/desktop-devices.json`, tối đa 4 MiB,
  tối đa 1024 thiết bị. Token thiết bị lưu dạng SHA-256; mật khẩu tạm PBKDF2
  (100.000 vòng, salt 16 byte), không lưu plaintext.
- Thiết bị hết hạn sau 30 phút kể từ kích hoạt; mật khẩu tạm mặc định 600 giây;
  xác thực sai 5 lần/phút bị khóa đến hết phút.
- Không lưu nội dung màn hình, âm thanh, clipboard hay file.
- Backup root-only, mode 600, giữ 14 bản, có SHA256; restore kiểm tra checksum
  trên ciphertext, giải mã vào thư mục tạm 0700, chặn path traversal, tự backup
  trước khi ghi đè.
- **Mã hóa backup bằng khóa công khai** (age hoặc gpg): VPS chỉ có recipient,
  không có khóa riêng; archive tên `.tar.gz.age`/`.tar.gz.gpg`. Hỗ trợ này có
  self-test ngoại tuyến `scripts/test-backup-crypto.sh` (round-trip, từ chối
  recipient sai, phát hiện ciphertext bị sửa). Chưa cấu hình recipient thì
  plaintext kèm cảnh báo — không dùng cho triển khai thật.
- Log journald được giới hạn bởi `deploy/journald/99-nova-signaling.conf`; cần
  kiểm tra không có token/mật khẩu trong log trước khi lưu bằng chứng.

## 5. TLS, certificate và khóa ký endpoint

- TLS công khai do Nginx kết thúc; certbot webroot + deploy hook reload Nginx.
- preflight kiểm tra chuỗi, hostname, hạn certificate, pin hiện tại nằm trong
  endpoint, chữ ký endpoint, WSS `101`.
- Gia hạn pin: thêm pin mới + tăng `serial` → ký/triển khai → chờ ít nhất 48 giờ
  → mới đổi certificate. Tối đa 4 pin.
- Endpoint hết hạn bị từ chối; tối đa 400 ngày; `serial` phải tăng.
- Khi `-Apply -Force` đổi trust anchor, `prepare-release-endpoint.ps1` bắt buộc
  tài liệu mới còn ít nhất một pin của trust anchor hiện tại; nếu không, máy khách
  đã cài chỉ còn pin nhúng cũ sẽ mất kết nối.
- Máy khách **không** so sánh `serial` giữa các lần tải; `serial` chỉ ràng buộc
  quy trình của người vận hành. Tài liệu cũ còn hạn nhưng bị phục vụ lại vẫn qua
  được xác minh chữ ký (không có chống rollback cục bộ). Chấp nhận vì không có
  khóa ký thì không tạo được tài liệu mới; cân nhắc lưu `serial` trong cache ở
  phiên bản sau.
- **Xoay khóa ký endpoint** cần bản cài mới. Bản cũ không xác minh được tài liệu
  ký bằng khóa mới; không có đồng thời hai khóa trong một build. Kế hoạch phải
  chấp nhận cửa sổ người dùng cập nhật hoặc thêm hỗ trợ đa khóa trong tương lai.
- Private key ký endpoint chỉ ngoại tuyến; không có trong repo, VPS hay installer.

## 6. Tiêu thụ tài nguyên và giới hạn đã biết

Đo cục bộ trước đó (xem `artifacts/phase4a-retention-report.md`):

- WinHTTP mở = đóng, 0 lỗi đóng; idle 128 → 128 handle.
- Event tăng khoảng 1,14/chu kỳ; handle tăng khoảng 1,29/chu kỳ.
- Cổng phát hành: Event/chu kỳ ≤ 1,5; handle/chu kỳ ≤ 2,0; không tăng sau 30
  giây nhàn rỗi.
- Mỗi lần kết nối lại để lại một Event không tên do `webio.dll`; đây là hành vi
  phía Windows, không phải handle do mã NovaRemote mở.

Giới hạn cần nêu trong báo cáo phát hành:

1. Cổng 15 chu kỳ **không** chứng minh ổn định phiên không giới hạn.
2. Chưa có phép đo nhiều giờ trên dịch vụ công cộng; I-17 yêu cầu soak 120 phút
   và probe công cộng trước khi PASS.
3. Nếu Event/handle tăng vượt ngưỡng hoặc tăng khi nhàn rỗi, dừng phát hành.

## 7. Danh sách kiểm tra bảo mật trước go-live

- [ ] `allowLegacyCredentials=false`, `enableDesktopEnrollment=true`.
- [ ] Kestrel loopback + `trustedProxies` chỉ `127.0.0.1`.
- [ ] Chỉ mở SSH_PORT/tcp, 80/tcp, 443/tcp, 3478/udp, 49160–49259/udp.
- [ ] Không mở 8081, không mở TURN TCP/TLS.
- [ ] Rate limit ứng dụng hoạt động; cài `nova-limits.conf` ở Nginx và chỉnh theo tải đo được.
- [ ] TURN secret 64 hex; `credentialSeconds` ≥ `sessionSeconds` (mẫu: 3600); quota/denied-peer đúng.
- [ ] Backup mã hóa age/gpg, có người giữ khóa riêng ngoại tuyến; thử restore trên staging.
- [ ] `preflight.sh` không FAIL; `turn-check.sh` trả 0; `certbot renew --dry-run` đạt.
- [ ] Endpoint production đã ký, pin khớp, hạn > 14 ngày.
- [ ] Log không chứa token/mật khẩu/secret.
- [ ] Có người theo dõi dung lượng, egress và số thiết bị.
- [ ] Không tuyên bố PASS cho bất kỳ mục chưa đo.

## 8. Kết luận

Kiến trúc hiện tại phù hợp cho một dịch vụ thử nghiệm có kiểm soát với **một VPS**
và **tối đa khoảng 30 phiên relay đồng thời** theo khuyến nghị ban đầu. Nút thắt
là 100 cổng TURN và băng thông egress, không phải signaling. Trước khi mở rộng
quy mô cần: đo tải thật, chỉnh giới hạn biên theo số đo, cấu hình recipient mã
hóa backup, xử lý xoay secret TURN/khóa ký, và chứng minh ổn định tài nguyên dài
hơn 15 chu kỳ.
