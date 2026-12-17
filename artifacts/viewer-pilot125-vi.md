# 3TViewer preview.125 — thử hiển thị nhiều phiên

## Phạm vi

Bản này thay đổi máy xem. Giữ nguyên phiên bản máy chủ và hai máy đích trong lượt so sánh. Không chạy trình cập nhật máy chủ 124 trong lúc đo.

Bản 124 có thể ghi tiến triển trình bày ngay cả khi bộ giải mã đã trả hình nhưng Windows bỏ qua hiển thị. Trong bản 125, chỉ lần trình bày thành công mới ghi dòng thời gian hiển thị, độ trễ, số hình và tiến triển phục hồi. Khi bộ vẽ báo cửa sổ bị che hoặc thu nhỏ, ứng dụng tạm ngừng đếm thời gian đứng hình và thử lại khả năng hiển thị mỗi 250 ms. Khi cửa sổ hiển thị lại, nếu chưa có hình mới, ứng dụng yêu cầu khung hình đầy đủ qua cơ chế hiện có. Quyền điều khiển, giới hạn phiên và thời hạn nối lại vẫn như cũ.

## Thử trên A

1. Dùng bản 124 làm đối chứng, sau đó dùng bản 125 trong thư mục riêng. Chỉ đổi bản trên A sau khi đã kết thúc phiên thử. Giữ nguyên độ phân giải và nội dung trên C, D.
2. A xem đồng thời C và D. Phát video trên C và để D đứng yên. Chuyển tab và chia đôi, ẩn D trong 15 giây. Đổi nội dung trên D một lần khi D đang ẩn rồi để yên. Mở lại D, kiểm tra có đúng hình mới nhất và C vẫn hoạt động.
3. Lặp lại khi thu nhỏ cả cửa sổ A trong 60 giây. Kiểm tra hình, chat và phím trên đúng máy sau khi khôi phục. Không tính thời gian cửa sổ ẩn là độ trễ mạng.
4. Chạy hai phiên 90 phút. Nếu lỗi xuất hiện, ghi thời điểm và lưu báo cáo hai đầu. Đối chiếu cùng phiên và cùng lần kết nối.
5. Dừng mở rộng nếu có màn hình không cập nhật sau khi hiện lại, phiên tự ngắt hoặc điều khiển nhầm máy.

## Đọc số liệu

Chạy `python scripts/profile-network.py <thư-mục-bản-sao-CSV>` trên một bản sao vì công cụ ghi lại profile-summary.json. Mục viewer_intervals tách từng tệp dữ liệu máy xem. Các khoảng đo dựa trên chênh lệch bộ đếm giữa hai mẫu liên tiếp, không xác định thời gian đứng hình chính xác.

- presented — ít nhất một lần trình bày thành công.
- decoded_without_presentation — giải mã được nhưng không trình bày trong khoảng lấy mẫu. Kiểm tra xem cửa sổ có bị che hoặc thu nhỏ.
- rtp_without_decode — nhận gói nhưng không giải mã thêm hình trong khoảng lấy mẫu.
- idle_or_no_rtp — không có tiến triển ở cả ba bộ đếm. Cần so với máy phát để phân biệt màn hình tĩnh và gián đoạn mạng.

Kiểm thử cục bộ dùng đồng hồ mô phỏng cho trạng thái che và hiện lại. Chưa xác minh phần cứng DXGI, hai máy thật hoặc kết nối Internet dài giờ.
