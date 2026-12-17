# 3TViewer preview.142 · Khôi phục đường truyền nhiều phiên

Ngày 16/12/2026. Mã phía máy khách giữ nguyên giao diện, hạn quyền, chính sách chỉ chuyển tiếp nếu được yêu cầu và số lần thử lại. Chưa phát hành và chưa thay đổi máy chủ 166.

## Thay đổi

Khi có danh sách TLS, ứng dụng dành một vị trí cho TURN UDP và một vị trí cho TURN TLS. Trước đây mọi lần thử đều chọn UDP đầu tiên. Nếu máy chủ cấp hai địa chỉ UDP khác nhau, lần dựng ICE khôi phục đầu tiên giữ địa chỉ thứ nhất, lần kế tiếp dùng địa chỉ thứ hai, rồi quay về thứ nhất nếu còn được phép. Mỗi lần đều lấy đủ địa chỉ và thông tin xác thực từ cùng một mục trong danh sách mới. STUN và chính sách dùng đường trực tiếp giữ nguyên. Việc đổi cổng TLS 443 và 5349 vẫn theo danh sách được cấp.

## Kết quả

40/40 bài CTest đạt. Thời gian tính từ khi cắt UDP trong mô phỏng. Cột cuối lấy khoảng cách lớn nhất giữa hai khung hình liên tiếp trong các phiên không bị cắt.

| Kịch bản | Phát hiện (ms) | Nhận lại hình (ms) | Khung nhận/gửi ở từng phiên khác | Khoảng cách lớn nhất (ms) |
|---|---:|---:|---|---:|
| 2 phiên, hai khoảng phản hồi tốt | 6182 | 7928 | 526/526 | 59.28 |
| 2 phiên ổn định | 4114 | 5770 | 462/462 | 48.64 |
| 3 phiên ổn định | 4126 | 5783 | 481/481, 462/462 | 48.91 |
| 4 phiên ổn định | 4116 | 5717 | 498/498, 479/479, 461/461 | 49.05 |
| 4 phiên, chuyển sang UDP thứ hai khi TLS bị chặn | 4104 | 4231 | 455/455, 437/437, 415/415 | 81.88 |

Bài kiểm tra dùng mẫu H.264 qua các cặp WebRTC cục bộ, mô phỏng TURN riêng cho mỗi cặp. Sau khi cắt UDP, bài thử tạo một cặp mới và đối chiếu đủ 150 khung hình cùng dữ liệu chiều về. Bài chuyển cổng đưa trực tiếp vào lần thử thứ hai, với cổng UDP thứ nhất im lặng và TLS không mở được ở cả hai đầu. Số đo chưa gồm chờ lần thử thứ nhất thất bại, trao đổi lại với máy chủ, giải mã và vẽ lên màn hình.

Lượt đầu của bài chuyển cổng phát hiện lỗi truy cập kết nối rỗng trong bộ mô phỏng. Đã sửa để trả lỗi giống mã thật. Điều kiện chặn TLS vẫn bật trong bài này. Lượt kiểm tra riêng sau sửa và lượt đầy đủ đều đạt.

Nhật ký nằm trong build/retry142.log và build/142-native.log. Cần thử trên nhiều máy thật, đo thời gian tới hình đầu và thao tác đầu tiên, giữ nguyên các phiên khác khi chỉ ngắt mạng một máy. Mốc dưới 5 giây trong mô phỏng không phải cam kết cho Internet.
