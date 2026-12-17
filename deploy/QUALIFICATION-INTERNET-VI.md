# Kiểm định 3TView qua Internet thật

> Trạng thái: **CHƯA CHẠY / CHƯA XÁC MINH**. Tài liệu này là quy trình và tiêu
> chí bằng chứng, không phải báo cáo PASS. Chỉ được ghi PASS cho từng mục sau khi
> có bằng chứng từ hai máy ở hai mạng khác nhau và từ máy chủ thật.

## 1. Điều kiện tiên quyết

- VPS Ubuntu LTS đã hoàn tất `deploy/README.vi.md` mục 2–8.
- DNS A/AAAA đã trỏ đúng; quyết định IPv6 chỉ sau khi kiểm tra IPv6 thật.
- Certificate công cộng hợp lệ, chuỗi/hostname/revocation đạt; deploy hook
  reload Nginx đã cài.
- `preflight.sh` không còn `FAIL`; `turn-check.sh` trả 0.
- Endpoint đã ký và triển khai; bản desktop đã nhúng đúng trust anchor.
- Bản cài Windows lấy từ release manifest đã ghi (commit + SHA256), không dùng
  bản tự build không rõ nguồn.
- Hai máy Windows ở **hai mạng khác nhau** (ví dụ: nhà + 4G/5G), không cùng LAN,
  không dùng VPN làm phẳng mạng.
- Có cách chặn UDP trên một máy để buộc TURN (ghi rõ cách và khôi phục).
- Không dùng TLS không xác thực, không tắt pin, không dùng token dev, không
  chia sẻ mật khẩu/token thật vào log hay issue.

## 2. Gói bằng chứng

Tạo một thư mục riêng cho mỗi lần chạy, ví dụ
`artifacts/network/internet-<UTC>-<testId>/`, gồm:

- `inventory.json` do `run-internet.ps1` tạo (máy, OS, GPU, commit, SHA256 engine).
- Log/csv của **cả hai** máy (`host.log`, `viewer.log`, `*.csv`).
- Ảnh chụp màn hình hai phía ở trạng thái chờ, đang xem, sau khi ngắt.
- Kết quả `preflight.sh`, `turn-check.sh`, `journalctl -u 3tview-signaling`,
  `journalctl -u coturn` trong khoảng thời gian chạy.
- `curl` `/health`, `/ready`, `/desktop/endpoint` (không dán token/mật khẩu).
- Thời điểm UTC bắt đầu/kết thúc, người chạy, mạng của từng máy (không cần địa
  chỉ IP công khai đầy đủ; có thể che octet cuối).
- SHA256 của installer/portable và `release-manifest.json` đã dùng.
- Với I-17: CSV/tóm tắt của cổng tài nguyên cục bộ, CSV probe công cộng và chuỗi
  snapshot `Get-Process` trong 120 phút.

Không đưa mật khẩu tạm, token thiết bị, secret TURN hay private key vào gói bằng
chứng. Cấu hình client phải được bảo vệ bằng ACL như `run-internet.ps1` yêu cầu.

## 3. Ma trận kiểm định

Mỗi dòng phải được đánh dấu **PASS/FAIL/BLOCKED** kèm đường dẫn bằng chứng.

| ID | Kịch bản | Cách làm | Kỳ vọng | Trạng thái |
| --- | --- | --- | --- | --- |
| I-01 | Lần chạy đầu không nhập URL/pin | Cài bản release, mở app trên máy sạch | Tự tải endpoint, đăng ký; không hỏi WSS/pin | CHƯA CHẠY |
| I-02 | Đăng ký và presence | Hai máy đăng ký; tra ID chính xác | Host hiện online; không có tìm kiếm hàng loạt | CHƯA CHẠY |
| I-03 | Sai ID | Nhập ID không tồn tại | Từ chối, không lộ thiết bị có tồn tại | CHƯA CHẠY |
| I-04 | Sai mật khẩu | Nhập sai nhiều lần | Từ chối; sau hơn 5 lần sai bị khóa tạm 1 phút | CHƯA CHẠY |
| I-05 | Chấp thuận view-only | Host bấm chấp thuận không cấp điều khiển | Viewer xem được, chuột/phím không tác dụng | CHƯA CHẠY |
| I-06 | Chấp thuận view-control | Host cấp điều khiển | Chuột/phím hoạt động đúng ánh xạ letterbox | CHƯA CHẠY |
| I-07 | Từ chối / hết hạn chờ | Host từ chối; lần khác không thao tác quá `pendingSeconds` | Hai phía nhận trạng thái rõ ràng, không treo | CHƯA CHẠY |
| I-08 | P2P trực tiếp | Hai mạng khác nhau, không chặn UDP | Log ghi `ICE_SELECTED` không phải relay | CHƯA CHẠY |
| I-09 | TURN khi chặn UDP | Chặn UDP ra ngoài trên một máy, tạo phiên mới | UI hiện "qua TURN relay"; log `ICE_SELECTED local=relay` | CHƯA CHẠY |
| I-10 | Quay lại P2P | Gỡ chặn, tạo phiên mới | Phiên mới chọn P2P trực tiếp | CHƯA CHẠY |
| I-11 | Restart signaling giữa phiên | `systemctl restart 3tview-signaling` | Hai máy tự kết nối lại trong thời hạn; nếu quá hạn kết thúc rõ ràng | CHƯA CHẠY |
| I-12 | Đổi mật khẩu trên host | Tạo mật khẩu mới | Phiên cũ bị thu hồi; mật khẩu cũ bị từ chối | CHƯA CHẠY |
| I-13 | Hết hạn phiên | Chạy qua `sessionSeconds` | Phiên kết thúc; phải chấp thuận lại; không tự gia hạn | CHƯA CHẠY |
| I-14 | Credential TURN sai/hết hạn | Dùng cấu hình sai (secret/realm/URL) hoặc credential đã quá hạn phiên | Không thiết lập qua TURN; lỗi rõ ràng; không hạ cấp TLS | CHƯA CHẠY |
| I-15 | Endpoint rotation | Thêm pin mới + tăng serial, chờ cache 24h | Máy khách mới và cũ kết nối được qua thời điểm đổi cert | CHƯA CHẠY |
| I-16 | Mất mạng ngắn | Tắt/bật Wi-Fi một máy | Resume trong 20 giây hoặc kết thúc rõ ràng | CHƯA CHẠY |
| I-17 | Lưu giữ tài nguyên | Cổng cục bộ + soak công cộng (mục 3.1) | Event/handle trong giới hạn; không tăng khi nhàn rỗi; không rò rỉ WinHTTP | CHƯA CHẠY |
| I-18 | Relay trong phiên dài | Chặn UDP, chạy phiên relay qua mốc 600 giây (tới gần `sessionSeconds` = 3600) | `ICE_SELECTED local=relay` vẫn giữ; không mất hình ở mốc 10/20/30 phút; phiên kết thúc đúng hạn | CHƯA CHẠY |

### 3.1 Bằng chứng cho I-17

I-17 có hai phần; cả hai phải có bằng chứng mới được PASS.

**Phần A — cổng phát hành cục bộ (bắt buộc trước khi soak):**

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/signaling-retention.ps1 `
  -Cycles 15 -OutputDirectory artifacts/network/internet-<UTC>-<id>/retention-local
```

Điều kiện đạt (script tự ném lỗi nếu vi phạm):

- WinHTTP mở = đóng, 0 lỗi đóng, kể cả sau 30 giây nhàn rỗi.
- Event/chu kỳ ≤ 1.5; handle/chu kỳ ≤ 2.0.
- Event không tăng thêm sau 30 giây nhàn rỗi.

Phần A dùng máy chủ TLS cục bộ và CA thử nghiệm; nó **không** chứng minh dịch vụ
công cộng ổn định.

**Phần B — soak qua dịch vụ công cộng:**

Dùng một thiết bị kiểm định riêng, không dùng thiết bị người dùng thật. Cấu hình
bảo vệ có cùng trường như `scripts/run-internet.ps1` yêu cầu (`url`,
`certificateSha256`, `deviceId`, `token`, `role`, `hostId`, `iceServers`). Chạy
probe tái đăng ký WSS trên máy ngoài datacenter:

```powershell
build/network/bin/Release/3TView.ResourceProbe.exe signaling 15 `
  artifacts/network/internet-<UTC>-<id>/retention-public.csv `
  C:\secure\retention-probe.json
```

Đồng thời mở app thật trên hai máy và ghi snapshot mỗi phút trong 120 phút:

```powershell
Get-Process 3TView,ThreeTView.Network -ErrorAction SilentlyContinue |
  Select-Object ProcessName,Id,HandleCount,PrivateMemorySize64,StartTime
```

Điều kiện đạt:

- 15 chu kỳ probe công cộng có Event/handle trong cùng giới hạn như phần A và
  không tăng khi nhàn rỗi 30 giây.
- Trong 120 phút, handle và private bytes không tăng đơn điệu không giới hạn;
  nếu có xu hướng tăng, ghi rõ độ dốc và dừng phát hành để điều tra.
- Không có phiên bị treo hoặc rò rỉ kết nối sau khi đóng app.

Nếu chưa có token thiết bị kiểm định riêng, ghi **BLOCKED**, không thay bằng token
người dùng thật và không suy đoán từ phần A.

Giới hạn đã biết: 15 chu kỳ và 120 phút **không** chứng minh ổn định vô hạn. Báo
cáo phát hành phải giữ câu "chưa chứng minh ổn định phiên không giới hạn".

## 4. Lệnh chạy và thu bằng chứng

Chạy kiểm tra tĩnh trước (không chứng minh Internet):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/test-internet-config.ps1 `
  -OutputDirectory artifacts/network/internet-config-<UTC>
```

Chạy từng phía với cấu hình bảo vệ riêng (không dùng chung token giữa hai máy):

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-internet.ps1 `
  -Role Host -Config C:\secure\host.json -ExpectedServerPin <PIN> `
  -Seconds 120 -OutputDirectory artifacts/network/internet-<UTC>-<id>\host
powershell -NoProfile -ExecutionPolicy Bypass -File scripts/run-internet.ps1 `
  -Role Viewer -Config C:\secure\viewer.json -ExpectedServerPin <PIN> `
  -Seconds 120 -OutputDirectory artifacts/network/internet-<UTC>-<id>\viewer
```

Với nhánh TURN, chạy lại với `-RequireRelay` và `relayOnly=true` sau khi đã chặn
UDP. Không dùng `-RequireRelay` cho lần P2P.

Trên VPS, lưu kết quả:

```bash
sudo NOVA_ENDPOINT_PUBLIC_KEY=/etc/3tview-signaling/endpoint-key.pem.pub \
  /usr/local/lib/nova/preflight.sh signal.example.com | tee preflight.txt
sudo /usr/local/lib/nova/turn-check.sh | tee turn-check.txt
journalctl -u 3tview-signaling --since '<UTC start>' --until '<UTC end>' > signaling.log
journalctl -u coturn --since '<UTC start>' --until '<UTC end>' > coturn.log
```

## 5. Tiêu chí PASS

Một mục chỉ PASS khi:

1. Có bằng chứng từ **cả hai** máy và từ máy chủ, khớp thời gian UTC.
2. Log không chứa token/mật khẩu/secret; nếu có thì hủy bằng chứng và cấp lại.
3. Kết quả lặp lại được ít nhất hai lần cho các mục quan trọng (I-01, I-05, I-08,
   I-09, I-11, I-12, I-17).
4. Không có lỗi TLS/pin bị bỏ qua, không có cảnh báo "không xác thực" trong log.
5. Với TURN: có `ICE_SELECTED local=relay` và lưu lượng thực qua relay, không chỉ
   cấu hình có mặt.
6. Với P2P: có `ICE_SELECTED` không phải relay, không suy đoán từ độ trễ.
7. Với I-17: cả phần A và phần B đạt; nếu thiếu token kiểm định riêng hoặc chưa
   soak đủ 120 phút, ghi BLOCKED, không ghi PASS một phần.
8. Với I-18: phiên relay phải vượt mốc 600 giây mà không mất hình và vẫn ghi
   `ICE_SELECTED local=relay` sau mốc đó; nếu media dừng quanh 10 phút, ghi FAIL
   và kiểm tra `credentialSeconds` ≥ `sessionSeconds` cùng log coturn.

Nếu thiếu bất kỳ điều kiện nào, ghi **BLOCKED** hoặc **CHƯA XÁC MINH**, không ghi
PASS một phần.

## 6. Ký xác nhận

| Vai trò | Tên | Ngày (UTC) | Kết luận |
| --- | --- | --- | --- |
| Người chạy host | | | CHƯA XÁC MINH |
| Người chạy viewer | | | CHƯA XÁC MINH |
| Người vận hành VPS | | | CHƯA XÁC MINH |

Chỉ sau khi bảng này được điền và gói bằng chứng được lưu mới được cập nhật
trạng thái Internet/TURN trong báo cáo phát hành.
