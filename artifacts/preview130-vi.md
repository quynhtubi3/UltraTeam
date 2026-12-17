# 3TViewer preview.130 · 15/12/2026

Cửa sổ chính rộng 624 DIP, giữ chiều cao theo nội dung. Biểu tượng xanh ghi 3T Viewer. Ứng dụng và engine trong .tools/test130-Desktop đều mang phiên bản 1.0.0-preview.130. Đã kiểm tra mã băm của tệp ICO đầu ra và sự hiện diện của sự kiện relay-peer-silent trong engine bản Release.

## Phạm vi khôi phục

Máy phát quan sát riêng từng phiên đã xác thực, được gia hạn và đã chọn tuyến có ít nhất một đầu qua relay. Chỉ bắt đầu sau khi đã đo được RTT hợp lệ. Đường trực tiếp giữ cơ chế cũ. Khi đồng thời thiếu dữ liệu SCTP mới và báo cáo nhận video RTCP, mặc định cần chín lần thăm dò trong ít nhất tám giây. Sau ba mẫu liên tiếp có dữ liệu tăng, báo cáo video gần đây và RTT tối đa 350 ms, ngưỡng giảm còn năm lần trong ít nhất bốn giây. Đây là thời gian phát hiện, chưa gồm thời gian dựng lại kết nối.

Bộ đếm đặt lại khi không gửi được thăm dò, luồng xử lý ngừng lấy mẫu quá hai giây, đang gia hạn hoặc có yêu cầu đổi vai đang xử lý. Khi đủ điều kiện, engine tạm dừng đầu vào và yêu cầu khôi phục theo giao thức hiện có. Vẫn cần máy chủ và hai đầu xác thực lại trong thời hạn cho phép. Không thay đổi cơ chế thu hồi hay hết hạn. Bản Release giữ NOVA_TURN_TLS_PILOT=OFF.

## Kết quả cục bộ

- 332/332 kiểm thử ứng dụng trong build/check130-Desktop/results.trx.
- 323/323 kiểm thử signaling trong build/check130-Signaling/results.trx.
- 23/23 kiểm thử native được chọn trong build/130-ctest.log. Loại trừ static_desktop_idr_recovery do cần chụp màn hình thật. Kiểm thử âm thanh kiểm tra trao đổi tín hiệu trên kênh, chưa đo âm thanh thực. MSVC cảnh báo C4244 tại scheduler.h dòng 64 và 72 trong phần thống kê luồng.

### Hai phiên H.264 tổng hợp

Bộ thử riêng build/130-pilot.log đạt 6/6. Mỗi lượt dưới đây khôi phục đủ 150/150 khung, kiểm tra chiều ngược thành công. C không báo mất mạng nhầm.

| Tình huống D | Phát hiện | Khung đầu sau khi cắt UDP | Khung C |
| --- | ---: | ---: | ---: |
| Mới mở, chuyển sang mô phỏng TLS | 8,185 s | 8,651 s | 458/458 |
| Đã ổn định, chuyển sang mô phỏng TLS | 4,076 s | 4,598 s | 426/426 |
| Đã ổn định, dựng lại qua UDP | 4,065 s | 4,191 s | 414/414 |

Đo tại bộ ghép khung trên localhost, dùng hai cặp kết nối trong cùng tiến trình. Bộ thử tự dựng đường thay thế sau khi phát hiện mất gói. Chưa bao gồm xác thực lại qua 166, Internet, giải mã và hiển thị thực.

## Kiểm tra thực tế còn lại

Chạy cùng bản trên A, C và D. Giữ hai phiên 2–6 giờ, ghi giờ bắt đầu và giờ xảy ra gián đoạn. Khi có người vận hành tại D, ngắt mạng riêng D lần lượt 5, 15, 25 và 60 giây. Chờ phục hồi hoàn toàn giữa các lượt. Kiểm tra hình, âm thanh, phím, chuột, chat và tệp trên C trong khi D mất mạng. Đối chiếu nhật ký cả hai phía, tách mất UDP khỏi mất cả kết nối signaling. Đo từ lúc mạng trở lại đến khung hình và thao tác đầu tiên. Chưa triển khai máy chủ hoặc phát hành tự động.
