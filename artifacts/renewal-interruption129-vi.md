# Gián đoạn khi gia hạn phiên ngày 15/12/2026

## Lỗi tái hiện được

Máy chủ đặt hạn tám giây để hai đầu xác thực lại khi gia hạn tại chỗ. Nếu đường truyền bị ngắt giữa hai lượt xác nhận, yêu cầu cũ vẫn gắn với kết nối đã mất. Sau khi hai đầu nối lại, lần quét hết hạn tiếp theo có thể tạm dừng chính phiên đã khôi phục. Khi cả hai đầu đã đăng ký lại và thời hạn cũ đã qua, việc quét định kỳ còn có thể tiếp tục bắt phiên nối lại nhiều lần. Đây là lỗi đã tái hiện trong SessionHub. Chưa đủ nhật ký để gán mọi lần rớt thực tế cho nguyên nhân này.

Bản sửa trong Protocol.cs hủy yêu cầu xác nhận đang dở tại lần tạm dừng đầu tiên. Không đổi thời hạn phiên khi nối lại thông thường. Trường hợp máy chủ đã yêu cầu gia hạn bằng kết nối mới vẫn buộc cả hai máy xác thực lại. Giữ quy tắc đổi nonce, hết hạn và thu hồi quyền.

## Kịch bản kiểm tra

FourStreamsKeepRenewingAfterInterruptedProof dùng một tài khoản Viewer thử, bốn kết nối Viewer riêng, bốn Host, đồng hồ mô phỏng và bộ cấp TURN giả lập. Mỗi lượt chạy 12 chu kỳ gia hạn cách nhau 570 giây, thời hạn mỗi lần cấp 600 giây. Tại chu kỳ thứ năm, ba phiên vẫn hoạt động, phiên thứ tư mất Host, mất Viewer hoặc hết hạn xác nhận sau khi đã có một phía xác nhận. Kiểm tra mã phiên, nonce mới, hạn còn lại, yêu cầu cũ bị từ chối và số lượt xin thông tin TURN. Cuối lượt, cả bốn phiên phải hết hạn khi ngừng gia hạn.

Cả ba tình huống đều nhận suspended thay cho heartbeat sau khi nối lại trước bản sửa. Sau bản sửa cả ba đạt. Xem build/129-four-before.log và build/129-four-after.log.

Bài RealtimeInterruptedRenewalSurvivesTwoLeaseBoundaries dùng đồng hồ hệ thống, phiên 60 giây và socket giả lập. Chạy riêng với thuộc tính MSBuild DefineConstants=REALTIME_RENEWAL_TEST và bộ lọc FullyQualifiedName~RealtimeInterruptedRenewal. Không dùng desktop, chuột, phím, tài khoản thật hoặc máy 166.

Bài thời gian thực đạt sau 1 phút 45 giây, gồm hai lần gia hạn và lệnh ngắt rõ ràng. Bộ kiểm thử máy chủ mặc định đạt 323/323, không bỏ qua bài nào. Xem build/129-renew-real.log và build/129-renew-server-full.log. Chưa đo phiên video Internet dài 114 phút hoặc cập nhật bản đang chạy trên 166.

## Gói máy chủ preview.129

3TViewer-Server166-preview129.zip gồm 352 tệp, 50.313.460 byte. SHA-256 B442A7CB1A4C66FF37E2FC9E2382FB9368D72FBC472FB8FDFAB67A69C99E22F9. Giải nén tại C:\3TView-Server166-preview129. Chạy 1-KIEM-TRA.cmd trước. Gói chỉ nhận backend preview.126 và cấu hình thử TURN phù hợp. Khi đã xem PLAN_OK và không còn phiên cần giữ, người vận hành chạy 2-CAP-NHAT.cmd, xác nhận UPDATE-RENEW129.

Thử cục bộ từ ZIP đã kiểm tra hash từng tệp, cú pháp PowerShell, phân biệt hai lệnh, phiên bản, --validate-config và khởi động trên loopback với cấu hình và token giả. /ready trả ready, persistent, cloudflare-udp. /health trả ok và protocol 2. Đã dừng tiến trình thử. Không gọi Cloudflare, không chuyển tiến trình backend trên 166. Chưa thử trình cập nhật ở chế độ Apply trên 166. Gói không bật TURN TLS và không thay đổi cơ chế khởi động Windows.
