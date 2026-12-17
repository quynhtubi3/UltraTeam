# Khôi phục khi mất UDP trên đường truyền mô phỏng

So sánh 142-native với 143-native. Mỗi kịch bản chạy một lần trên mỗi bản.
Thời gian tính bằng ms kể từ khi cắt UDP. Chênh lệch âm nghĩa là nhận lại hình sớm hơn.

| Kịch bản | Phát hiện mới | Khung đầu cũ | Khung đầu mới | Chênh | Khung phiên khác | P95 cao nhất | Khoảng ngắt lớn nhất |
|---|---:|---:|---:|---:|---:|---:|---:|
| Đối chứng, tắt phát hiện sớm | 28902 | 30685 | 30697 | +12 | — | — | — |
| Bật phát hiện sớm | 8261 | 9981 | 9914 | -67 | — | — | — |
| 2 phiên mới | 8278 | 9996 | 9925 | -71 | 497 | 47.30 | 81.90 |
| 2 phiên, ít phản hồi | 6163 | 7928 | 7910 | -18 | 526 | 47.05 | 82.21 |
| 2 phiên ổn định | 4155 | 5770 | 5890 | +120 | 466 | 47.09 | 48.12 |
| 2 phiên, chuyển tuyến liên tiếp | 4170 | 5864 | 5822 | -42 | 464 | 46.71 | 48.23 |
| 2 phiên, khôi phục UDP | 4157 | 4276 | 4363 | +87 | 420 | 47.16 | 48.81 |
| 3 phiên ổn định | 4165 | 5783 | 5910 | +127 | 952 | 47.45 | 64.88 |
| 4 phiên ổn định | 4141 | 5717 | 5887 | +170 | 1454 | 47.87 | 49.18 |
| 4 phiên, TLS bị chặn, UDP thứ hai | 4140 | 4231 | 4361 | +130 | 1317 | 47.92 | 49.08 |

Mỗi đường phục hồi đã nhận đủ 150 khung và kiểm tra chiều về. Các phiên còn lại nhận đủ khung, không có báo động mới.
Bài UDP thứ hai bắt đầu từ lần chọn tuyến dự phòng. Thời gian không bao gồm lần thử trước.
Đo tại đầu nhận WebRTC cục bộ. Chưa tính thời gian xác thực lại với máy chủ, giải mã, hiển thị và phản hồi chuột trên hai máy thật.
