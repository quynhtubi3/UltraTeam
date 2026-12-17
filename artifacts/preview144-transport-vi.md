# Khôi phục khi mất UDP trên đường truyền mô phỏng

Preview.144 rút thời gian chờ trước khi thử TURN TLS từ 650 ms xuống 250 ms khi dựng lại đường truyền có cả UDP và TLS. Không thay đổi lần kết nối đầu, thời hạn cấp quyền hay ngưỡng phát hiện mất mạng. Trong mô phỏng hai đầu tạo kết nối lần lượt nên tổng thời gian tiết kiệm có thể vượt 400 ms.

39/39 bài native cục bộ đã chọn đạt. Không chạy bài GPU chụp desktop. Riêng bài bốn phiên ổn định được lặp thêm hai lần ngoài bảng. Ba lượt nhận lại hình sau 4.977, 4.975 và 4.957 ms tính từ lúc cắt UDP. Ba phiên còn lại nhận đủ tổng cộng 4.112 khung trên cả ba lượt. Khoảng cách lớn nhất giữa hai khung của các phiên này là 83,62 ms. Nguồn đo nằm trong build/144-native.log và build/144-quad-repeat.log.

So sánh 143-native với 144-native. Mỗi kịch bản chạy một lần trên mỗi bản.
Thời gian tính bằng ms kể từ khi cắt UDP. Chênh lệch âm nghĩa là nhận lại hình sớm hơn.

| Kịch bản | Phát hiện mới | Khung đầu cũ | Khung đầu mới | Chênh | Khung phiên khác | P95 cao nhất | Khoảng ngắt lớn nhất |
|---|---:|---:|---:|---:|---:|---:|---:|
| Đối chứng, tắt phát hiện sớm | 28923 | 30697 | 29766 | -931 | — | — | — |
| Bật phát hiện sớm | 8225 | 9914 | 9066 | -848 | — | — | — |
| 2 phiên mới | 8221 | 9925 | 9065 | -860 | 473 | 46.61 | 52.62 |
| 2 phiên, ít phản hồi | 6166 | 7910 | 6996 | -914 | 499 | 46.80 | 70.72 |
| 2 phiên ổn định | 4139 | 5890 | 4970 | -920 | 438 | 47.03 | 62.54 |
| 2 phiên, chuyển tuyến liên tiếp | 4123 | 5822 | 4964 | -858 | 437 | 47.25 | 48.66 |
| 2 phiên, khôi phục UDP | 4103 | 4363 | 4231 | -132 | 415 | 47.09 | 48.40 |
| 3 phiên ổn định | 4136 | 5910 | 4977 | -933 | 893 | 47.29 | 59.67 |
| 4 phiên ổn định | 4136 | 5887 | 4977 | -910 | 1371 | 48.01 | 65.35 |
| 4 phiên, TLS bị chặn, UDP thứ hai | 4127 | 4361 | 4407 | +46 | 1318 | 47.87 | 50.06 |

## Thời gian từ khi phát hiện sự cố đến khung hình đầu

Lấy thời điểm nhận khung đầu trừ thời điểm phát hiện. Phần này bao gồm dựng lại kết nối và truyền khung đầu trong mô phỏng.

| Kịch bản | Cũ (ms) | Mới (ms) | Chênh (ms) | P95 phiên khác cũ → mới (ms) |
|---|---:|---:|---:|---:|
| Đối chứng, tắt phát hiện sớm | 1795 | 843 | -952 | — |
| Bật phát hiện sớm | 1653 | 841 | -812 | — |
| 2 phiên mới | 1647 | 844 | -803 | 47.30 → 46.61 |
| 2 phiên, ít phản hồi | 1747 | 830 | -917 | 47.05 → 46.80 |
| 2 phiên ổn định | 1735 | 831 | -904 | 47.09 → 47.03 |
| 2 phiên, chuyển tuyến liên tiếp | 1652 | 841 | -811 | 46.71 → 47.25 |
| 2 phiên, khôi phục UDP | 206 | 128 | -78 | 47.16 → 47.09 |
| 3 phiên ổn định | 1745 | 841 | -904 | 47.45 → 47.29 |
| 4 phiên ổn định | 1746 | 841 | -905 | 47.87 → 48.01 |
| 4 phiên, TLS bị chặn, UDP thứ hai | 221 | 280 | +59 | 47.92 → 47.87 |

Mỗi đường phục hồi đã nhận đủ 150 khung và kiểm tra chiều về. Các phiên còn lại nhận đủ khung, không có báo động mới.
Bài UDP thứ hai bắt đầu từ lần chọn tuyến dự phòng. Thời gian không bao gồm lần thử trước.
Đo tại đầu nhận WebRTC cục bộ. Chưa tính thời gian xác thực lại với máy chủ, giải mã, hiển thị và phản hồi chuột trên hai máy thật.
