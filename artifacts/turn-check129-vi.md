# 3TViewer 129 — kiểm tra đường TURN qua TLS

## Cách chạy

Giải nén ZIP trên máy cần kiểm tra. Chạy 1-KIEM-TRA.cmd bằng tài khoản Windows thông thường. Không cần cài 3TViewer, nhập ID, mật khẩu, mã API hoặc thay đổi tường lửa. Có thể chạy trong khi đang dùng bản 128. Chỉ gửi kết quả của hai dòng TURN_CHECK_FAILED hoặc TURN_CHALLENGE_OK.

Công cụ kết nối đúng turn.cloudflare.com qua TCP 443 và 5349, mỗi cổng có hạn chờ 10 giây. Dùng xác minh tên máy chủ và chứng chỉ của hệ điều hành, kiểm tra thu hồi trực tuyến. Công cụ gửi bản tin TURN Allocate ban đầu không kèm thông tin đăng nhập, đối chiếu mã giao dịch và phản hồi yêu cầu xác thực. Không tự tiếp tục đăng nhập, không truyền video và không tự kết nối phiên điều khiển.

## Đọc kết quả

- TURN_CHALLENGE_OK cho biết đầu mạng này đã nhận đúng yêu cầu xác thực TURN qua TLS. Một cổng thành công là đủ cho mã thoát 0.
- stage=tcp cần kiểm tra DNS, kết nối TCP và chính sách mạng.
- stage=tls cần kiểm tra đồng hồ, chứng chỉ, kết nối đến dịch vụ kiểm tra thu hồi và chính sách TLS. Không tắt xác minh chứng chỉ.
- stage=turn cho biết kết nối TLS đã hình thành nhưng không nhận đúng phản hồi TURN trong thời gian cho phép.
- elapsed_ms gồm thời gian khởi tạo kết nối. Không dùng để suy ra độ trễ chuột, độ trễ video hay chọn cổng nhanh nhất từ một mẫu.

## Kết quả máy A

Cả hai cổng trả lời qua TLS 1.2 ngày 14/12/2026. Cổng 443 mất 657 ms, cổng 5349 mất 124 ms ở lượt đo đầu. Không có phép thử cấp phát có xác thực hoặc chuyển tiếp video.

## Trạng thái triển khai

Máy chủ 126 và bản Portable 128 giữ nguyên. Mã máy chủ thử nghiệm 129 mặc định tắt EnableTlsFallback. Nếu được bật trong môi trường thử, chỉ phiên có yêu cầu đã được cấp quyền và đầu kết nối khai báo turnTlsProtocol=1 mới nhận danh sách riêng turnTlsServers của chính đầu đó. Danh sách iceServers cũ vẫn là UDP. Không chuyển địa chỉ TLS sang TCP thường.

Bản native hiện dùng libjuice và vẫn chỉ nhận TURN UDP. Chưa quảng bá khả năng TLS. Cần tích hợp lớp truyền TLS có xác minh chứng chỉ vào bộ máy ICE, sau đó kiểm chứng cấp phát, làm mới và giải phóng đường truyền với thông tin ngắn hạn. Kiểm thử hai chiều khi chỉ một máy bị hạn chế UDP, cả hai máy bị hạn chế, chuyển mạng khi đang chạy hai phiên và ngắt phiên khi đang chờ. Chỉ phát hành khi thấy hình và thao tác đã được kiểm chứng qua chính tuyến TLS.

[Tài liệu cổng TURN Cloudflare](https://developers.cloudflare.com/realtime/turn/) · [Định dạng TURN trên luồng TCP và TLS](https://www.rfc-editor.org/rfc/rfc8656.html)
