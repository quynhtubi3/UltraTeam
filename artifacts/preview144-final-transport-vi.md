# Khôi phục khi mất UDP trên đường truyền mô phỏng

So sánh 143-native với 144-final-native. Mỗi kịch bản chạy một lần trên mỗi bản.
Thời gian tính bằng ms kể từ khi cắt UDP. Chênh lệch âm nghĩa là nhận lại hình sớm hơn.

| Kịch bản | Phát hiện mới | Khung đầu cũ | Khung đầu mới | Chênh | Khung phiên khác | P95 cao nhất | Khoảng ngắt lớn nhất |
|---|---:|---:|---:|---:|---:|---:|---:|
| Đối chứng, tắt phát hiện sớm | 28897 | 30697 | 29738 | -959 | — | — | — |
| Bật phát hiện sớm | 8269 | 9914 | 9114 | -800 | — | — | — |
| 2 phiên mới | 8244 | 9925 | 9082 | -843 | 472 | 46.78 | 48.48 |
| 2 phiên, ít phản hồi | 6180 | 7910 | 7022 | -888 | 500 | 47.15 | 65.51 |
| 2 phiên ổn định | 4128 | 5890 | 4958 | -932 | 437 | 46.91 | 54.90 |
| 2 phiên, chuyển tuyến liên tiếp | 4128 | 5822 | 4971 | -851 | 437 | 47.00 | 48.18 |
| 2 phiên, khôi phục UDP | 4145 | 4363 | 4271 | -92 | 418 | 47.04 | 48.98 |
| 3 phiên ổn định | 4117 | 5910 | 4946 | -964 | 894 | 47.31 | 54.53 |
| 4 phiên ổn định | 4121 | 5887 | 4949 | -938 | 1366 | 47.61 | 72.33 |
| 4 phiên, TLS bị chặn, UDP thứ hai | 4114 | 4361 | 4335 | -26 | 1313 | 47.70 | 51.93 |

## Thời gian từ khi phát hiện sự cố đến khung hình đầu

Lấy thời điểm nhận khung đầu trừ thời điểm phát hiện. Phần này bao gồm dựng lại kết nối và truyền khung đầu trong mô phỏng.

| Kịch bản | Cũ (ms) | Mới (ms) | Chênh (ms) | P95 phiên khác cũ → mới (ms) |
|---|---:|---:|---:|---:|
| Đối chứng, tắt phát hiện sớm | 1795 | 841 | -954 | — |
| Bật phát hiện sớm | 1653 | 845 | -808 | — |
| 2 phiên mới | 1647 | 838 | -809 | 47.30 → 46.78 |
| 2 phiên, ít phản hồi | 1747 | 842 | -905 | 47.05 → 47.15 |
| 2 phiên ổn định | 1735 | 830 | -905 | 47.09 → 46.91 |
| 2 phiên, chuyển tuyến liên tiếp | 1652 | 843 | -809 | 46.71 → 47.00 |
| 2 phiên, khôi phục UDP | 206 | 126 | -80 | 47.16 → 47.04 |
| 3 phiên ổn định | 1745 | 829 | -916 | 47.45 → 47.31 |
| 4 phiên ổn định | 1746 | 828 | -918 | 47.87 → 47.61 |
| 4 phiên, TLS bị chặn, UDP thứ hai | 221 | 221 | +0 | 47.92 → 47.70 |

Mỗi đường phục hồi đã nhận đủ 150 khung và kiểm tra chiều về. Các phiên còn lại nhận đủ khung, không có báo động mới.
Bài UDP thứ hai bắt đầu từ lần chọn tuyến dự phòng. Thời gian không bao gồm lần thử trước.
Đo tại đầu nhận WebRTC cục bộ. Chưa tính thời gian xác thực lại với máy chủ, giải mã, hiển thị và phản hồi chuột trên hai máy thật.

## Bốn phiên sau chuỗi phản hồi nhanh

- Khi cắt hẳn UDP, máy phát phát hiện sau 3085 ms. Máy nhận có khung đầu sau 3913 ms. Ba phiên khác nhận đủ 1905 khung, khoảng cách lớn nhất 49.56 ms.
- Khi gián đoạn 1.600 ms, khung hình kế tiếp đến trên cùng kết nối. Ba phiên khác nhận đủ 1283 khung, khoảng cách lớn nhất 53.74 ms.
- Đây là hai kịch bản bổ sung chỉ đo trên bản đang xét. Không đối chiếu trực tiếp với bài bốn phiên có thời gian chạy trước khi cắt ngắn hơn.
