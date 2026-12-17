# 3TViewer preview.135 – Kiểm tra đường truyền ngày 15/12/2026

Bộ cài Windows x64 giữ nguyên cơ chế truyền của bản 134. Đã đổi mắt sang vòng tròn rỗng và máy ảnh sang nét viền. Chỉ công cụ thử cục bộ được bổ sung phân loại lỗi khung hình. Máy chủ 166 và kênh tự cập nhật chưa thay đổi.

## Cách đọc kết quả

Các bài thử dùng video H.264 mẫu, hai đầu WebRTC cục bộ và dịch vụ TURN mô phỏng. Mốc bắt đầu là lúc ngắt chuyển tiếp UDP. Mốc kết thúc là khi phía nhận nhận khung hợp lệ đầu tiên qua cặp kết nối mới. Chưa tính thời gian vẽ ra màn hình, xác thực lại qua Internet hoặc giao tiếp với Cloudflare thật. Bài chuỗi đóng cặp trực tiếp rồi tạo cặp UDP và TLS riêng. Nó chưa chứng minh một phiên thật chuyển liền mạch qua cả ba đường.

Lượt đầu đạt 35/36 bài native. Bài turn_midstream_h264 ghi 148/150 khung hợp lệ và invalid=1. Cờ này có thể do sai mốc thời gian, chỉ số ngoài phạm vi, trùng khung hoặc nội dung khác mẫu. Không thể kết luận mất đúng hai gói UDP. Đã thêm FRAME_INVALID ở tests/relay_video.cpp để ghi loại lỗi đầu tiên khi tái hiện, giữ nguyên tiêu chí kiểm tra từng byte. Có lúc CPU hệ thống đạt 93% trong đợt kiểm tra, không có mẫu CPU đồng bộ với thời điểm lỗi.

## Những điểm có thể gây chờ

- native/network/relay_silence.h và transport.cpp kiểm tra cả dữ liệu chiều về và phản hồi video. Sau khi đường truyền ổn định và RTT ≤ 350 ms, cơ chế phát hiện sớm có thể kích hoạt sau ít nhất 4 giây. Nhánh thông thường cần ít nhất 8 giây. Khi đang đổi vai hoặc gia hạn, phép thử này tạm dừng để tránh ngắt nhầm.
- native/network/session.h đặt ngưỡng mất nhịp báo hiệu 3 giây cho phiên đang hoạt động. Mất nhịp khiến ứng dụng tạm dừng đầu vào và thử kết nối lại. Nên đối chiếu thời điểm này với tải CPU và độ trễ báo hiệu trên máy thực.
- Mã nguồn máy chủ Protocol.cs và máy khách giới hạn khôi phục tối đa 90 giây, có thể ngắn hơn nếu quyền truy cập hết hạn. Mỗi lần thương lượng WebRTC có mốc 30 giây, tối đa hai lần thử lại ICE khi thỏa điều kiện. Thu hồi quyền vẫn kết thúc phiên.

## Kiểm tra thực địa tiếp theo

Dùng cùng bản ở A, C, D. Đầu tiên chạy A → C, sau đó thêm A → D trên mạng độc lập. Ghi thời gian nhận hình đầu, loại đường truyền đã chọn và khoảng ngừng hình dài nhất. Lần lượt ngắt mạng riêng D trong 5, 15, 25 và 60 giây, đợi ổn định giữa các lần. Kiểm tra C vẫn phản hồi, D giữ đúng tab và chat khi còn quyền, không phát lại phím cũ. Thử thêm một lượt trên mạng chỉ cho phép TURN TLS. Chạy qua nhiều lần gia hạn và mốc 6 giờ nếu phiên dùng thông tin TURN 6 giờ. Lưu báo cáo hai đầu cùng thời điểm khi có sự cố, không gửi mật khẩu.

## Lượt kiểm tra đầy đủ sau khi thêm chẩn đoán

Đạt 334/334 bài ứng dụng, 323/323 bài máy chủ và 36/36 bài native. Cả 8 tình huống H.264 đều nhận đủ 150/150 khung ở bước kiểm tra cuối và có phản hồi chiều về.

| Tình huống cắt UDP | Phát hiện (giây) | Hình đầu tiên sau khi cắt (giây) | Phiên song song | Khoảng cách lớn nhất giữa hai khung của phiên song song |
|---|---:|---:|---:|---:|
| Đợi WebRTC báo mất kết nối | 28,881 | 30,632 | — | — |
| Phát hiện sớm | 8,284 | 10,041 | — | — |
| Hai phiên, ít dữ liệu phản hồi ban đầu | 8,303 | 9,941 | 497/497 | 112,8 ms |
| Hai phiên đã ổn định, khôi phục qua TLS | 4,128 | 5,944 | 467/467 | 80,0 ms |
| Thử lần lượt trực tiếp, UDP, TLS | 4,177 | 5,833 | 463/463 | 71,0 ms |
| Hai phiên đã ổn định, khôi phục qua UDP | 4,157 | 4,301 | 419/419 | 59,0 ms |

Các mốc này là từng lần đo, không phải mức bảo đảm. Phiên song song nhận đủ khung nhưng vẫn có thể khựng. Ưu tiên đo độ trễ phát hiện ở phiên mới và khoảng cách giữa các khung dưới tải trước khi điều chỉnh ngưỡng.

Nhật ký trong build gồm 135-routes.log, 135-routes-recheck.log, 135-midstream-repeat.log, 135-Desktop.log, 135-Signaling.log và 135-native-recheck.log.

Hai lượt chạy riêng turn_midstream_h264 đều đạt 150/150 khung, với thời gian nhận lại hình 30,670 và 30,597 giây. Tính cả lượt kiểm tra đầy đủ thứ hai, bài này đạt ba lần liên tiếp sau lần lỗi đầu. Chưa xác định được nguyên nhân lần lỗi đó. Không thay đổi ngưỡng kiểm thử hoặc mã truyền trong bộ cài.
