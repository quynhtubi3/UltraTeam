# 3TView — thử Internet P2P bằng STUN, chưa có TURN

Gói riêng cho máy chủ 123.30.158.166 đang chạy IIS proxy 3tview.ezsoft.vn.
Không chạy lại bộ cài IIS443. Không cần cài Docker/Hyper-V hay khởi động lại.

## Phạm vi

Backend cũ không chấp nhận ICE chỉ có STUN. Bản này bổ sung cấu hình STUN-only,
giữ nguyên token, TLS, approval, session expiry, revocation và fingerprint binding.
Không sửa Video Engine hoặc client IPC. Native client đang dùng đã hỗ trợ danh
sách ICE nhận qua thông điệp approved; không cần chép server credential sang client.

Dùng `stun:stun.cloudflare.com:3478` do Cloudflare công bố là public STUN:
https://developers.cloudflare.com/realtime/turn/faq/
https://developers.cloudflare.com/realtime/turn/
Địa chỉ IP/cổng nguồn của client được STUN nhìn thấy. STUN không nhận video hay
mật khẩu 3TView. Đây là phụ thuộc bên ngoài, không phải TURN miễn phí đi kèm.

Một số NAT hoặc mạng chặn UDP vẫn có thể không kết nối. Không hứa chạy mọi mạng.
Không bật relayOnly vì chưa có TURN. Không tự mở cổng router, UPnP hoặc firewall.

## Triển khai từng bước trên máy chủ

1. Đối chiếu SHA256 của ZIP với giá trị được cung cấp độc lập. Giải nén vào C:\
   để có `C:\3TView-P2P166\app\ThreeTView.Signaling.exe`. Nếu thư mục đã tồn tại,
   dừng lại, không ghi đè. ZIP không chứa PFX, password hay file cấu hình máy chủ.
2. PowerShell Administrator, xem kế hoạch trước:

```powershell
& 'C:\3TView-P2P166\Start-P2P166.ps1'
```

3. Sau khi đọc kế hoạch và chọn thời điểm không có phiên 3TView cần giữ:

```powershell
& 'C:\3TView-P2P166\Start-P2P166.ps1' -Apply
```

Nhập `START-P2P` khi được hỏi. Script xác minh hash payload, ACL private, cấu hình
loopback/proxy/state và PID/đường dẫn backend. Tạo mới `backend-p2p.json` trong
private hiện có; kiểm tra bằng CLI offline trước khi dừng tiến trình cũ. Chỉ dừng
backend đang sở hữu 127.0.0.1:18081; điều này ngắt phiên 3TView đang dùng backend đó.
Bản gốc 8443 và executable/config cũ vẫn giữ nguyên. Không sửa IIS binding,
certificate mapping, firewall, OS trust, web.config hay website cũ. Nếu site 3TView
đang dừng, chỉ khởi động site đó sau khi backend mới sẵn sàng.

Nếu execution policy chặn script: dừng và báo lỗi; không tự Bypass hay đổi policy.

4. Kiểm tra từ máy A, giữ xác minh TLS:

```powershell
curl.exe --noproxy '*' --fail --show-error --connect-timeout 5 --max-time 15 'https://3tview.ezsoft.vn/ready'
```

Phải có `status: ready`, `persistence: persistent`, `iceMode: stun-only`.
Chạy lại `C:\3TView-KiemTra-IIS443-fixed.ps1` trên server, cần CHANGED_FIELDS=0.
Không gửi private config, file PFX hoặc private logs nguyên bản.

## Thử hai máy khác mạng

Giữ profile WSS và leaf pin đã đối chiếu, TLS chain/hostname như trước. Mở 3TView
trên cả hai máy, một máy dùng mạng khác (ví dụ Wi-Fi điện thoại). Xác minh cả hai
trực tuyến; người điều khiển nhập ID/mật khẩu tạm thời qua kênh tin cậy; Host nhấn
chấp thuận CHỈ XEM. Không tự duyệt. Bắt đầu 720p, chỉ tăng 1080p sau khi có video.

Ghi log từ cả hai máy, mã build, thời gian UTC và phần cứng. Cần desktop thật,
PEER_AUTHENTICATED và ICE_SELECTED để biết đường direct host/srflx/prflx thực tế;
có srflx candidate chưa chứng minh candidate đó được chọn. Thu presented FPS,
frame gap p50/p95/p99, RTT/jitter/loss, CPU/RAM, queue/drop/freeze. Độ trễ
capture-to-Present-return ước tính không phải capture-to-visible-display.
Thử Host ngắt chia sẻ và xác nhận Viewer dừng; không suy ra đạt từ /ready.

## Công cụ STUN không chụp desktop

Trên máy A/B, có thể chạy riêng `diagnostics\3TView.StunProbe.exe` từ gói này.
Chỉ gửi STUN qua libdatachannel, tạo candidate và đóng peer; không đăng nhập,
không mở phiên hay chụp desktop. PASS cần có srflx; FAIL không có nghĩa mọi đường
P2P đều bất khả thi. Không ghi địa chỉ candidate. Không dùng kết quả này thay
kiểm thử video hai máy. Không chạy công cụ lặp vô hạn.

## Khôi phục / giới hạn

Để dừng riêng backend mới:

```powershell
& 'C:\3TView-P2P166\Start-P2P166.ps1' -Apply -Stop
# Nhập STOP-P2P. Sau đó trở lại backend gốc:
& 'C:\3TView-Setup443\Run-IIS443.ps1'
```

Không xóa thư mục/state, không restore toàn bộ IIS, không đóng handle nội bộ Windows.
Script không tự ghi đè backend-p2p.json đã có; lỗi hoặc cần restart phải kiểm tra
trạng thái trước. Backend chạy dưới user hiện tại, chưa có service/autostart.
Gia hạn chứng chỉ/pin, TURN fallback, UDP-blocked networks và handle retention
WinHTTP/WebIO vẫn là hạng mục chưa khép lại. Apply trên Server 2019 và video qua
hai mạng còn UNVERIFIED cho đến khi có kết quả operator thực tế.
