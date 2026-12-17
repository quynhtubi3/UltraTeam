3TView — thiết lập mạng một lần cho máy B
=======================================

Đây là công cụ chẩn đoán tạm cho bộ cài 3TView ngày 04/11/2026, không phải bộ
cài khác và không cần cài lại ứng dụng. Không chạy trên server 166.

1. Copy CHO-PHEP-MANG-MAY-B.cmd sang B.
2. Nhấp phải file, chọn Run as administrator. Tự xác nhận UAC trên máy B.
3. Công cụ kiểm tra đúng engine đã cài, SHA256 và giao diện Ethernet/Public.
4. Khi hỏi, nhập ALLOW-UDP rồi Enter để chấp thuận đúng rule đã mô tả.
5. Thành công phải hiện RULE_B_APPLIED_AND_VERIFIED và RESULT_CODE=0.
   Gửi kết quả này để đối chiếu trước khi thử lại video.

Chỉ thêm một rule UDP inbound cho đúng file engine, Public, Ethernet. Địa chỉ
từ xa và cổng UDP động được cho phép trong phạm vi chương trình để ICE hoạt động.
Không tắt firewall, chuyển profile, mở TCP, chỉnh router, IIS, trust store,
execution policy, token, password hoặc thay đổi quyền chia sẻ màn hình.
Không tự mở ứng dụng, chụp màn hình hay tự chấp thuận phiên.

Nếu chạy dưới tài khoản quản trị khác với tài khoản đã cài 3TView, có thể không
tìm được engine. Nếu sai hash/đường dẫn/profile, công cụ dừng, không tự tìm hoặc
ghi đè rule. Không xóa app/data hoặc tắt bảo vệ máy để sửa thông báo lỗi.
Nếu rule cùng tên đã có, chỉ xác minh đúng scope, không tự ghi đè hay nhân đôi.

Xem kế hoạch (không sửa rule): CHO-PHEP-MANG-MAY-B.cmd /PLAN
Hoàn tác riêng rule này, trong PowerShell Administrator, khi được yêu cầu:
Remove-NetFirewallRule -Name '3TView-Diagnostic-B-UDP-20261104'
Không xóa các rule khác.

Công cụ không khắc phục mọi NAT: nếu vẫn ICE timeout cần giải pháp đường mạng
hoặc TURN được xác thực. Chưa được coi là đạt kiểm định Internet.
Đây chưa phải trải nghiệm cài đặt cuối cùng cho người dùng phổ thông; phần
chấp thuận mạng tích hợp bộ cài và TURN fallback còn cần hoàn thiện.
