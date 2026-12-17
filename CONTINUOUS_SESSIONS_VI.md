# Phiên duy trì đến khi ngắt

Theo yêu cầu ngày 16/11/2026, bỏ ô lựa chọn thời gian ở hộp chấp thuận.
Khi server và cả hai ứng dụng hỗ trợ gia hạn, nút “Cho xem + nhắn tin” hoặc
“Điều khiển + nhắn tin” tự chọn chế độ duy trì phiên. Host vẫn phải tự bấm
chấp thuận mỗi yêu cầu mới; ID/mật khẩu không tự cấp quyền.

Ứng dụng không bỏ kiểm tra hết hạn. Mỗi quyền có thời hạn ngắn; trước khi hết
hạn, hai bên phải xác thực lại và tiếp tục phiên đã duyệt với nonce, danh tính
peer và các epoch mới. Phục hồi mạng thông thường không kéo dài quyền. Khi
thu hồi, ngắt phiên, hết hạn mà chưa gia hạn hoặc mất xác thực, media/input phải
dừng. “Duy trì đến khi ngắt” không bảo đảm mạng, dịch vụ hoặc máy tính không lỗi.

## Điều kiện triển khai

- Cập nhật cùng bộ WPF và native engine trên hai máy.
- Cập nhật signaling có hỗ trợ sessionLeaseProtocol=1.
- Cấu hình server `renewableSessions: true`; giữ `sessionSeconds` trong khoảng
  60..3600. Đây là thời hạn mỗi lần cấp quyền, không còn là tổng thời gian phiên.
- Giữ product enrollment, persistent state và `allowLegacyCredentials: false`.
- Giữ `liveControlHandoff: false`: chuyển quyền trực tiếp giữa các người xem
  chưa được kiểm chứng kết hợp với gia hạn. Không bật đồng thời hai cơ chế.
- Không đổi TLS, pin, TURN token, quota hoặc IIS chỉ để bật thời gian dài.

Mẫu cấu hình mới trong deploy/signaling/server.json.example bật gia hạn. Mặc
định đọc cấu hình cũ vẫn giữ hành vi cũ để không âm thầm kéo dài các quyền đã
duyệt bằng bản trước. Ứng dụng hiển thị cảnh báo giới hạn nếu server hoặc peer
chưa hỗ trợ. Cần cập nhật đồng bộ để mọi phiên mới sử dụng chế độ duy trì.

Server 166 được xác nhận gần nhất ở preview.37, sessionSeconds=600. Thay đổi
mã nguồn này chưa thay binary hoặc cấu hình đang chạy trên 166. Chỉ cập nhật
sau khi kiểm tra gói, sao lưu private config/state và xem xét kế hoạch khôi phục;
không chép đè server.json.example lên cấu hình thật vì sẽ mất thiết lập riêng.

## Kiểm thử

```powershell
.\.tools\dotnet10\dotnet.exe test desktop/ThreeTView.Desktop.Tests -c Release --nologo
.\.tools\dotnet10\dotnet.exe test server/ThreeTView.Signaling.Tests -c Release --nologo
```

Bài thử desktop thật trên một máy, có người tự duyệt:

```powershell
powershell -NoProfile -File scripts/desktop-local-e2e.ps1 `
  -RenewableSessionOnly -ManualApproval -StreamSeconds 150 -KeepWorkspace
```

Nếu policy chặn script, chỉ dùng Bypass trong một tiến trình sau khi được phép;
không đổi policy lâu dài. Chọn đúng cửa sổ Host thử nghiệm và tự bấm “Cho xem +
nhắn tin”. Runner không tự duyệt và không điều khiển chuột/phím remote. Server
localhost riêng dùng quyền 60 giây để quan sát ít nhất hai lần gia hạn, rồi
thử ngắt từ Host. Kết quả 150 giây không chứng minh vận hành nhiều giờ, 4 Viewer,
LAN/Internet hay vòng đời TURN thật. Các bài đó là cổng kiểm chứng riêng.

Khi gia hạn hiện có thể tạm dừng hình do dựng lại peer/capture/codec; các phím
đang giữ được thả, tệp đang truyền có thể bị hủy. Không giữ phím xuyên thế hệ
quyền và không tự gửi lại một lệnh gõ chữ chưa nhận xác nhận.
