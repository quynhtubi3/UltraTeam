# Tường lửa Windows cho 3TView

## Kết luận ngắn

- 3TView **không tự tạo quy tắc tường lửa** khi cài đặt hoặc khi chạy.
- Kịch bản thông thường (viewer gọi ra ngoài, host nhận qua kết nối đã có trạng thái)
  chỉ cần **outbound**: TCP 443 cho WSS, UDP ra STUN/TURN và UDP DTLS-SRTP tới peer.
  Windows Firewall mặc định cho phép outbound và giữ trạng thái UDP để phản hồi quay về.
- **Không cần mở cổng** để dùng TURN relay: client luôn khởi tạo kết nối ra TURN.
- Kết nối P2P trực tiếp trong LAN có thể được hưởng lợi từ một quy tắc **inbound hẹp**
  dành riêng cho tiến trình engine, chỉ profile **Private** và chỉ **LocalSubnet**.
  Đây là tùy chọn do người dùng chủ động bật, không phải yêu cầu bắt buộc.
- Không có quy tắc nào cho profile Public, không mở dải cổng rộng, không tắt firewall,
  không dùng `netsh` để hạ cấp bảo mật.

## Tiến trình và giao thức cần biết

| Thành phần | Tiến trình | Giao thức |
|---|---|---|
| Signaling | `3TView.exe` (WPF) | Outbound TCP 443/WSS |
| ICE/STUN/TURN | `engine\3TView.Network.exe` | Outbound UDP; backend libjuice hiện chỉ hỗ trợ TURN UDP |
| Phương tiện | `engine\3TView.Network.exe` | UDP DTLS-SRTP tới peer hoặc TURN relay |

Đường dẫn mặc định của bản cài per-user:

```
%LOCALAPPDATA%\Programs\3TView\engine\3TView.Network.exe
```

Engine dùng cổng UDP tạm thời (ephemeral). 3TView không mở một dải cổng cố định
trong cấu hình sản phẩm, nên quy tắc tùy chọn bên dưới giới hạn theo **chương trình**,
**profile** và **phạm vi địa chỉ**, không theo cổng.

## Kịch bản

| Kịch bản | Cần inbound rule? | Ghi chú |
|---|---|---|
| Viewer ở sau NAT gọi host qua Internet | Không | WSS + ICE outbound; relay qua TURN nếu NAT đối xứng |
| Host ở sau NAT, viewer kết nối P2P | Thường không | Windows giữ trạng thái UDP; nếu thất bại, phiên chuyển sang TURN |
| Hai máy trong cùng LAN | Không bắt buộc | Có thể bật quy tắc hẹp để P2P ổn định hơn |
| Mạng doanh nghiệp/GPO quản lý | Không tự ý | Quản trị viên quyết định; không vượt GPO |
| Chỉ dùng TURN relay | Không | Mọi lưu lượng do client khởi tạo ra ngoài |

Không có tuyên bố rằng mọi NAT đều đạt P2P. Khi P2P không thiết lập được, hệ thống
dùng TURN đã xác thực; nếu TURN cũng không có, phiên không kết nối.

## Bật quy tắc tùy chọn (cần quyền quản trị)

Chạy PowerShell **do chính người dùng mở bằng quyền quản trị**; script không tự nâng quyền:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\firewall-p2p.ps1 -Action Status
powershell -ExecutionPolicy Bypass -File scripts\firewall-p2p.ps1 -Action Enable
```

Script hiển thị chính xác quy tắc trước khi tạo và hỏi xác nhận. Quy tắc:

- Inbound, UDP, chương trình `engine\3TView.Network.exe`
- Profile: **Private** only
- RemoteAddress: **LocalSubnet**
- Không giới hạn cổng vì engine dùng cổng tạm thời; nếu sau này vận hành cố định
  dải cổng bằng cấu hình nâng cao, hãy thu hẹp thêm bằng `-LocalPort`.

Gỡ quy tắc:

```powershell
powershell -ExecutionPolicy Bypass -File scripts\firewall-p2p.ps1 -Action Disable
```

Bộ gỡ cài đặt không tự xóa quy tắc do người dùng tạo; hãy chạy `-Action Disable` trước
khi gỡ nếu không còn dùng.

## Điều không được làm

- Không thêm quy tắc cho profile Public theo mặc định.
- Không mở `Any` địa chỉ từ xa cho inbound UDP.
- Không tắt Windows Defender Firewall hoặc đặt `DefaultInboundAction=Allow`.
- Không tạo quy tắc tự động trong bộ cài, dịch vụ nền hoặc tác vụ hẹn giờ.
- Không hứa NAT traversal phổ quát hoặc P2P cho mọi mạng.
