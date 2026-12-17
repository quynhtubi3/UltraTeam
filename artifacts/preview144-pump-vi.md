# 3TViewer preview.144 — Chờ khung hình và thao tác

Mỗi kết nối có tín hiệu riêng để đánh thức luồng khi nhận khung hình hoặc đưa văn bản Unicode vào hàng đợi máy đích. Tín hiệu chỉ đánh thức vòng xử lý thông thường. Phiên cũ không thể đánh thức phiên mới qua tín hiệu này. Luồng kiểm tra quyền, thời hạn, trạng thái phím và giới hạn hàng đợi được giữ nguyên.

Tab ẩn có tín hiệu đánh thức sẽ kiểm tra định kỳ sau 4 ms. Tab đang hiển thị và máy đích giữ mốc 1 ms. Nếu không tạo được tín hiệu, chu kỳ vẫn là 1 ms. Chuột và phím thông thường trên máy đích vẫn đi qua bộ xử lý riêng.

## Đo bốn luồng cục bộ

Dùng `3TView.InputTests.exe --measure-four-pumps` trên cùng bản biên dịch. Mỗi lượt kéo dài khoảng 3 giây. Một luồng đại diện tab đang xem, ba luồng đại diện tab ẩn. Nguồn tạo 30 thông báo khung hình mỗi giây trên mỗi luồng và 120 tín hiệu thao tác mỗi giây cho tab đang xem. Khung đến lệch 4 ms so với thao tác. Hai chế độ dùng chung bộ chờ, chỉ khác tín hiệu khung hình và chu kỳ kiểm tra tab ẩn.

| Lượt | Số vòng | P95 chờ tab mở (µs) | P95 chờ tab ẩn (µs) | P95 chờ thao tác (µs) | Mẫu thao tác |
|---|---:|---:|---:|---:|---:|
| Đối chứng 1 | 8591 | 1534 | 1948 | 49 | 359 |
| Mới 1 | 4263 | 51 | 49 | 46 | 354 |
| Mới 2 | 4324 | 99 | 81 | 72 | 360 |
| Đối chứng 2 | 8319 | 2000 | 2000 | 81 | 360 |

Mỗi lượt có đủ 90 mẫu khung hình đang xem và 270 mẫu nền. Bộ đo chỉ giữ một dấu thời gian cho mỗi nguồn khi đang chờ, nên các tín hiệu thao tác đến dồn có thể được gộp. Số mẫu này không phải số phím được chuyển đến máy khách.

Số vòng giảm 49,2% trên tổng hai lượt. Không thể suy ra CPU toàn ứng dụng giảm tương ứng. Khoảng P95 thao tác chồng lấn, chưa có căn cứ khẳng định cải thiện thao tác. Không bao gồm thời gian thu hình, mã hóa, mạng, giải mã hay hiển thị. Không có thao tác thật được gửi.

Nhật ký đo ở `build/pump144c-bench.log`. Sau thay đổi này 15 bài native chọn lọc và 342 bài ứng dụng đạt. [Báo cáo khôi phục đường truyền](preview144-final-transport-vi.md) ghi kết quả trước thay đổi lịch đánh thức, dùng một bài mô phỏng mạng riêng.
