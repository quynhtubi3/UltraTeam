# Preview.145 · Khôi phục video khi bốn phiên cùng chạy

Ngày 16/12/2026, 25/25 bài native chọn lọc đạt. Các bài video dùng bốn luồng H.264 qua WebRTC cục bộ, gây lỗi riêng một luồng. Mỗi kịch bản chạy một lượt trong bộ này.

| Khoảng gián đoạn | Kết quả của luồng thử | Khung nhận đủ ở ba luồng khác |
|---|---|---:|
| 2 giây | Cùng kết nối, nhận thêm một khung | 1.294 |
| 3 giây | Khung đầu sau 3.837 ms từ khi cắt | 1.898 |
| 4 giây | Khung đầu sau 4.870 ms từ khi cắt | 1.989 |
| 5 giây | Khung đầu sau 5.836 ms từ khi cắt | 2.073 |

Lượt 2 giây cắt UDP trước mẫu kiểm tra 100 ms và đợi thông điệp phục hồi trước lần kiểm tra cuối. Thời điểm cắt và độ trễ phản hồi có thể thay đổi kết quả. Lượt 3–5 giây cắt UDP, phát hiện im lặng rồi trì hoãn việc mở đường dự phòng cho đến hết khoảng gián đoạn. Đây là thời gian nhận khung ở đầu WebRTC trong bộ thử, chưa bao gồm xác thực lại, giải mã và hiển thị trên hai máy qua Internet.

Ba luồng khác nhận đủ 7.254 khung, không có cảnh báo mất đường truyền từ logic mới. Khoảng cách lớn nhất giữa hai khung là 80,754 ms. Khi cắt UDP trên đường ổn định có sẵn dự phòng, nhận lại hình sau 2.887 ms. Khi đường mới chưa đủ lịch sử, kết quả là 4.983 ms.

Nhật ký cục bộ ở `build/final145-tests.log`. Cách chọn ngưỡng ở [ghi chú sau bản 144](relay-stable-after144-vi.md).
