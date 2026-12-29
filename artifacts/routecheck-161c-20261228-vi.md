# 3TViewer · Kiểm tra chuyển đường truyền ngày 28/12/2026

**Đã quan sát P2P → TURN UDP → TURN TLS trên cùng một phiên chỉ xem.** Máy B chạy công cụ thử 161c. Máy A dùng ứng dụng 3TViewer bình thường. Người vận hành xác nhận nhìn thấy lần lượt cả ba tên đường trên A, hình tự hiện lại và không phải kết nối lại thủ công. Chưa xác định hai máy có ở hai mạng Internet khác nhau hay không.

## Kết quả trên B

| Chuyển đường | Phát hiện mất luồng | Từ phát hiện đến cấp lại quyền trong phiên | Từ cấp lại đến chọn đường | Từ chọn đường đến có phản hồi | Tổng phục hồi mạng |
| --- | ---: | ---: | ---: | ---: | ---: |
| P2P → TURN UDP | 4.982 ms | 464 ms | 792 ms | 96 ms | **6.334 ms** |
| TURN UDP → TURN TLS | 4.926 ms | 502 ms | 933 ms | 117 ms | **6.477 ms** |

Tổng thời gian do bộ máy truyền hình trên B đo từ lúc gây mất luồng đến lúc B đã gửi video, nhận báo cáo RTCP và tín hiệu trả lời của A. Các cột thành phần lấy từ thời điểm ứng dụng B nhận sự kiện, có sai số làm tròn và lập lịch. Lần thứ hai tổng các cột lệch 1 ms. Chưa đo thời điểm khung hình đầu tiên hiện trên A.

## Cách xác minh

- Một lần chấp thuận thủ công chỉ xem, ba lần vào trạng thái truyền hình, hai lần tạm ngưng vì mất phản hồi. Sau mỗi lần gián đoạn, hai đầu xác thực lại trong hạn, phiên giữ cùng định danh và đúng hai thành viên, mỗi lần có mã xác thực phiên mới. Báo cáo gọn không lưu các giá trị này.
- Chỉ cắt lưu lượng của luồng thử ở biên ICE trên B. Kênh báo hiệu vẫn hoạt động. Bộ thử giới hạn loại đường tại B theo từng chặng. P2P không dùng relay ở cả hai đầu. Chặng UDP và TLS đòi hỏi đầu B thực sự chọn relay với duy nhất loại máy chủ TURN tương ứng được phiên cấp. Chưa có dữ liệu chọn đường độc lập từ A.
- Bản thường trên A không phát thông điệp riêng của bộ thử hai đầu. Các lượt chờ thông điệp đó đã dừng có chủ đích sau 22 giây. Lượt thử đầu với A thường nhận lại P2P ở chặng UDP và bị đánh trượt. Bản 161c giới hạn cả việc tạo cặp ICE nội bộ vì lọc các địa chỉ được công bố vẫn cho phép hình thành cặp trực tiếp.
- Lượt đạt kết thúc với `HOST_TRANSPORT_OK`. Phiên được công cụ chủ động đóng sau khoảng 10 giây theo dõi cuối. Không triển khai lên máy 166, không thay đổi mạng hệ thống hoặc cài đè ứng dụng.

## Giới hạn và bước tiếp theo

Đây là bài thử chuyển đường có kiểm soát. Chưa kết luận hai bản thương mại tự chọn đúng thứ tự này khi tất cả các đường đều được phép, chưa thử mất cả báo hiệu, chưa đo độ trễ thao tác hay phiên nhiều giờ. Thời gian phát hiện chiếm khoảng 76–79% mỗi lần phục hồi. Nếu tối ưu, nên so sánh cả số lần chuyển nhầm khi mạng chỉ chậm tạm thời.

Để đo chính xác khung hình, dùng cùng bản 161c trên cả hai máy ở hai mạng đã xác định, giữ A hiển thị và xác nhận trên B. Dùng hai báo cáo khớp mã lượt thử. Hướng dẫn trong `tools/ThreeTView.RouteCheck/DOC-TRUOC.txt`.

## Đối chiếu tại máy phát triển

- Báo cáo B đã loại thông tin định danh nằm ở `build/routecheck28/physical-B-161c.txt`. Chạy `python -B tools/ThreeTView.RouteCheck/verify.py --host-probe build/routecheck28/physical-B-161c.txt`.
- Bộ thử `3TViewer-RouteCheck-161c.zip` có SHA-256 `32B671686FDFCDAD5E4BB255056FD44096CF2D8078CBE4B771508F71D9A86DEA`.
- Bản một tệp `3TViewer-RouteCheck-161c.exe` có SHA-256 `70A1BE8D255B8F10DF477D2CB7BE731DD976FF7FC808BAE1CBA874FC7BBDD75B`. Mở ở cả hai đầu để đo hình hoặc chạy với `--host-probe` trên B để lặp lại cách thử vừa dùng. Bản một tệp đã qua kiểm tra khởi động và đối chiếu bộ máy mạng. Phiên thực dùng bản tách tệp.
- Bộ máy mạng thử nghiệm có SHA-256 `C622532CD28206D5DB2A2541CFFE508A50CD5141237B1B5215F8D54EEB836A9D`.
- 15/15 bài kiểm thử hồi quy native đã đạt. Kiểm thử riêng gồm xác minh phiên, hai đầu WebRTC cục bộ, gián đoạn luồng, phân biệt bằng chứng mạng với bằng chứng hiển thị và ba nhóm kiểm tra trình đọc báo cáo.
