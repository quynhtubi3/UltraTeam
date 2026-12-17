# 3TViewer 128 — thử phục hồi video và điều chỉnh tốc độ truyền

## Thay đổi trên máy xem

Hàng đợi vẫn chứa tối đa ba khung. Khi quá tải hoặc khung đầu đã chờ trên 150 ms, nếu có khung IDR mới hơn đủ điều kiện, ứng dụng có thể bỏ phần cũ và giải mã tiếp từ IDR. IDR là khung hình có thể bắt đầu lại chuỗi giải mã. Nếu không tìm được điểm bắt đầu hợp lệ khi khung đầu quá hạn, ứng dụng vẫn yêu cầu khung mới. Kiểm tra tuổi khung và lấy khung dùng chung một lần khóa để tránh xóa nhầm hình vừa đến.

Từng phiên điều chỉnh độc lập. Tràn hàng đợi, hai lần quá hạn trở lên trong cùng kỳ đo hoặc tỷ lệ mất gói trên 2% với ít nhất 50 gói tính cả gói thiếu hoặc từ ba gói thiếu trở lên sẽ hạ mục tiêu ngay 25% trong giới hạn cũ. Trường hợp nhẹ hơn cần hai kỳ liên tiếp có dấu hiệu quá tải. Ba kỳ có lưu lượng ổn định cho phép tăng lại từng bước. Một kỳ khoảng một giây. Giữ cơ chế ưu tiên thao tác của bản 127.

## Đo kiểm trên A

Giữ máy chủ 126 và hai máy đích C, D như cũ. Chỉ đổi bản trên máy A giữa 127 và 128. Dùng cùng nội dung, độ phân giải, bố cục và loại đường truyền. Thực hiện tối thiểu ba lượt mỗi bản, xen kẽ thứ tự. Chỉ kết thúc các phiên thử khi đổi bản.

1. Chạy video có chuyển động đều trên C trong 5 phút. Lặp lại khi cùng xem C và D ở dạng chia đôi.
2. Trong môi trường thử có kiểm soát, chỉ hạn chế mạng D rồi khôi phục. Kiểm tra C vẫn phản hồi bình thường. Ghi riêng thời điểm D giảm chất lượng và thời điểm nét trở lại. Không đưa thời gian chủ động mất mạng vào độ trễ thông thường.
3. Kiểm tra chuyển tab, ẩn D khi đang phát rồi mở lại khi D đứng yên. Không tính khoảng ẩn hoặc màn hình tĩnh là lỗi mất khung.
4. Nếu không có lỗi, giữ hai phiên 90 phút. Dừng mở rộng nếu phát sinh ngắt phiên, mất điều khiển, phím gửi nhầm máy hoặc chất lượng không phục hồi. Lưu báo cáo ở cả hai đầu khi gặp lỗi.

## Cách đọc dữ liệu

Chạy python scripts/profile-network.py trên thư mục bản sao CSV. Đối chiếu cùng khoảng video chuyển động ở cả hai phiên bản.

- steady_gap_ms và steady_gaps_over_100ms phản ánh nhịp trình bày. So sánh phân vị 95 và số khoảng trên 100 ms mỗi phút.
- queue_age_drops đếm lần gặp đầu hàng đợi quá hạn. queue_idr_recoveries đếm lần giữ lại chuỗi từ IDR trong hàng đợi. Hai bộ đếm này không chứng minh đã trình bày được hình.
- receiver_target_bps là tốc độ máy xem đề nghị, không phải tốc độ truyền đo được. Đối chiếu với encoder_bitrate_target và encoded_payload_bps trên máy phát.
- Cần đo riêng thời gian từ thao tác đến khi thấy kết quả. Không suy ra độ trễ đầu cuối từ FPS.

## Giới hạn kiểm thử

Mẫu cũ build/cadence83-sample có 13.333 dòng trình bày. Sau khi bỏ mẫu đầu, có 8 khoảng trên 150 ms. Thời gian chờ lớn nhất của các khung được trình bày là 14,605 ms. Các khung đã bị loại không có trong bảng trình bày. Mẫu này không đo hiệu năng bản 128.
