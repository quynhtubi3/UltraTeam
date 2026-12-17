# 3TViewer · Kế hoạch cải tiến đường truyền từ preview.124

Ngày rà soát 14/12/2026. Đây là kế hoạch kỹ thuật. Chưa thay đổi ứng dụng hay máy 166 trong lượt này.

## Dữ liệu đối chứng

Máy A chạy preview.121. Trong phần nhật ký còn giữ tại thời điểm rà soát, 9 bản ghi kết nối dùng relay, 5 lần gián đoạn ghi server-suspended và 1 lần ghi peer-failed. Một phiên có thể tạo nhiều bản ghi. Không có sự kiện transport-timing để đánh giá preview.123. Không thể dùng các con số này để tính tỷ lệ rớt phiên.

## Bước 1 · Xác định nguyên nhân trước khi đổi thuật toán

- Trong server/ThreeTView.Signaling/Protocol.cs, truyền lý do vào Suspend tại từng nơi gọi. Phân biệt mất kết nối signaling của từng đầu, yêu cầu từ thiết bị, hủy cấp TURN khi phục hồi, gia hạn phải dựng lại đường truyền, sắp hết hạn TURN và quá hạn bằng chứng gia hạn. Giữ nguyên lý do đầu tiên khi nhiều lỗi đến cùng lúc.
- Trên native, ghi nhận sự kiện lúc mất đường, lúc kết nối lại, khung hình đầu tiên thực sự hiển thị và lúc quyền nhập sẵn sàng. Ghi khoảng cách từ lần nhận RTP cuối và lần trình bày cuối. Nếu máy đích đang đứng yên thì không suy diễn mất hình.
- Phân biệt thời hạn dự kiến với kết quả Refresh thực tế. Kiểm tra khả năng lấy mã kết quả từ thư viện TURN. Nếu không lấy được, ghi là chưa biết. Không bật log gói tin thô.
- Giới hạn mã lý do theo danh sách cố định trong SessionDiagnostics.cs. Không ghi ID, địa chỉ mạng, PIN, token, SDP, nội dung chat hoặc tệp. Hỗ trợ máy cũ thiếu trường mới. Đo bằng đồng hồ đơn điệu trên từng máy.
- Điều kiện đạt gồm kiểm thử từng nhánh, hai lỗi đồng thời, máy chủ cũ với máy khách mới và chiều ngược lại. Không đánh đồng việc nhận thông báo tạm dừng với máy chủ bị lỗi.

## Bước 2 · Khôi phục đúng phần đang lỗi

| Hiện tượng | Xử lý dự kiến | Điều kiện kiểm thử |
|---|---|---|
| Có hình mới được báo nhưng hình không tiến triển | Yêu cầu khung hình độc lập, kiểm tra bộ giải mã và phần hiển thị trước khi dựng lại kết nối | Hai lần đứng hình cách nhau bởi giai đoạn ổn định đều có cơ hội phục hồi |
| Kết nối lại được nhưng chưa thấy hình | Tách trạng thái đường truyền sẵn sàng khỏi trạng thái đã hiển thị, không đặt lại ngân sách thử video chỉ vì kết nối thành công | Mất hình liên tục không được gây vòng lặp |
| Mất signaling | Giữ chính sách dừng đầu vào, phân loại mất heartbeat và mất WebSocket. Xác thực lại trước khi khôi phục | Không phát lại phím cũ, không phục hồi sau thu hồi |
| Sắp hết hạn TURN | Thử thiết lập đường mới chỉ cho phiên dùng relay. Dùng một đường chờ tối đa, chuyển sau khi xác thực và có khung hình mới | Không cấp hai luồng điều khiển, không phát trùng chat hoặc tệp, dọn đường chờ khi lỗi |
| Máy D mất mạng | Tách giới hạn thử lại theo từng phiên, tránh thử đồng loạt | C không phải đăng nhập lại, mất hình hoặc bị đổi quyền nhập do D |

Thử chính sách tối đa 2 lần khôi phục video trong 60 giây, phục hồi ngân sách sau khi video thực sự ổn định. Đo trước khi chốt ngưỡng. Không kéo dài thời hạn quyền, không tự động chuyển quyền và không bỏ kiểm tra giải phóng phím. Nếu thư viện chưa hỗ trợ thay đường tại chỗ, thử trên bản riêng trước khi tích hợp.

## Bước 3 · Giảm trễ khi mở nhiều máy

1. Đo RTT, thời gian chờ khung hình, mất gói, mức sử dụng CPU/GPU, tốc độ gửi và nhận tệp theo từng phiên. So cùng đoạn video chuyển động và cùng độ phân giải.
2. Thử giới hạn băng thông tổng, ưu tiên phiên đang thao tác. Duy trì chất lượng tối thiểu cho mọi ô đang hiện. Hạ tải tab ẩn và khôi phục ngay khi người dùng chọn lại. So sánh có và không truyền tệp.
3. Đánh giá thời gian chờ gói thiếu hiện là 100 ms trong native/network/recovery.h. So thời gian thực tế gói gửi lại đến với hạn trình bày. Nếu đã quá hạn, ưu tiên phục hồi bằng khung hình mới. Không tăng bộ đệm đồng loạt cho mọi đường truyền.
4. Thử TURN TCP/TLS trên mạng chặn UDP trong nhánh riêng sau khi đánh giá thành phần ICE. Chỉ so sánh nhà cung cấp khi có dữ liệu cùng hai đầu và cùng khung giờ.

## Thử nghiệm và điều kiện phát hành

| Lượt | Bố trí | Kết quả cần ghi |
|---|---|---|
| Đối chứng | Bản 123 trên cả hai đầu, backend hiện tại, sau đó backend thử 123. Mỗi cấu hình chạy 1:1 và 1:2 ít nhất 35 phút | Đường truyền được chọn, số lần gia hạn, thời điểm ngừng và có hình lại |
| Phân tách nguyên nhân | Khi cần, chạy cùng backend 123 với tùy chọn TURN dài tắt rồi bật, trên môi trường thử riêng | Giữ cố định mã máy chủ để đo riêng tác động của TTL |
| Phục hồi | A điều khiển C và D trong 90 phút. Ngắt riêng D lần lượt 5, 15, 25 và 60 giây khi còn đủ quyền | Đo từ khi mạng trở lại đến hình đầu và điều khiển được. C không gián đoạn |
| Qua hạn TURN | Ít nhất 6 giờ 15 phút trên tuyến relay, sau đó thử dài 24 giờ | Không kết thúc ngoài ý muốn, đo độ khựng lúc chuyển tuyến |
| Tải cao | 1, 2 và 4 máy, cùng video, thao tác thủ công và truyền tệp | So p50/p95 thời gian phản hồi và khoảng cách khung hình với bản đối chứng |

Mục tiêu đề xuất cho thử nghiệm là không có phiên tự kết thúc khi mạng khỏe, không gián đoạn phiên khác, không có thao tác từ quyền cũ. Trên đường truyền ổn định, đặt mục tiêu p95 chuyển tuyến có chuẩn bị dưới 500 ms và p95 có hình lại trong 5 giây sau khi mạng trở lại. Cần ít nhất 20 lần lặp cho mỗi điều kiện trước khi dùng p95 để quyết định. Nếu chưa đủ mẫu, báo từng lần và giá trị cao nhất. Dừng phát hành nếu có hồi quy quyền điều khiển, ngắt chéo phiên hoặc độ trễ xấu đi rõ rệt.

Giữ bản 121 đang phát hành trong giai đoạn thử. Xem thêm [hướng dẫn chạy thử 123](relay-pilot123-vi.md).
