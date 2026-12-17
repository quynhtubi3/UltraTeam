# Khôi phục đường truyền sau preview.144

Thử cục bộ ngày 16/12/2026. Mã thử giữ nguyên nhịp ping. Ngưỡng im lặng 2 giây cần 10 lần phản hồi đúng ping liên tiếp trong 150 ms, nhịp lấy mẫu ổn định và báo cáo RTCP trong 1,25 giây gần nhất tại thời điểm ghi nhận tiến triển. Dữ liệu đến hoặc báo cáo mới đặt lại thời gian im lặng. Các điều kiện phiên, cấp quyền và thời hạn được giữ nguyên.

| Bốn luồng H.264, cắt UDP sau khi ổn định | Phát hiện (ms) | Nhận lại khung đầu (ms) |
|---|---:|---:|
| Đối chứng 144 | 3100 | 3942 |
| Lượt 1 | 2066 | 2891 |
| Lượt 2 | 2072 | 2913 |

Cả hai lượt khựng 1,6 giây đều phục hồi trên cùng kết nối. Trong lượt kiểm tra mở rộng, phiên bốn luồng mới nhận lại hình sau 4968 ms, đường UDP thay thế sau 4340 ms. Ca hai luồng ít phản hồi cần 7039 ms. Kết quả 20/20 bài chọn lọc đạt, bao gồm ba bài đã chạy trước đó.

Nhật ký trong build/quad144-recheck.log, build/speed145-tests.log và build/speed145-regression.log. Đây là bộ mô phỏng WebRTC cục bộ. Cần đo thêm khi mất mạng 2–3 giây và khi máy thật chịu tải. Chưa đo thời gian xác thực lại, giải mã, hiển thị hoặc nhận thao tác qua Internet. Bộ cài 144 giữ nguyên.
