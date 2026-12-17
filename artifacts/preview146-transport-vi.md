# 3TViewer preview.146 · Hiệu năng khi mở nhiều phiên

## Tab ẩn và lịch sử số đo

Với một tab đang mở, ba tab bị che, 120 tín hiệu thao tác mỗi giây và 30 khung mỗi giây mỗi tab, bộ đo dùng cùng đường đánh thức trước và sau thay đổi. Bảng chỉ lấy các lượt bật tín hiệu. Không phát thao tác vào hệ điều hành.

| Bản | Số vòng xử lý | P95 chờ thao tác (µs) | P95 chờ khung đang xem (µs) | P95 chờ khung bị che (µs) |
|---|---:|---:|---:|---:|
| 145 lượt 1 | 4.293 | 85 | 96 | 99 |
| 145 lượt 2 | 4.334 | 88 | 116 | 104 |
| 146 lượt 1 | 3.441 | 78 | 45 | 54 |
| 146 lượt 2 | 3.499 | 70 | 92 | 88 |

Số vòng giảm 19,6% qua hai lượt. Mỗi lượt có 360 mẫu thao tác, 90 mẫu khung đang xem và 270 mẫu khung bị che. Đây là độ trễ đánh thức cục bộ. Chưa đo CPU toàn ứng dụng hay thời gian từ thao tác đến lúc nhìn thấy kết quả qua mạng.

Khi có tín hiệu đánh thức, tab bị che đợi tối đa theo chu kỳ 8 ms thay cho 4 ms. Sau mỗi lần lấy khung, vòng kế tiếp kiểm tra lại sau 1 ms để xử lý khung dồn. Tab đang mở giữ chu kỳ 1 ms. Thời gian giữa hai lần kiểm tra khả năng hiển thị lại giảm từ 250 ms xuống 50 ms. Bộ giải mã tiếp tục giữ chuỗi tham chiếu H.264.

Thống kê cuối phiên giữ tối đa 8.192 số đo thay vì toàn bộ lịch sử. Sau ngưỡng đó P50 và P95 là ước lượng từ mẫu ngẫu nhiên phân bố đều trong phiên. Bài thử dùng 2.592.000 giá trị, tương đương 24 giờ ở 30 FPS. Giá trị được lưu chiếm 64 KiB thay vì khoảng 19,8 MiB mỗi phiên nếu mọi khung đều có số đo. Không tính bộ nhớ cấp phát dư. Việc ghép dấu thời gian chỉ chạy khi có thông tin mới. Nhật ký từng khung giữ nguyên.

## Đường dự phòng

Chỉ lần tạo kết nối ICE đầu tiên khi khôi phục mới được xét chuyển sớm nếu có hai cổng TURN TLS riêng biệt hợp lệ trong cấu hình thích ứng hoặc dự phòng. Điều kiện gồm đã nhận địa chỉ từ đối tác, đã thu thập xong địa chỉ cục bộ, có địa chỉ cục bộ và ICE còn ở trạng thái Checking liên tục 12 giây. Địa chỉ mới từ đối tác đặt lại bộ đếm này. Hạn tổng 30 giây của lần thương lượng, giới hạn lần thử lại, thời hạn quyền truy cập và thu hồi phiên vẫn giữ nguyên. Khi thử lại, ứng dụng sử dụng thông tin mới do máy chủ cấp.

Nhật ký cục bộ ở `build/pump146-before.log`, `build/pump146-after.log`, `build/pump146-tests.log` và `build/resume146-tests.log`. Kiểm tra thời gian 12 giây dùng đồng hồ giả lập. Các lượt H.264 kiểm tra đường truyền riêng, chưa đo thời gian khôi phục toàn bộ phiên qua máy chủ 166.
