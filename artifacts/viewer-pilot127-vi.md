# 3TViewer 127 — hiệu năng khi xem nhiều máy

Gói thử trên máy A dùng được với máy chủ 126 đang chạy. Không thay cấu hình máy chủ. Giữ cố định phiên bản C và D, đường truyền và độ phân giải khi so sánh hai phiên bản trên A.

## Phạm vi thay đổi

Sau lần hiển thị đầu tiên, ứng dụng bỏ bước vẽ khi cửa sổ cha bị thu nhỏ hoặc ô video bị ẩn. Việc giải mã vẫn diễn ra để giữ chuỗi khung hình H.264. Do đó băng thông và chi phí giải mã vẫn còn. Khi chia đôi, cả hai ô vẫn được vẽ dù chỉ một ô nhận phím. Đường xử lý chuột và phím có thể đánh thức luồng truyền ngay trong khoảng chờ. Các kiểm tra quyền, lựa chọn máy và giới hạn hàng đợi vẫn áp dụng.

## Đo cục bộ

Dùng 3TView.InputTests.exe --measure-ready-wait, 128 lượt xen kẽ cho mỗi trường hợp trên máy biên dịch. Sự kiện được đặt trước khi chờ để mô phỏng thao tác đã đến khi luồng còn xử lý video. Đơn vị µs.

| Trường hợp | Trung vị | Phân vị 95 |
|---|---:|---:|
| Chờ đến nhịp 1 ms | 1500 | 1997 |
| Sự kiện đã sẵn sàng | 6 | 15 |

Số liệu này chỉ đo lời gọi chờ. Chưa đo thời gian giải mã đang diễn ra, truyền qua mạng hay phản hồi từ máy đích. Chưa có kết quả CPU, GPU, độ trễ đầu cuối trên máy vật lý.

## Cách kiểm tra trên máy thật

1. Khi không còn phiên cần giữ, so sánh lần lượt Portable 125 và 127 trên A. Giải nén vào hai thư mục riêng, mỗi lần chỉ chạy một bản. Dùng cùng đoạn video có chuyển động trên C và D. Kiểm tra loại đường truyền của mỗi lần đo.
2. Trong 5 phút đầu, chia đôi màn hình. Chọn luân phiên C và D. Cả hai phải có hình, thao tác chỉ đến đúng máy. Thử thả phím và chuyển tab, kiểm tra không kẹt phím.
3. Trong 5 phút sau, ẩn D. Ghi CPU và GPU của từng tiến trình 3TView.Network. Sau đó dừng video D, thay đổi nội dung một lần khi D đang ẩn. Mở lại D và kiểm tra nhận đúng ảnh mới kể cả khi màn hình đứng yên.
4. Thu nhỏ cửa sổ chính của phiên 60 giây, mở lại và kiểm tra hai ô. Lặp lại khi đổi vai trò C và D trong bài đo. Nếu đạt, chạy hai phiên 90 phút để kiểm tra gia hạn. Dừng thử nếu thao tác sang sai máy, có đứng hình kéo dài hay mất phiên.
5. Với bản sao dữ liệu CSV, chạy python scripts/profile-network.py <thư-mục>. Mục hidden_render_skips đếm số lần chủ động bỏ vẽ. hidden_render_skipped chỉ đánh dấu khoảng mà mọi hình giải mã đều bỏ vẽ. input_wakeups đếm số lần tín hiệu đánh thức luồng, có thể gộp nhiều thao tác. Không dùng số này để suy ra số phím đã nhận.

Khi có lỗi, lưu báo cáo cả hai đầu cùng mốc xảy ra và trạng thái tab. Không gửi ID hoặc mật khẩu.
