# 3TView — Cloudflare TURN UDP cho signaling trên máy 166

Gói thử riêng, không cài lại IIS, .NET/ANCM, chứng chỉ hay firewall. Không mở cổng
UDP trên máy 166: đây là signaling gọi API Cloudflare qua HTTPS, không phải tự
vận hành TURN tại 166. Media dùng DTLS-SRTP qua relay Cloudflare, không qua IIS.

## Bí mật và phạm vi

- Nhập **Turn Token ID** và **API Token của TURN app** trực tiếp tại 166.
  Không dùng Global API Key của tài khoản, không gửi token vào chat.
- Token dài hạn chỉ ở `C:\3TView-IIS443\private\cloudflare-turn.token` có ACL
  hạn chế như thư mục private. JSON mới chỉ lưu đường dẫn tới file này.
- Không đóng kèm token/key/PFX/identity trong bộ cài A/B. Không chép private
  directory về A/B hoặc gửi nguyên private logs. Không coi chat là kho bí mật.
- Người dùng đã chọn giữ token hiện tại; gói không tự thu hồi hoặc đổi key.
- Cloudflare có lưu lượng tính phí vượt hạn mức đã đăng ký. Credential API có
  giới hạn 4 request đồng thời và 5 giây cho toàn bộ chờ/gọi/đọc response; không
  phải giới hạn ngân sách. Cần theo dõi usage/billing của tài khoản.

## Thực hiện trên máy chủ 166, từng bước

1. Đối chiếu SHA256 ZIP bằng giá trị công bố độc lập; giải nén vào C:\ để có
   `C:\3TView-TURN166\app\ThreeTView.Signaling.exe`. Không ghi đè thư mục có sẵn.
2. Trong PowerShell Administrator, xem kế hoạch:

```powershell
& 'C:\3TView-TURN166\Start-TURN166.ps1'
```

3. Đến thời điểm có thể ngắt các phiên 3TView hiện tại:

```powershell
& 'C:\3TView-TURN166\Start-TURN166.ps1' -Apply
```

Nhập START-TURN để đồng ý phạm vi; nhập Turn Token ID (32 hex) và API Token
(64 hex, nhập ẩn). Không chụp ảnh bước nhập bí mật. Script kiểm tra hash payload,
PID/executable/loopback, cấu hình bảo mật và private ACL trước khi tạo file mới.
Để nguyên hồ sơ/ID/state thiết bị, base config và executable cũ. Không cho phép
hai process cùng ghi state. Không tự xóa file hoặc ghi đè config khi thử lại.

Trước khi dừng backend cũ, script chạy --validate-config và --probe-cloudflare.
Probe gọi API thật, tạo credential ngắn hạn nhưng không cấp phiên hay truyền hình;
in kết quả an toàn, không in username/password/long-term key hay response body.
Nếu probe thất bại, backend cũ chưa bị dừng. Giữ file private, báo lỗi đã che,
không tự ghi đè token, xóa thư mục hoặc chạy lại bộ cài IIS.

Sau khi probe qua, script dừng đúng backend cổng loopback 18081 được ghi nhận
và chạy publication riêng. Bản cũ trên 8443, IIS/cert mapping và website khác
giữ nguyên. Thành công cần CLOUDFLARE_BACKEND_READY. Không cài dịch vụ/autostart.
Nếu execution policy chặn, dừng lại; không tự Bypass hoặc đổi policy.

4. Kiểm tra từ A:

```powershell
curl.exe --noproxy '*' --fail --show-error --connect-timeout 5 --max-time 15 'https://3tview.ezsoft.vn/ready'
```

Cần ready/persistent/iceMode=cloudflare-udp. Đây chỉ là readiness, không phải
TURN allocation hoặc video đã thành công. Trên 166, chạy lại inspector IIS cũ
đã sửa, cần CHANGED_FIELDS=0 trước khi thử phiên.

## Chính sách ICE và phiên thử thật

Mặc định publication chạy **P2P-first**: server gửi STUN
(`stun:stun.cloudflare.com:3478`) kèm TURN UDP; engine thử đường trực tiếp trước
và tự fallback sang relay Cloudflare khi NAT không cho phép. Đây là cấu hình tối
ưu cho độ trễ và hạn mức GB, nhưng kết nối trực tiếp để lộ IP công cộng giữa hai
máy — đặt lại `relayOnly=true` nếu cần ẩn IP.

Chỉ tạo publication cưỡng bức relay để kiểm định bằng `-RelayOnly`. Khi đó phải
dùng client cùng source (hoặc bản có hỗ trợ trường này) và xác minh candidate
pair thực tế chứa relay; không kết luận hai đầu đều relay-only nếu một đầu chạy
native cũ.

## Đổi policy trên publication đang chạy

Sao lưu `C:\3TView-IIS443\private\backend-cloudflare.json`, đặt
`cloudflareTurn.relayOnly` thành `false`, kiểm tra bằng
`ThreeTView.Signaling.exe --validate-config <config>`, rồi chạy:

```powershell
& 'C:\3TView-TURN166\Start-TURN166.ps1' -Restart
```

Gõ RESTART-TURN. Lệnh chỉ dừng/khởi động lại đúng backend loopback 18081 đã ghi
nhận (PID, executable, config hợp lệ), không đọc token, không đổi IIS/firewall.
Sau đó kiểm tra `/ready` vẫn `cloudflare-udp` và chạy một phiên thật để xác minh.

Host tự chấp thuận chỉ xem. Trước consent không có API credential issuance hay
capture. Server gửi credential riêng cho mỗi bên sau khi kiểm tra lại phiên,
peer hiện tại, thời hạn và nonce. Trong lúc chờ API, revocation/disconnect vẫn
được xử lý; kết quả HTTP muộn không được khôi phục phiên đã kết thúc.

Libjuice hiện chỉ hỗ trợ TURN UDP. Adapter chọn đúng hai endpoint Cloudflare UDP
3478/443, không biến turns/TCP thành UDP. Nếu API không cung cấp endpoint hỗ trợ,
phiên kết thúc rõ relay-unavailable, không tự bỏ bảo mật để fallback.

HTTP relative TTL có biên 15 giây để chừa độ trễ cấp credential. TURN credential
có thể còn hiệu lực ngắn sau khi quyền media hết hạn; quyền media và resume vẫn
giữ nguyên thời hạn gốc. Không tuyên bố Cloudflare tự bind credential với ID
3TView hoặc thu hồi allocation ngay lập tức khi Host ngắt. Media/data còn được
bảo vệ bằng fingerprint/session binding và consent của 3TView.

Thu log hai máy: phải có selected pair chứa relay, fingerprint authenticated,
H.264 desktop thật và presented frames tăng. Đo FPS, gap, RTT/loss/jitter,
bitrate, queue/CPU/RAM riêng; kiểm tra ngắt/revocation/reconnect. Chưa có benchmark
Internet mới và không được thay kết quả thật bằng API/mock hoặc local smoke.

## Khôi phục

```powershell
& 'C:\3TView-TURN166\Start-TURN166.ps1' -Apply -Stop
# Nhập STOP-TURN. Đưa signaling gốc không TURN trở lại:
& 'C:\3TView-Setup443\Run-IIS443.ps1'
```

Chỉ dừng đúng publication TURN, không xóa private state/token hoặc đổi IIS.
Nếu apply lỗi, kiểm tra PID/listener trước khi phục hồi. Bộ Run gốc khôi phục
backend.json gốc, không hứa khôi phục chế độ STUN-only của publication P2P.

## Tài liệu và cổng kiểm định còn mở

https://developers.cloudflare.com/realtime/turn/generate-credentials/
https://developers.cloudflare.com/realtime/turn/faq/
Giữ chuỗi/tên miền TLS công cộng, không pin-only, không bỏ revocation check.
Cloudflare issuance thật, allocation, relay qua hai máy, chất lượng/độ trễ, billing
guardrails, WinHTTP/WebIO handle retention, service/autostart và gia hạn pin/cert
vẫn cần kiểm định. Bộ này không phải bản thương mại hoàn chỉnh.
