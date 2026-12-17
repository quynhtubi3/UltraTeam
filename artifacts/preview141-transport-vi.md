# 3TViewer preview.141 – Phát hiện mất đường truyền

Ngày 15/12/2026. Chỉ thay đổi phía máy khách. Không thay đổi thời hạn quyền, cách xác nhận lại phiên, giao diện hoặc cấu hình 166.

Sau hai khoảng liên tiếp có dữ liệu chiều về, phản hồi video gần đây và RTT không quá 350 ms, RelaySilence cần ít nhất 6 giây im lặng và 7 lần kiểm tra thay vì 8 giây và 9 lần. Sau ba khoảng tốt liên tiếp, giữ mốc 4 giây và 5 lần. Thiếu dữ liệu thì áp dụng 8 giây. Các mẫu rời rạc không cộng dồn. Dữ liệu mới từ SCTP hoặc báo cáo nhận video đều ngăn báo mất đường truyền ở lần kiểm tra đó. Không kích hoạt khi đang giao dịch gia hạn hoặc đổi vai.

## Kết quả cục bộ

CTest 37/37 đạt. Hai cột thời gian đều tính từ lúc cắt UDP, đơn vị giây. Hình đầu là lúc nhận khung H.264 hợp lệ đầu tiên qua cặp WebRTC mới. Cột cuối chỉ tính phiên song song không bị cắt.

| Tình huống | Phát hiện | Hình đầu | Nhận/gửi song song |
|---|---:|---:|---:|
| Chờ WebRTC | 28,920 | 30,667 | — |
| Phản hồi ít | 8,222 | 9,985 | — |
| Hai phiên, phản hồi ít | 8,255 | 9,913 | 496/496 |
| Hai phiên, hai khoảng tốt | 6,184 | 7,926 | 526/526 |
| Hai phiên ổn định, sang TLS | 4,129 | 5,781 | 462/462 |
| Lần lượt trực tiếp, UDP, TLS | 4,152 | 5,792 | 462/462 |
| Hai phiên ổn định, dùng lại UDP | 4,183 | 4,312 | 418/418 |

Bài hai khoảng tốt chạy riêng đạt 6,179 và 7,829 giây, phiên song song 525/525. Nhật ký ở build/141-focus.log và build/141-native.log.

Các bài dùng video mẫu, TURN mô phỏng và từng cặp WebRTC riêng. Chưa đo phát lại ra màn hình, thời gian xác thực lại qua Internet hoặc thao tác chuột phím thật. Mốc 6 giây cũng có thể khiến phiên thử khôi phục sớm hơn nếu gián đoạn chỉ dài 6–8 giây. Cần xác nhận trên A điều khiển C và D, chỉ ngắt mạng D, đối chiếu việc giữ tab, chat và hoạt động liên tục của C qua nhiều lần gia hạn.
